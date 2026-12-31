using Alachemin.Core.Capture;

namespace Alachemin.Core.Tests;

public class FramePacerTests
{
    private static readonly DateTime T0 = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Base_AllowsTenPerSecond()
    {
        var p = new FramePacer();
        Assert.True(p.ShouldTake(T0));
        Assert.False(p.ShouldTake(T0.AddMilliseconds(50)));
        Assert.True(p.ShouldTake(T0.AddMilliseconds(100)));
    }

    [Theory]
    [InlineData(10, 100)]
    [InlineData(75, 166)]
    [InlineData(95, 250)]
    public void Interval_FollowsCpu(double cpu, int expectedMs)
    {
        var p = new FramePacer { CpuPercent = cpu };
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMs), p.Interval);
    }

    [Fact]
    public void SlowWork_StretchesInterval_UpToCeiling()
    {
        var p = new FramePacer { LastWork = TimeSpan.FromMilliseconds(200) };
        Assert.Equal(TimeSpan.FromMilliseconds(200), p.Interval);
        p.LastWork = TimeSpan.FromSeconds(2);
        Assert.Equal(FramePacer.Ceiling, p.Interval);
    }
}

public class BlackFrameWatchTests
{
    private static Frame Solid(byte value, DateTime at)
    {
        const int w = 64, h = 36;
        var bytes = new byte[w * h * 4];
        for (var i = 0; i < bytes.Length; i += 4) { bytes[i] = bytes[i + 1] = bytes[i + 2] = value; bytes[i + 3] = 255; }
        return new Frame(w, h, w * 4, bytes, at);
    }

    [Fact]
    public void BecomesBlack_OnlyAfterThreshold_AndRecovers()
    {
        var t = new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);
        var watch = new BlackFrameWatch(TimeSpan.FromSeconds(4));
        Assert.False(watch.Observe(Solid(0, t)));
        Assert.False(watch.Observe(Solid(0, t.AddSeconds(3))));
        Assert.True(watch.Observe(Solid(0, t.AddSeconds(4))));
        Assert.True(watch.IsBlack);
        Assert.True(watch.Observe(Solid(200, t.AddSeconds(5))));
        Assert.False(watch.IsBlack);
    }

    [Fact]
    public void Frame_RejectsShortBuffer() =>
        Assert.Throws<ArgumentException>(() => new Frame(10, 10, 40, new byte[100], DateTime.UtcNow));
}

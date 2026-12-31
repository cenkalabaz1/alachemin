using Alachemin.Core.Capture;
using Alachemin.Core.Geometry;
using Alachemin.Core.Reading;

namespace Alachemin.Core.Tests;

internal static class Frames
{
    public static Frame Solid(int w, int h, byte v)
    {
        var bytes = new byte[w * h * 4];
        for (var i = 0; i < bytes.Length; i += 4) { bytes[i] = bytes[i + 1] = bytes[i + 2] = v; bytes[i + 3] = 255; }
        return new Frame(w, h, w * 4, bytes, DateTime.UtcNow);
    }

    /// <summary>Düz zemine (x0..x1) arasında açık bir şerit çizer: "yazı" yerine geçer.</summary>
    public static Frame WithBar(int w, int h, int x0, int x1)
    {
        var f = Solid(w, h, 20);
        for (var y = h / 3; y < 2 * h / 3; y++)
            for (var x = x0; x < x1; x++)
            {
                var i = y * f.Stride + x * 4;
                f.Bgra[i] = f.Bgra[i + 1] = f.Bgra[i + 2] = 240;
            }
        return f;
    }
}

public class ImageOpsTests
{
    [Fact]
    public void Crop_CopiesExactRegion()
    {
        var f = Frames.WithBar(100, 60, 40, 60);
        var c = ImageOps.Crop(f, new PixelRect(40, 20, 20, 20));
        Assert.Equal(20, c.Width);
        Assert.Equal(80, c.Stride);
        Assert.True(c.Luma(10, 10) > 200);
    }

    [Fact]
    public void Crop_ClampsOutOfBounds()
    {
        var c = ImageOps.Crop(Frames.Solid(50, 50, 9), new PixelRect(40, 40, 30, 30));
        Assert.Equal(10, c.Width);
        Assert.Equal(10, c.Height);
    }

    [Fact]
    public void Scale_DoublesSize_KeepsFlatColor()
    {
        var s = ImageOps.Scale(Frames.Solid(10, 6, 128), 2);
        Assert.Equal(20, s.Width);
        Assert.Equal(12, s.Height);
        Assert.InRange(s.Luma(7, 5), 127, 129);
    }

    [Fact]
    public void BrightTextOnly_MakesDarkTextOnWhite()
    {
        var b = ImageOps.BrightTextOnly(Frames.WithBar(30, 30, 10, 20));
        Assert.Equal(0, b.Luma(15, 15));   // açık şerit → siyah yazı
        Assert.Equal(255, b.Luma(2, 2));   // koyu zemin → beyaz
    }
}

public class ReadSchedulerTests
{
    [Fact]
    public void FirstFrame_IsRead_IdenticalFramesAreNot()
    {
        var s = new ReadScheduler();
        var sig = RegionSignature.Of(Frames.WithBar(320, 60, 50, 200));
        Assert.Equal(ReadReason.First, s.Decide(sig));
        Assert.Equal(ReadReason.None, s.Decide(sig));
    }

    [Fact]
    public void NewText_TriggersRead()
    {
        var s = new ReadScheduler();
        s.Decide(RegionSignature.Of(Frames.WithBar(320, 60, 50, 200)));
        Assert.Equal(ReadReason.Changed, s.Decide(RegionSignature.Of(Frames.WithBar(320, 60, 120, 300))));
    }

    [Fact]
    public void SmallChangeAfterChange_IsSettlingRead_ThenIgnored()
    {
        var s = new ReadScheduler();
        s.Decide(RegionSignature.Of(Frames.Solid(320, 60, 20)));
        Assert.Equal(ReadReason.None, s.Decide(RegionSignature.Of(Frames.Solid(320, 60, 20))));
        // İlk okumadan sonra 2 hassas okuma hakkı var; 10 birimlik (eşik 4 < 10 < 16) değişim onları kullanır.
        Assert.Equal(ReadReason.Settling, s.Decide(RegionSignature.Of(Frames.Solid(320, 60, 30))));
        Assert.Equal(ReadReason.Settling, s.Decide(RegionSignature.Of(Frames.Solid(320, 60, 40))));
        Assert.Equal(ReadReason.None, s.Decide(RegionSignature.Of(Frames.Solid(320, 60, 50))));
    }

    [Fact]
    public void Unchanged_IsRefreshedAfter20Frames()
    {
        var s = new ReadScheduler();
        var sig = RegionSignature.Of(Frames.Solid(320, 60, 20));
        s.Decide(sig);
        for (var i = 1; i < ReadScheduler.RefreshAfterFrames; i++) Assert.Equal(ReadReason.None, s.Decide(sig));
        Assert.Equal(ReadReason.Refresh, s.Decide(sig));
    }
}

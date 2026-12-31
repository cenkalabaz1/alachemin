using Alachemin.Core.Health;
using Xunit;

namespace Alachemin.Core.Tests;

public class HealthTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static SessionHealth Started()
    {
        var h = new SessionHealth();
        h.Start(T0);
        return h;
    }

    [Fact]
    public void Idle_monitor_reports_ok()
    {
        Assert.Equal(HealthReport.Ok, new SessionHealth().Evaluate(T0.AddHours(1)));
    }

    [Fact]
    public void Frames_flowing_is_healthy()
    {
        var h = Started();
        h.FrameSeen(T0.AddSeconds(3));
        Assert.Equal(HealthProblem.None, h.Evaluate(T0.AddSeconds(4)).Problem);
    }

    [Fact]
    public void No_video_after_5s()
    {
        var h = Started();
        Assert.Equal(HealthProblem.None, h.Evaluate(T0.AddSeconds(4.9)).Problem);
        Assert.Equal(HealthProblem.NoVideo, h.Evaluate(T0.AddSeconds(5)).Problem);
    }

    [Fact]
    public void Reconnect_offered_after_45s_and_clears_on_frame()
    {
        var h = Started();
        Assert.Equal(HealthProblem.NoVideo, h.Evaluate(T0.AddSeconds(44)).Problem);
        var r = h.Evaluate(T0.AddSeconds(45));
        Assert.Equal(HealthProblem.Reconnect, r.Problem);
        Assert.Equal(45, r.SecondsSinceFrame);
        h.FrameSeen(T0.AddSeconds(46));
        Assert.Equal(HealthProblem.None, h.Evaluate(T0.AddSeconds(46)).Problem);
    }

    [Fact]
    public void Soft_hint_after_60s_without_subtitle_only_when_video_ok()
    {
        var h = Started();
        h.FrameSeen(T0.AddSeconds(59));
        Assert.False(h.Evaluate(T0.AddSeconds(59.5)).NoSubtitleHint);
        h.FrameSeen(T0.AddSeconds(60));
        Assert.True(h.Evaluate(T0.AddSeconds(60)).NoSubtitleHint);
        h.SubtitleShown(T0.AddSeconds(61));
        h.FrameSeen(T0.AddSeconds(62));
        Assert.False(h.Evaluate(T0.AddSeconds(62)).NoSubtitleHint);
        // video kesilince ipucu değil sorun gösterilir
        var r = h.Evaluate(T0.AddSeconds(130));
        Assert.Equal(HealthProblem.Reconnect, r.Problem);
        Assert.False(r.NoSubtitleHint);
    }

    [Fact]
    public void Stop_silences_and_restart_resets()
    {
        var h = Started();
        h.Stop();
        Assert.Equal(HealthProblem.None, h.Evaluate(T0.AddMinutes(5)).Problem);
        h.Start(T0.AddMinutes(5));
        Assert.Equal(HealthProblem.None, h.Evaluate(T0.AddMinutes(5).AddSeconds(2)).Problem);
    }

    [Fact]
    public void CrashMarker_detects_leftover_and_clean_exit()
    {
        var dir = Path.Combine(Path.GetTempPath(), "alachemin-crash-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(dir, "running.marker");
        try
        {
            Assert.False(new CrashMarker(file).Begin());
            Assert.True(new CrashMarker(file).Begin()); // temiz kapanmadan yeniden açıldı
            new CrashMarker(file).End();
            Assert.False(File.Exists(file));
            Assert.False(new CrashMarker(file).Begin());
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void StartupProbe_writable_and_missing_native()
    {
        var dir = Path.Combine(Path.GetTempPath(), "alachemin-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.True(StartupProbe.IsWritable(dir, out var err));
            Assert.Null(err);
            Assert.Empty(Directory.GetFiles(dir));

            Directory.CreateDirectory(Path.Combine(dir, "runtimes", "win-x64", "native"));
            File.WriteAllText(Path.Combine(dir, "runtimes", "win-x64", "native", "a.dll"), "");
            File.WriteAllText(Path.Combine(dir, "b.dll"), "");
            Assert.Equal(["c.dll"], StartupProbe.MissingNative(dir, ["a.dll", "b.dll", "c.dll"]));

            // Dosya olan bir yol klasör olarak açılamaz
            Assert.False(StartupProbe.IsWritable(Path.Combine(dir, "b.dll"), out var err2));
            Assert.NotNull(err2);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}

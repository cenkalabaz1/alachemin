namespace Alachemin.Core.Health;

public enum HealthProblem
{
    /// <summary>Sorun yok.</summary>
    None,
    /// <summary>Görüntü gelmiyor (kısa kesinti olabilir).</summary>
    NoVideo,
    /// <summary>Uzun süredir kare yok: yeniden bağlanmayı öner.</summary>
    Reconnect,
}

/// <param name="Problem">Görüntü durumu.</param>
/// <param name="NoSubtitleHint">Görüntü var ama uzun süredir altyazı gösterilmedi (yumuşak ipucu).</param>
/// <param name="SecondsSinceFrame">Son kareden beri geçen saniye.</param>
public sealed record HealthReport(HealthProblem Problem, bool NoSubtitleHint, int SecondsSinceFrame)
{
    public static HealthReport Ok { get; } = new(HealthProblem.None, false, 0);
}

/// <summary>
/// Çalışan oturumun sağlık dedektörü (spec §15, R6/R7). Saf mantık: saat dışarıdan verilir.
/// Görüntü ≥5 sn gelmezse "Görüntü gelmiyor", ≥45 sn gelmezse yeniden bağlanma önerisi,
/// görüntü varken ≥60 sn altyazı gösterilmezse yumuşak ipucu üretir.
/// </summary>
public sealed class SessionHealth
{
    public static readonly TimeSpan NoVideoAfter = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan ReconnectAfter = TimeSpan.FromSeconds(45);
    public static readonly TimeSpan NoSubtitleAfter = TimeSpan.FromSeconds(60);

    private readonly object _gate = new();
    private bool _running;
    private DateTime _lastFrameUtc, _lastSubtitleUtc;

    /// <summary>Oturum başladı ya da yeniden bağlanıldı: sayaçlar şimdiye çekilir.</summary>
    public void Start(DateTime nowUtc)
    {
        lock (_gate) { _running = true; _lastFrameUtc = _lastSubtitleUtc = nowUtc; }
    }

    public void Stop()
    {
        lock (_gate) _running = false;
    }

    public void FrameSeen(DateTime nowUtc)
    {
        lock (_gate) _lastFrameUtc = nowUtc;
    }

    public void SubtitleShown(DateTime nowUtc)
    {
        lock (_gate) _lastSubtitleUtc = nowUtc;
    }

    public HealthReport Evaluate(DateTime nowUtc)
    {
        lock (_gate)
        {
            if (!_running) return HealthReport.Ok;
            var noFrame = nowUtc - _lastFrameUtc;
            var seconds = (int)Math.Max(0, noFrame.TotalSeconds);
            if (noFrame >= ReconnectAfter) return new(HealthProblem.Reconnect, false, seconds);
            if (noFrame >= NoVideoAfter) return new(HealthProblem.NoVideo, false, seconds);
            return new(HealthProblem.None, nowUtc - _lastSubtitleUtc >= NoSubtitleAfter, seconds);
        }
    }
}

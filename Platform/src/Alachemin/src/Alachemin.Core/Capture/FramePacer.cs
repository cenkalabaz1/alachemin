namespace Alachemin.Core.Capture;

/// <summary>
/// Kare alma aralığını belirler. Amaç: oyunu yavaşlatmadan yeterince sık okumak.
/// - Temel aralık 100 ms (en çok 10 kare/sn).
/// - İşlemci yükü %75'i geçince 166 ms, %90'ı geçince 250 ms.
/// - Kareyi işlemek (OCR) bundan uzun sürüyorsa aralık o süreye çekilir, ama 333 ms'yi geçmez.
/// </summary>
public sealed class FramePacer
{
    public static readonly TimeSpan Base = TimeSpan.FromMilliseconds(100);
    public static readonly TimeSpan Busy = TimeSpan.FromMilliseconds(166);
    public static readonly TimeSpan VeryBusy = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan Ceiling = TimeSpan.FromMilliseconds(333);

    private DateTime _lastAcceptedUtc = DateTime.MinValue;

    /// <summary>Son ölçülen sistem işlemci yükü, 0..100.</summary>
    public double CpuPercent { get; set; }

    /// <summary>Son karenin işlenme süresi (okuma hattı bildirir).</summary>
    public TimeSpan LastWork { get; set; }

    public TimeSpan Interval
    {
        get
        {
            var interval = CpuPercent >= 90 ? VeryBusy : CpuPercent >= 75 ? Busy : Base;
            if (LastWork > interval) interval = LastWork < Ceiling ? LastWork : Ceiling;
            return interval;
        }
    }

    /// <summary>Bu anda gelen kare alınmalı mı? Alınırsa zaman damgası güncellenir.</summary>
    public bool ShouldTake(DateTime nowUtc)
    {
        if (nowUtc - _lastAcceptedUtc < Interval) return false;
        _lastAcceptedUtc = nowUtc;
        return true;
    }

    /// <summary>Sıradaki karenin alınabileceği ana kalan süre (sıra geldiyse sıfır).</summary>
    public TimeSpan Remaining(DateTime nowUtc)
    {
        var elapsed = nowUtc - _lastAcceptedUtc;
        // Saat geri alındıysa eski damga ileride kalır; bekletmeden yeniden başlanır.
        if (elapsed < TimeSpan.Zero) { Reset(); return TimeSpan.Zero; }
        return elapsed >= Interval ? TimeSpan.Zero : Interval - elapsed;
    }

    public void Reset() => _lastAcceptedUtc = DateTime.MinValue;
}

namespace Alachemin.Windows.Capture;

/// <summary>Sistem geneli işlemci yükü (GetSystemTimes farkı). Sample() her çağrıda son çağrıdan beri yükü verir.</summary>
public sealed class CpuLoad
{
    private long _idle, _kernel, _user;

    public CpuLoad() => Native.GetSystemTimes(out _idle, out _kernel, out _user);

    /// <returns>0..100</returns>
    public double Sample()
    {
        if (!Native.GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        var dIdle = idle - _idle;
        var dTotal = (kernel - _kernel) + (user - _user); // kernel zamanı idle'ı da içerir
        (_idle, _kernel, _user) = (idle, kernel, user);
        return dTotal <= 0 ? 0 : Math.Clamp(100.0 * (dTotal - dIdle) / dTotal, 0, 100);
    }
}

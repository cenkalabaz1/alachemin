using System.Runtime.InteropServices;
using Alachemin.Core.Geometry;
using Alachemin.Windows.Capture;

namespace Alachemin.Windows.Overlay;

/// <param name="Number">Kullanıcıya gösterilen numara: 1 = ana ekran, sonrakiler soldan sağa.</param>
/// <param name="Bounds">Fiziksel piksel sınırı (sanal ekran koordinatı).</param>
public sealed record MonitorInfo(int Number, long Handle, PixelRect Bounds, bool Primary, string Device);

/// <summary>
/// Monitörler: listeleme, numaralama ve kaynak olarak kullanma. Bir monitör kaynak listesinde
/// <see cref="WindowInfo"/> olarak görünür (<see cref="ProcessTag"/> = "ekran", başlık "Ekran N").
/// Tutamaç oturuma özeldir; kayıtlı kaynak "Ekran N" adıyla yeniden bulunur.
/// </summary>
public static partial class Monitors
{
    public const string ProcessTag = "ekran";

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor, rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFOEX info);

    /// <summary>Bağlı monitörler: ana ekran 1, diğerleri soldan sağa (sonra yukarıdan aşağı).</summary>
    public static IReadOnlyList<MonitorInfo> All()
    {
        var raw = new List<(long Handle, PixelRect Bounds, bool Primary, string Device)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, _, _, _) =>
        {
            if (TryInfo(m, out var b, out var primary, out var device)) raw.Add(((long)m, b, primary, device));
            return true;
        }, IntPtr.Zero);
        return raw.OrderByDescending(r => r.Primary).ThenBy(r => r.Bounds.X).ThenBy(r => r.Bounds.Y)
            .Select((r, i) => new MonitorInfo(i + 1, r.Handle, r.Bounds, r.Primary, r.Device)).ToList();
    }

    /// <summary>Tutamaç bir monitör mü? Öyleyse sınırı.</summary>
    public static bool TryBounds(long handle, out PixelRect bounds) => TryInfo((IntPtr)handle, out bounds, out _, out _);

    public static MonitorInfo? ByNumber(int number) => All().FirstOrDefault(m => m.Number == number);

    public static bool IsMonitor(WindowInfo? w) => w is not null && w.Process == ProcessTag;

    /// <summary>Kaynak listesinde görünecek hali.</summary>
    public static IEnumerable<WindowInfo> AsSources() =>
        All().Select(m => new WindowInfo(m.Handle, Title(m.Number), ProcessTag, m.Bounds.Width, m.Bounds.Height));

    public static string Title(int number) => $"Ekran {number}";

    /// <summary>Kayıtlı "Ekran N" kaynağını bu oturumun tutamacıyla bulur.</summary>
    public static WindowInfo? FindSaved(string? title) =>
        AsSources().FirstOrDefault(s => string.Equals(s.Title, title, StringComparison.OrdinalIgnoreCase));

    private static bool TryInfo(IntPtr monitor, out PixelRect bounds, out bool primary, out string device)
    {
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfoW(monitor, ref info))
        {
            bounds = default; primary = false; device = "";
            return false;
        }
        var r = info.rcMonitor;
        bounds = new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        primary = (info.dwFlags & 1) != 0;
        device = info.szDevice ?? "";
        return bounds.Width > 0 && bounds.Height > 0;
    }
}

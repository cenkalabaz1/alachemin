using System.Runtime.InteropServices;
using Alachemin.Core.Geometry;

namespace Alachemin.Windows.Overlay;

/// <summary>Katman penceresi için Win32 yardımcıları: kaynak pencerenin ekrandaki yeri, tıklama geçirgenlik, konumlama.</summary>
public static partial class WindowTools
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x8000000;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
    private const uint WDA_NONE = 0, WDA_EXCLUDEFROMCAPTURE = 0x11;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static partial IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsIconic(IntPtr hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindow(IntPtr hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindowVisible(IntPtr hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);

    /// <summary>Pencereyi tıklama geçirgen, odak almayan, görev çubuğunda/Alt+Tab'da görünmeyen katman yapar.</summary>
    public static void MakeOverlay(IntPtr hwnd)
    {
        var ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        ex |= WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, (IntPtr)ex);
    }

    /// <summary>Tıklama geçirgenliği: true = fare oyuna geçer (varsayılan), false = katman fareyi alır (odak yine almaz).</summary>
    public static void SetClickThrough(IntPtr hwnd, bool on)
    {
        var ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        ex = on ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, (IntPtr)ex);
    }

    private const uint SWP_NOMOVE = 0x2, SWP_NOSIZE = 0x1;

    /// <summary>Pencereyi yerinden oynatmadan ve odak çalmadan en üstteki katmana alır (başka pencere öne geçince çağrılır).</summary>
    public static void BringToTop(IntPtr hwnd) =>
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

    /// <summary>Birincil monitörün fiziksel piksel sınırı.</summary>
    public static PixelRect PrimaryScreen() => new(0, 0, Math.Max(1, GetSystemMetrics(0)), Math.Max(1, GetSystemMetrics(1)));

    /// <summary>Dikdörtgenin ortasının bulunduğu monitörün sınırı (hiçbirinde değilse birincil).</summary>
    public static PixelRect ScreenAt(PixelRect r)
    {
        int x = r.X + r.Width / 2, y = r.Y + r.Height / 2;
        return Monitors.All().FirstOrDefault(m => x >= m.Bounds.X && x < m.Bounds.X + m.Bounds.Width && y >= m.Bounds.Y && y < m.Bounds.Y + m.Bounds.Height)?.Bounds
            ?? PrimaryScreen();
    }

    /// <summary>Ekran kayıtlarından/yakalamadan gizle (true) ya da göster (false). Windows 10 2004 ve sonrası.</summary>
    public static bool ExcludeFromCapture(IntPtr hwnd, bool exclude) =>
        SetWindowDisplayAffinity(hwnd, exclude ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);

    /// <summary>Kaynak pencere ekranda görünür mü (var, simge durumunda değil, görünür)?</summary>
    public static bool IsShowing(long handle)
    {
        var h = (IntPtr)handle;
        if (!IsWindow(h)) return Monitors.TryBounds(handle, out _); // kaynak bir monitörse hep görünür
        return IsWindowVisible(h) && !IsIconic(h);
    }

    /// <summary>Pencerenin ekrandaki fiziksel piksel sınırı (gölge hariç).</summary>
    public static bool TryGetBounds(long handle, out PixelRect bounds)
    {
        var h = (IntPtr)handle;
        if (!IsWindow(h)) return Monitors.TryBounds(handle, out bounds);
        if (DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, out var r, Marshal.SizeOf<RECT>()) != 0 && !GetWindowRect(h, out r))
        {
            bounds = default;
            return false;
        }
        bounds = new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        return bounds.Width > 0 && bounds.Height > 0;
    }

    [LibraryImport("user32.dll")] private static partial int GetSystemMetrics(int index);

    /// <summary>Tüm monitörleri kapsayan sanal ekranın fiziksel piksel sınırı.</summary>
    public static PixelRect VirtualScreen() =>
        new(GetSystemMetrics(76), GetSystemMetrics(77), Math.Max(1, GetSystemMetrics(78)), Math.Max(1, GetSystemMetrics(79)));

    /// <summary>Katmanı fiziksel piksellerle konumlar ve en üste alır (odak çalmadan).</summary>
    public static void Place(IntPtr hwnd, PixelRect r) =>
        SetWindowPos(hwnd, HWND_TOPMOST, r.X, r.Y, r.Width, r.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
}

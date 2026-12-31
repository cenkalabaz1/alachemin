using System.Diagnostics;
using System.Text;

namespace Alachemin.Windows.Capture;

/// <param name="Handle">Pencere tutamacı (oturum boyunca geçerli; diske kaydedilmez).</param>
/// <param name="Minimized">Simge durumunda; yakalama için açılması gerekir.</param>
public sealed record WindowInfo(long Handle, string Title, string Process, int Width, int Height, bool Minimized = false);

/// <summary>Yakalanabilecek üst düzey pencereleri listeler.</summary>
public static class WindowList
{
    /// <summary>Bundan küçük pencereler (araç kutuları, bildirimler) listelenmez.</summary>
    public const int MinWidth = 400, MinHeight = 250;

    /// <summary>Bilinen oyun akışı uygulamaları listede öne alınır.</summary>
    private static readonly string[] Preferred = ["remoteplay", "obs64", "obs", "xbox", "chiaki", "steam"];

    public static IReadOnlyList<WindowInfo> Enumerate()
    {
        var own = Environment.ProcessId;
        var result = new List<WindowInfo>();
        Native.EnumWindows((hwnd, _) =>
        {
            if (TryDescribe(hwnd, own, out var info)) result.Add(info);
            return true;
        }, IntPtr.Zero);

        return result
            .OrderBy(w => Array.FindIndex(Preferred, p => w.Process.Equals(p, StringComparison.OrdinalIgnoreCase)) is var i && i >= 0 ? i : 99)
            .ThenBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Kaydedilmiş başlıkla eşleşen pencere: önce birebir, sonra baştan eşleşme.</summary>
    public static WindowInfo? FindByTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var all = Enumerate();
        return all.FirstOrDefault(w => w.Title.Equals(title, StringComparison.Ordinal))
               ?? all.FirstOrDefault(w => w.Title.StartsWith(title, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Kayıtlı kaynağı bulur: önce aynı başlık, sonra başlık başı, en son aynı uygulamanın en büyük penceresi.
    /// Tarayıcıda sekme/başlık değişse de (YouTube → Netflix) aynı tarayıcı penceresi bulunur.
    /// </summary>
    public static WindowInfo? FindSaved(string? title, string? process)
    {
        if (process == Overlay.Monitors.ProcessTag) return Overlay.Monitors.FindSaved(title);
        if (FindByTitle(title) is { } byTitle) return byTitle;
        if (string.IsNullOrWhiteSpace(process)) return null;
        return Enumerate()
            .Where(w => !w.Minimized && w.Process.Equals(process, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(w => (long)w.Width * w.Height)
            .FirstOrDefault();
    }

    public static bool IsAlive(long handle) => Native.IsWindow((IntPtr)handle) || Overlay.Monitors.TryBounds(handle, out _);

    /// <summary>Kaynak listesi: önce ekranlar (Ekran 1, Ekran 2…), sonra pencereler.</summary>
    public static IReadOnlyList<WindowInfo> EnumerateWithScreens() => Overlay.Monitors.AsSources().Concat(Enumerate()).ToList();

    private static bool TryDescribe(IntPtr hwnd, int ownPid, out WindowInfo info)
    {
        info = null!;
        if (!Native.IsWindowVisible(hwnd)) return false;
        if (Native.GetWindow(hwnd, Native.GW_OWNER) != IntPtr.Zero) return false;
        if ((Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) & Native.WS_EX_TOOLWINDOW) != 0) return false;
        // Gizlenmiş (cloaked) UWP pencereleri görünür sayılır ama ekranda değildir.
        if (Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return false;

        var length = Native.GetWindowTextLength(hwnd);
        if (length == 0) return false;
        var text = new StringBuilder(length + 1);
        Native.GetWindowText(hwnd, text, text.Capacity);
        var title = text.ToString().Trim();
        if (title.Length == 0) return false;

        Native.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == ownPid) return false;

        if (!Native.GetClientRect(hwnd, out var rect)) return false;
        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        var minimized = Native.IsIconic(hwnd);
        if (!minimized && (width < MinWidth || height < MinHeight)) return false;

        string process;
        try { process = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }

        info = new WindowInfo(hwnd, title, process, width, height, minimized);
        return true;
    }
}

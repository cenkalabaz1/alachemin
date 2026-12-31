using System.Runtime.InteropServices;

namespace Alachemin.Windows.Overlay;

/// <summary>
/// Katmanı en üstte tutar: başka bir pencere öne geçtiğinde (EVENT_SYSTEM_FOREGROUND) <paramref name="reassert"/> çağrılır.
/// Yoklama yerine sistem olayı dinlenir; bağlantı oluşturan iş parçacığının ileti döngüsünde (arayüz) çalışır.
/// </summary>
public sealed class TopmostKeeper : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003, WINEVENT_OUTOFCONTEXT = 0x0000;

    private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hook);

    private readonly WinEventProc _proc; // GC toplamasın diye alanda tutulur
    private IntPtr _hook;

    public TopmostKeeper(Action reassert)
    {
        _proc = (_, _, _, _, _, _, _) => reassert();
        _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT);
    }

    /// <summary>Kanca kurulabildi mi (kurulamadıysa yalnızca düzenli yerleştirme turları üste alır).</summary>
    public bool Active => _hook != IntPtr.Zero;

    public void Dispose()
    {
        if (_hook == IntPtr.Zero) return;
        UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
    }
}

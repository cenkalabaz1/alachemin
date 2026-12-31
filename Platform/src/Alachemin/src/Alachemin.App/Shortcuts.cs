using System.Windows;
using System.Windows.Interop;
using Alachemin.Core.Settings;
using Alachemin.Windows.Overlay;

namespace Alachemin.App;

/// <summary>Kısayolların ve katman penceresinin kurulumu (ana pencere açılınca bir kez). Tuşlar ayarlardan gelir (<see cref="AppSettings.Shortcuts"/>).</summary>
public static class Shortcuts
{
    /// <summary>Konumlandırma modundayken Esc'i yakalayan geçici kısayol (ayarlarda yoktur).</summary>
    private const int EscId = 99;

    /// <summary>Tek seferlik çeviri pencereleri (ekranı çevir, alan seç, sonuç kutusu) açıkken Esc ile kapatan geçici kısayol.</summary>
    private const int QuickEscId = 98;

    /// <summary>Ayarlarda yeni tuş bekleniyor; kısayollar geçici bırakıldı.</summary>
    private static bool _capturing;

    private static int IdOf(string action) => Array.IndexOf(HotkeyActions.All, action) + 1;

    public static void Install(Window main, AppServices services)
    {
        var hwnd = new WindowInteropHelper(main).Handle;
        var registry = new HotkeyRegistry(hwnd);
        services.Hotkeys = registry;
        Rebind(services);
        // Tuş yakalama açıkken oyuna geçilirse kısayollar ölü kalmasın; pencereye dönünce yakalama sürer.
        main.Deactivated += (_, _) => { if (_capturing) Bind(services); };
        main.Activated += (_, _) => { if (_capturing) registry.Clear(); };
        HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr _, int msg, IntPtr wParam, IntPtr _, ref bool handled) =>
        {
            if (registry.TryHandle(msg, wParam)) handled = true;
            return IntPtr.Zero;
        });
        registry.Pressed += key => OnPressed(key, services);

        var overlay = new OverlayWindow(() => services.Capture.Selected?.Handle, () => services.Settings, () => services.DemoRunning);
        services.Overlay = overlay;
        overlay.SetClickThrough(services.Settings.OverlayClickThrough);
        overlay.EditChanged += on =>
        {
            if (on) registry.Register(new Hotkey(EscId, "esc", "Konumlandırmayı bitir", 0, 0x1B), reportFailure: false);
            else registry.Unregister(EscId);
            services.RaiseUiChanged();
        };
        overlay.EditEnded += services.SaveCustomPlacement;
        services.Quick.OpenChanged += open =>
        {
            if (open) registry.Register(new Hotkey(QuickEscId, "quickesc", "Çeviri penceresini kapat", 0, 0x1B), reportFailure: false);
            else registry.Unregister(QuickEscId);
        };
        services.DisplaySubtitle += overlay.Display;
        overlay.Start();
        services.OverlayEnabledChanged();
        services.ApplyStreamWindow();
        main.Closed += (_, _) => { registry.Dispose(); overlay.Close(); services.CloseStreamWindow(); };
    }

    /// <summary>Kayıtları ayardaki tuşlara göre baştan kurar; alınamayan tuşlar <see cref="HotkeyRegistry.Failed"/>'da kalır.</summary>
    public static void Rebind(AppServices services)
    {
        _capturing = false;
        Bind(services);
    }

    private static void Bind(AppServices services)
    {
        if (services.Hotkeys is not { } registry) return;
        registry.Clear();
        foreach (var action in HotkeyActions.All)
        {
            if (!services.Settings.Shortcuts.TryGetValue(action, out var text) || HotkeyGesture.Parse(text) is not { } g) continue;
            var key = new Hotkey(IdOf(action), action, HotkeyActions.Label(action), g.Modifiers, g.Key);
            if (!registry.Register(key)) Log.Warn($"Kısayol alınamadı (başka uygulama kullanıyor olabilir): {key.Display}");
        }
        if (services.Overlay is { Editing: true }) registry.Register(new Hotkey(EscId, "esc", "Konumlandırmayı bitir", 0, 0x1B), reportFailure: false);
        else if (services.Quick.AnyOpen) registry.Register(new Hotkey(QuickEscId, "quickesc", "Çeviri penceresini kapat", 0, 0x1B), reportFailure: false);
    }

    /// <summary>Tuş yakalanırken ya da başka işte tüm kısayolları geçici bırakır (basılan tuş eylemi tetiklemesin).</summary>
    public static void Suspend(AppServices services)
    {
        _capturing = true;
        services.Hotkeys?.Clear();
    }

    private static void OnPressed(Hotkey key, AppServices services)
    {
        try
        {
            switch (key.Name)
            {
                case HotkeyActions.Toggle:
                    if (services.SessionRunning) services.StopSession();
                    else services.StartSession();
                    break;
                case HotkeyActions.Overlay when services.Overlay is { } o:
                    o.SetEnabled(!o.Enabled);
                    services.RaiseUiChanged();
                    break;
                case HotkeyActions.Reset:
                    services.ResetSession();
                    break;
                case HotkeyActions.Pause:
                    services.SetPaused(!services.Paused);
                    break;
                case HotkeyActions.ClickThrough:
                    services.SetClickThrough(!services.Settings.OverlayClickThrough);
                    break;
                case HotkeyActions.Move:
                case "esc":
                    services.ToggleOverlayEdit();
                    break;
                case HotkeyActions.Area1: _ = services.Quick.ExtraAreaAsync(0); break;
                case HotkeyActions.Area2: _ = services.Quick.ExtraAreaAsync(1); break;
                case HotkeyActions.Area3: _ = services.Quick.ExtraAreaAsync(2); break;
                case HotkeyActions.Screen: _ = services.Quick.ScreenTranslateAsync(); break;
                case HotkeyActions.FreeArea: _ = services.Quick.FreeAreaAsync(); break;
                case "quickesc":
                    services.Quick.Dismiss();
                    break;
            }
        }
        catch (InvalidOperationException e)
        {
            Log.Warn("Kısayol: " + e.Message);
            System.Media.SystemSounds.Beep.Play();
        }
    }
}

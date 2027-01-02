using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Alachemin.Windows;

namespace Alachemin.App;

public partial class MainWindow : Window
{
    /// <summary>Arayüz dosyalarının sunulduğu sanal adres; yerel klasöre eşlenir, ağa çıkmaz.</summary>
    public const string UiHost = "ui.alachemin";

    private UiBridge? _bridge;
    private TrayIcon? _tray;

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            ApplyTheme();
            App.Services.ThemeMayHaveChanged += ThemeChanged;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += SystemThemeChanged;
            Shortcuts.Install(this, App.Services);
            _tray = new TrayIcon(this, App.Services);
        };
        Loaded += async (_, _) => { KeepOnScreen(true); await StartWebAsync(); };
        IsVisibleChanged += (_, _) => { if (IsVisible && IsLoaded) Dispatcher.BeginInvoke(() => KeepOnScreen(false)); };
        // "Kapatınca tepsiye küçült" açıksa kapat düğmesi pencereyi gizler.
        Closing += (_, e) => { if (_tray?.HideInsteadOfClose() == true) e.Cancel = true; };
        Closed += (_, _) =>
        {
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= SystemThemeChanged;
            App.Services.ThemeMayHaveChanged -= ThemeChanged;
            _tray?.Dispose();
        };
    }

    private void ThemeChanged() => Dispatcher.BeginInvoke(ApplyTheme);
    private void SystemThemeChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e) => ThemeChanged();

    private bool? _light;

    /// <summary>Başlık çubuğu ve arayüz yüklenene kadar görünen zemin seçili temaya uyar.</summary>
    private void ApplyTheme()
    {
        var light = App.Services.Settings.UiTheme switch { "light" => true, "system" => TitleBar.SystemIsLight(), _ => false };
        if (light == _light) return;
        _light = light;
        var (r, g, b) = light ? ((byte)0xF4, (byte)0xF5, (byte)0xF6) : ((byte)0x0A, (byte)0x0D, (byte)0x14);
        TitleBar.Apply(new WindowInteropHelper(this).Handle, !light, r | g << 8 | b << 16);
        Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        WebMissing.Foreground = light ? System.Windows.Media.Brushes.Black : System.Windows.Media.Brushes.White;
        Web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(r, g, b);
    }

    /// <summary>
    /// Açılışta pencere çalışma alanına sığdırılır (%150 ölçekli 1080p dizüstünde 760 yükseklik çalışma alanından büyüktür);
    /// tepsiden dönerken yalnız başlık çubuğu görünmüyorsa (ekran çıkarılmış) en yakın ekrana alınır.
    /// </summary>
    private void KeepOnScreen(bool fit)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (WindowState != WindowState.Normal || !GetWindowRect(hwnd, out var r)) return;
        var title = new System.Drawing.Point((r.Left + r.Right) / 2, r.Top + 12);
        if (!fit && System.Windows.Forms.Screen.AllScreens.Any(s => s.WorkingArea.Contains(title))) return;
        var area = System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        MinWidth = Math.Min(MinWidth, area.Width / dpi.DpiScaleX);
        MinHeight = Math.Min(MinHeight, area.Height / dpi.DpiScaleY);
        int w = Math.Min(r.Right - r.Left, area.Width), h = Math.Min(r.Bottom - r.Top, area.Height);
        int x = Math.Clamp(r.Left, area.Left, area.Right - w), y = Math.Clamp(r.Top, area.Top, area.Bottom - h);
        if ((x, y, w, h) != (r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top)) SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, 0x14); // SWP_NOZORDER | SWP_NOACTIVATE
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

    private DateTime _lastReload;

    /// <summary>Arayüz süreci çökerse pencere boş kalmasın: sayfa yeniden yüklenir; hemen yine çökerse döngüye girilmez.</summary>
    private void OnWebFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        Log.Error($"Arayüz süreci durdu: {e.ProcessFailedKind}, {e.Reason}", null);
        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited && DateTime.UtcNow - _lastReload > TimeSpan.FromSeconds(10))
        {
            _lastReload = DateTime.UtcNow;
            Web.CoreWebView2.Reload();
        }
        else if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            Web.Visibility = Visibility.Collapsed;
            WebMissing.Text = Dil.T("Arayüz beklenmedik şekilde kapandı. Alachemin'i tepsi simgesinden kapatıp yeniden aç.", "The interface closed unexpectedly. Exit Alachemin from the tray icon and open it again.");
            WebMissing.Visibility = Visibility.Visible;
        }
    }

    private async Task StartWebAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: AppPaths.WebViewData);
            await Web.EnsureCoreWebView2Async(env);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            Web.Visibility = Visibility.Collapsed;
            WebMissing.Text = "Alachemin'in arayüzü için Microsoft Edge WebView2 Runtime gerekiyor.\n" +
                              "https://go.microsoft.com/fwlink/p/?LinkId=2124703 adresinden kurup uygulamayı yeniden açın.";
            WebMissing.Visibility = Visibility.Visible;
            return;
        }

        var core = Web.CoreWebView2;
        core.ProcessFailed += OnWebFailed;
        // Arayüz dosyaları uygulamayla gelir; WebView2'nin disk önbelleği güncellemeden sonra eski app.css/app.js
        // gösterebiliyor (ölçüldü). Yalnız disk önbelleği temizlenir; localStorage ve diğer veriler kalır.
        try { await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DiskCache); }
        catch (Exception e) { Log.Warn("Arayüz önbelleği temizlenemedi: " + e.Message); }
        var uiFolder = Path.Combine(AppContext.BaseDirectory, "ui");
        core.SetVirtualHostNameToFolderMapping(UiHost, uiFolder, CoreWebView2HostResourceAccessKind.DenyCors);
        core.Settings.AreDevToolsEnabled = IsDebug;
        core.Settings.AreDefaultContextMenusEnabled = IsDebug;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;

        // Arayüz yalnız kendi sanal adresinde gezinebilir; dış bağlantılar sistem tarayıcısında açılır.
        core.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith($"https://{UiHost}/", StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
                ExternalLinks.Open(e.Uri);
            }
        };
        core.NewWindowRequested += (_, e) => { e.Handled = true; ExternalLinks.Open(e.Uri); };

        _bridge = new UiBridge(core, App.Services);
        core.Navigate($"https://{UiHost}/index.html");
    }

#if DEBUG
    private const bool IsDebug = true;
#else
    private const bool IsDebug = false;
#endif
}

/// <summary>Başlık çubuğunun koyuluğu (Windows 10 20H1+) ve rengi (Windows 11).</summary>
internal static class TitleBar
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Windows'un uygulama teması; arayüzdeki prefers-color-scheme ile aynı kaynak.</summary>
    public static bool SystemIsLight() =>
        Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is not 0;

    /// <param name="caption">COLORREF (0x00BBGGRR).</param>
    public static void Apply(IntPtr hwnd, bool dark, int caption)
    {
        var on = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
        _ = DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int)); // DWMWA_CAPTION_COLOR (Win11)
    }
}

internal static class ExternalLinks
{
    /// <summary>Yalnız http/https bağlantıları sistem tarayıcısına verir.</summary>
    public static void Open(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed)) return;
        if (parsed.Scheme is not ("http" or "https")) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(parsed.AbsoluteUri) { UseShellExecute = true });
    }
}

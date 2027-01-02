using System.Windows;
using WinForms = System.Windows.Forms;

namespace Alachemin.App;

/// <summary>
/// Sistem tepsisi simgesi (WPF'te hazır yok; WinForms NotifyIcon, yeni paket gerekmez).
/// Menü: Göster, Başlat/Durdur, Katmanı gizle/göster, Çıkış. Çift tık pencereyi açar.
/// "Kapatınca tepsiye küçült" ayarı açıksa pencerenin kapat düğmesi pencereyi gizler (<see cref="Quitting"/> ile gerçekten çıkılır).
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    /// <summary>Çıkış istendi: kapatma artık tepsiye küçültmez.</summary>
    public static bool Quitting { get; internal set; }

    private readonly Window _main;
    private readonly AppServices _services;
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ToolStripMenuItem _toggle;
    private readonly WinForms.ToolStripMenuItem _overlay;

    public TrayIcon(Window main, AppServices services)
    {
        _main = main;
        _services = services;
        var menu = new WinForms.ContextMenuStrip();
        var show = menu.Items.Add("Göster", null, (_, _) => ShowMain());
        _toggle = new WinForms.ToolStripMenuItem("Başlat", null, (_, _) => Toggle());
        _overlay = new WinForms.ToolStripMenuItem("Katmanı gizle", null, (_, _) =>
        {
            services.Overlay?.SetEnabled(!services.Overlay.Enabled);
            services.RaiseUiChanged();
        });
        menu.Items.Add(_toggle);
        menu.Items.Add(_overlay);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        var quit = menu.Items.Add("Çıkış", null, (_, _) => Quit());
        menu.Opening += (_, _) =>
        {
            show.Text = Dil.T("Göster", "Show");
            quit.Text = Dil.T("Çıkış", "Exit");
            _toggle.Text = services.SessionRunning ? Dil.T("Durdur", "Stop") : Dil.T("Başlat", "Start");
            _overlay.Text = services.Overlay?.Enabled == false ? Dil.T("Katmanı göster", "Show overlay") : Dil.T("Katmanı gizle", "Hide overlay");
        };

        _icon = new WinForms.NotifyIcon
        {
            Text = "Alachemin",
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? "") ?? System.Drawing.SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => ShowMain();
        // Oyunda basılan kısayol sessizce ölmesin: alınamayanlar açılışta söylenir (Ayarlar'da da işaretli).
        if (services.Hotkeys?.Failed is { Count: > 0 } failed)
            _icon.ShowBalloonTip(6000, "Alachemin", Dil.T("Başka bir uygulama kullandığı için çalışmayan kısayollar: ", "Shortcuts not working because another app uses them: ")
                + string.Join(", ", failed.Select(f => f.Display)) + Dil.T(". Ayarlar'dan değiştirebilirsin.", ". You can change them in Settings."), WinForms.ToolTipIcon.Warning);
    }

    private void ShowMain()
    {
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    private void Toggle()
    {
        try
        {
            if (_services.SessionRunning) _services.StopSession();
            else _services.StartSession();
        }
        catch (InvalidOperationException e)
        {
            _icon.ShowBalloonTip(3000, "Alachemin", Dil.T(e.Message, "Choose a window first under Settings → Video source."), WinForms.ToolTipIcon.Warning);
        }
    }

    private void Quit()
    {
        Quitting = true;
        _main.Close();
    }

    /// <summary>Kapat düğmesi: ayar açıksa pencere gizlenir (iptal edilir), değilse uygulama kapanır.</summary>
    public bool HideInsteadOfClose()
    {
        if (Quitting || !_services.Settings.MinimizeToTray) return false;
        _main.Hide();
        _icon.ShowBalloonTip(2500, "Alachemin", Dil.T("Tepside çalışmaya devam ediyor. Simgeye sağ tıklayıp çıkabilirsin.", "Still running in the tray. Right-click the icon to exit."), WinForms.ToolTipIcon.Info);
        return true;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}

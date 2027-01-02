using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Alachemin.Core.Geometry;
using Alachemin.Core.Pipeline;
using Alachemin.Core.Settings;
using Alachemin.Windows.Overlay;

namespace Alachemin.App;

/// <summary>
/// Oyunun üstünde duran şeffaf, tıklama geçirgen çeviri katmanı. Kaynak pencerenin altyazı alanını kaplar ve
/// pencere taşınınca/boyutlanınca izler; pencere simge durumundaysa ya da altyazı yoksa gizlenir.
/// Görünüm (yazı tipi, renk, kontur, kutu, satır sayısı, konuşmacı) ayarlardan gelir (<see cref="SubtitleStyle"/>).
/// WGC yalnız kaynak pencerenin içeriğini yakaladığı için katman OCR'a karışmaz; kaynak bir ekransa katman yakalamadan gizlenir.
/// Tıklama geçirgenliği kapatılabilir; konumlandırma modunda (<see cref="BeginEdit"/>) katman fareyi alır, kesikli çerçeveyle
/// görünür ve sürüklenip boyutlandırılır (spesifikasyon §11, §2.4).
/// </summary>
public sealed class OverlayWindow : Window
{
    private readonly Func<long?> _sourceHandle;
    private readonly Func<AppSettings> _settings;
    private readonly Func<bool> _demo;
    private readonly DispatcherTimer _follow;
    private readonly TextBlock _speaker;
    private readonly StackPanel _previous = new();
    private readonly TextBlock _text;
    private readonly Border _box;
    private readonly Viewbox _viewbox;
    private readonly Grid _editLayer;
    private IntPtr _hwnd;
    private SubtitleState _state = SubtitleState.Empty;
    private PixelRect _lastPlace;
    private TopmostKeeper? _keeper;
    private bool _clickThrough = true;
    private bool _editing;
    private PixelRect _editRect;
    private object? _styled; // son uygulanan görünümün girdileri; değişmediyse 200 ms'lik tur yeniden çizmez

    /// <param name="demo">Deneme modu açık mı: kaynak pencere yokken katman birincil monitörün altında gösterilir.</param>
    public OverlayWindow(Func<long?> sourceHandle, Func<AppSettings> settings, Func<bool>? demo = null)
    {
        _sourceHandle = sourceHandle;
        _settings = settings;
        _demo = demo ?? (() => false);

        Title = "Alachemin katman";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        Width = 10;
        Height = 10;
        Left = -32000;

        _speaker = new TextBlock
        {
            FontWeight = FontWeights.SemiBold,
            FontSize = 20,
            Margin = new Thickness(0, 0, 0, 2),
            TextAlignment = TextAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        _text = new TextBlock
        {
            FontSize = 28,
            FontWeight = FontWeights.Medium,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
        };
        var stack = new StackPanel();
        stack.Children.Add(_previous);
        stack.Children.Add(_speaker);
        stack.Children.Add(_text);
        _box = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 8, 18, 10),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = stack,
            Visibility = Visibility.Collapsed,
        };
        _viewbox = new Viewbox
        {
            // Küçük pencerelerde yazı taşmasın: kutu sığmazsa orantılı küçülür, büyümez.
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            VerticalAlignment = VerticalAlignment.Bottom,
            Child = _box,
        };
        _editLayer = BuildEditLayer();
        var root = new Grid();
        root.Children.Add(_viewbox);
        root.Children.Add(_editLayer);
        Content = root;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            WindowTools.MakeOverlay(_hwnd);
            ApplyClickThrough();
            // Başka pencere öne geçince katman yeniden en üste alınır (yoklama yok, sistem olayı).
            _keeper = new TopmostKeeper(() => { if (IsVisible && _lastPlace != default) WindowTools.BringToTop(_hwnd); });
        };

        _follow = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => Follow(), Dispatcher);
    }

    /// <summary>Kullanıcı katmanı kısayol ya da ayarla gizleyebilir; altyazı geldiğinde de gizli kalır.</summary>
    public bool Enabled { get; private set; } = true;

    public void SetEnabled(bool on)
    {
        Enabled = on;
        Refresh();
    }

    /// <summary>Tıklamalar oyuna geçiyor mu (konumlandırma modunda geçici olarak kapalıdır, ayar değişmez).</summary>
    public bool ClickThrough => _clickThrough;

    public void SetClickThrough(bool on)
    {
        _clickThrough = on;
        ApplyClickThrough();
    }

    private void ApplyClickThrough()
    {
        var through = _clickThrough && !_editing;
        IsHitTestVisible = !through;
        if (_hwnd != IntPtr.Zero) WindowTools.SetClickThrough(_hwnd, through);
    }

    /// <summary>Konumlandırma modu açık mı.</summary>
    public bool Editing => _editing;

    /// <summary>Mod açıldı/kapandı (kısayol Esc'i buna göre kaydedilir).</summary>
    public event Action<bool>? EditChanged;

    /// <summary>Moddan çıkıldı: katmanın son ekran yeri (fiziksel piksel).</summary>
    public event Action<PixelRect>? EditEnded;

    /// <summary>Konumlandırmayı başlatır; kaynak pencere görünür değilse false döner.</summary>
    public bool BeginEdit()
    {
        if (_editing) return true;
        if (_hwnd == IntPtr.Zero || !TryGetWindow(out var win)) return false;
        _editRect = ComputeTarget(win, out _);
        _editing = true;
        ApplyClickThrough();
        _editLayer.Visibility = Visibility.Visible;
        Refresh();
        _lastPlace = _editRect;
        WindowTools.Place(_hwnd, _editRect);
        EditChanged?.Invoke(true);
        return true;
    }

    /// <summary>Konumlandırmayı bitirir; son yer <see cref="EditEnded"/> ile bildirilir.</summary>
    public void EndEdit()
    {
        if (!_editing) return;
        _editing = false;
        _editLayer.Visibility = Visibility.Collapsed;
        ApplyClickThrough();
        var rect = _editRect;
        EditChanged?.Invoke(false);
        EditEnded?.Invoke(rect);
        _lastPlace = default;
        Refresh();
    }

    /// <summary>Kesikli çerçeve, taşıma alanı, köşe tutamacı, ipucu ve "Bitti" düğmesi.</summary>
    private Grid BuildEditLayer()
    {
        var accent = new SolidColorBrush(Color.FromRgb(0x6E, 0xE7, 0xC8));
        var move = new Thumb { Cursor = System.Windows.Input.Cursors.SizeAll, Background = new SolidColorBrush(Color.FromArgb(0x38, 0x6E, 0xE7, 0xC8)) };
        move.DragDelta += (_, e) => Nudge(e.HorizontalChange, e.VerticalChange, resize: false);
        var grip = new Thumb
        {
            Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Cursor = System.Windows.Input.Cursors.SizeNWSE, Background = accent,
        };
        grip.DragDelta += (_, e) => Nudge(e.HorizontalChange, e.VerticalChange, resize: true);
        var border = new Rectangle
        {
            Stroke = accent, StrokeThickness = 2, StrokeDashArray = [4, 3], IsHitTestVisible = false,
            RadiusX = 6, RadiusY = 6, Margin = new Thickness(1),
        };
        var hint = new TextBlock
        {
            Text = Dil.T("Sürükle: taşı · köşe: boyutlandır · Esc: bitir", "Drag: move · corner: resize · Esc: done"), Foreground = Brushes.White, FontSize = 12,
            Margin = new Thickness(10, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
        };
        var done = new Button { Content = Dil.T("Bitti", "Done"), Focusable = false, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 4, 8, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        done.Click += (_, _) => EndEdit();
        var layer = new Grid { Visibility = Visibility.Collapsed };
        layer.Children.Add(move);
        layer.Children.Add(border);
        layer.Children.Add(hint);
        layer.Children.Add(done);
        layer.Children.Add(grip);
        return layer;
    }

    /// <summary>Sürükleme farkını (DIP) fiziksel piksele çevirip katmanı taşır ya da boyutlandırır.</summary>
    private void Nudge(double dxDip, double dyDip, bool resize)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var dx = (int)Math.Round(dxDip * dpi.DpiScaleX);
        var dy = (int)Math.Round(dyDip * dpi.DpiScaleY);
        _editRect = resize
            ? _editRect with { Width = Math.Max(OverlayLayout.MinWidthPx, _editRect.Width + dx), Height = Math.Max(60, _editRect.Height + dy) }
            : _editRect with { X = _editRect.X + dx, Y = _editRect.Y + dy };
        _lastPlace = _editRect;
        WindowTools.Place(_hwnd, _editRect);
    }

    /// <summary>Görünüm/yerleşim ayarı değişti: bir sonraki turu beklemeden uygular.</summary>
    public void ApplySettings() => Dispatcher.InvokeAsync(() => { _lastPlace = default; Refresh(); });

    /// <summary>Herhangi bir iş parçacığından çağrılabilir.</summary>
    public void Display(SubtitleState state) => Dispatcher.InvokeAsync(() =>
    {
        _state = state;
        Refresh();
    });

    public void Start()
    {
        if (!IsVisible) base.Show();
        _follow.Start();
        Refresh();
    }

    public void Stop()
    {
        _follow.Stop();
        _state = SubtitleState.Empty;
        Hide();
    }

    private void Refresh()
    {
        _styled = null;
        var text = SubtitleLook.TextOf(_state);
        if (_editing && string.IsNullOrWhiteSpace(text)) text = Dil.T("Çeviri burada", "Translation here");
        var visible = (_editing || Enabled) && !string.IsNullOrWhiteSpace(text);
        var failed = _state.Status == SubtitleStatus.Failed;
        _text.Text = text ?? "";
        SubtitleLook.Apply(_text, _speaker, _box, _settings().Style, _state, failed);
        _box.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible) Follow();
    }

    /// <summary>Katmanın bağlı olduğu pencere: kaynak pencere; deneme modunda ve kaynak yokken birincil monitör.</summary>
    private bool TryGetWindow(out PixelRect win)
    {
        var handle = _sourceHandle();
        var sourceUp = handle is not null && WindowTools.IsShowing(handle.Value) && WindowTools.TryGetBounds(handle.Value, out win);
        // Ekran seçildiyse katman o ekranın tamamına göre yerleşir (kaynak başka ekranda olsa da).
        if ((sourceUp || _demo()) && _settings().OverlayScreen > 0 && Monitors.ByNumber(_settings().OverlayScreen) is { } screen) { win = screen.Bounds; return true; }
        if (sourceUp) { WindowTools.TryGetBounds(handle!.Value, out win); return true; }
        if (_demo()) { win = WindowTools.PrimaryScreen(); return true; }
        win = default;
        return false;
    }

    /// <summary>Katmanın ekrandaki yeri: yerleşim hesabı + en az 320 px genişlik; ekranda 80 px'ten az görünüyorsa varsayılan yer (§11).</summary>
    private PixelRect ComputeTarget(PixelRect win, out OverlayLayout layout)
    {
        var s = _settings();
        layout = OverlayLayout.Compute(s.SubtitleArea, _state.Status == SubtitleStatus.Failed ? null : _state.Geometry, s.Placement, s.OverlayScale, s.CustomBand, s.Style.FixedSize, s.Style.MaxLines);
        var band = layout.Band.ToPixels(win.Width, win.Height);
        return OverlayLayout.FitPixels(new PixelRect(win.X + band.X, win.Y + band.Y, band.Width, band.Height), win, WindowTools.VirtualScreen());
    }

    private void Follow()
    {
        if (_hwnd == IntPtr.Zero) return;
        SyncCapture();
        if (_editing) return; // konumlandırırken katmanı kullanıcı yönetir
        if (!TryGetWindow(out var win))
        {
            if (_lastPlace != default) { WindowTools.Place(_hwnd, new PixelRect(-32000, -32000, 10, 10)); _lastPlace = default; }
            return;
        }
        var target = ComputeTarget(win, out var layout);
        ApplyStyle(layout, win, target);
        if (target == _lastPlace) return;
        _lastPlace = target;
        WindowTools.Place(_hwnd, target);
    }

    /// <summary>
    /// Kaynak bütün bir ekransa çeviri pencereleri de o görüntüde olurdu ve OCR kendi çevirimizi okurdu: yakalamadan gizlenir.
    /// Kaynak pencereyken gizlenmez (ekran kaydı/yayını katmanı göstermeye devam eder).
    /// </summary>
    internal static bool SourceIsMonitor { get; private set; }

    private bool _excluded;

    private void SyncCapture()
    {
        SourceIsMonitor = _sourceHandle() is { } h && Monitors.TryBounds(h, out _);
        if (SourceIsMonitor != _excluded && WindowTools.ExcludeFromCapture(_hwnd, SourceIsMonitor)) _excluded = SourceIsMonitor;
    }

    /// <summary>Yazı boyunu orijinal altyazının satır yüksekliğine (× kullanıcı ölçeği) getirir; hizayı yerleşime göre ayarlar.</summary>
    private void ApplyStyle(OverlayLayout layout, PixelRect win, PixelRect target)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var st = _settings().Style;
        var inputs = (_state, st, layout.LineHeight, layout.Anchor, win.Width, win.Height, target.Width, dpi.DpiScaleX);
        if (inputs.Equals(_styled)) return;
        _styled = inputs;
        var bandDip = target.Width / dpi.DpiScaleX;
        // "Tam bant": kutu katmanın tüm genişliğini kaplar (köşeler düz); değilse yazı kadar.
        // OCR satır kutusu kabaca büyük harf + kuyruk yüksekliğidir; yazı boyu bunun ~1,1 katı.
        var fontDip = Math.Clamp(layout.LineHeight * win.Height * 1.1 / dpi.DpiScaleY, 12, 160);
        var frame = st.Frame && !st.BoxFullWidth;
        _box.MaxWidth = st.BoxFullWidth ? bandDip : bandDip * 0.96;
        // Sabit çerçeve: genişlik yazı uzunluğuna göre değil, pencereye göre (en çok bandın tamamı); kutu zıplamaz.
        _box.Width = st.BoxFullWidth ? bandDip : frame ? Math.Min(bandDip * 0.96, win.Width / dpi.DpiScaleX * 0.5) : double.NaN;
        _box.MinHeight = frame ? fontDip * 1.3 * Math.Min(2, st.MaxLines) + fontDip * 0.45 : 0;
        _box.CornerRadius = new CornerRadius(st.BoxFullWidth ? 0 : frame ? 14 : 10);
        if (_state.Status == SubtitleStatus.Failed) fontDip = Math.Min(fontDip, 18);
        // Uzun çeviri önce alt satıra geçer; en çok satıra sığmazsa yazı küçülür.
        SubtitleLook.FitLines(_text, (double.IsNaN(_box.Width) ? _box.MaxWidth : _box.Width) - fontDip * 1.2 - (frame ? 3 : 0), fontDip, st.MaxLines);
        _speaker.FontSize = Math.Max(11, fontDip * 0.7);
        SubtitleLook.ApplyPrevious(_previous, st, _state, fontDip, _state.Status == SubtitleStatus.Failed);
        _box.Padding = new Thickness(fontDip * 0.6, fontDip * 0.2, fontDip * 0.6, fontDip * 0.25);
        _box.VerticalAlignment = layout.Anchor switch
        {
            BandAnchor.Top => VerticalAlignment.Top,
            BandAnchor.Bottom => VerticalAlignment.Bottom,
            _ => VerticalAlignment.Center,
        };
        _viewbox.VerticalAlignment = _box.VerticalAlignment;
    }

    /// <summary>Başka ölçekli ekrana geçince WPF pencereyi kendi önerdiği boya getirir; konumu bir sonraki turda yeniden uygula.</summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _lastPlace = default;
        Dispatcher.InvokeAsync(() =>
        {
            if (_editing) { _lastPlace = _editRect; WindowTools.Place(_hwnd, _editRect); }
            else Follow();
        }, DispatcherPriority.Background);
    }

    protected override void OnClosed(EventArgs e)
    {
        _follow.Stop();
        _keeper?.Dispose();
        base.OnClosed(e);
    }
}

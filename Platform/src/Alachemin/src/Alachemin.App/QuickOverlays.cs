using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Alachemin.Core.Geometry;
using Alachemin.Core.Output;
using Alachemin.Core.Pipeline;
using Alachemin.Windows.Overlay;
using Frame = Alachemin.Core.Capture.Frame;

namespace Alachemin.App;

/// <summary>
/// Oyunun üstünde duran koyu çeviri kutuları (WP-H): tam ekran çevirisi (her blok kendi yerinde), ek alan kutusu ve
/// serbest alan sonucu için ortak pencere. Pencere ekran piksel dikdörtgenini kaplar; kutular pencereye göre piksel yerlerindedir.
/// Varsayılan olarak tıklama geçirgen ve odak almaz; <c>clickable</c> açıkken tıklama <see cref="Dismissed"/>'ı tetikler.
/// WGC yalnız kaynak pencereyi yakaladığı için bu pencere OCR'a karışmaz (kaynak bir ekransa yakalamadan gizlenir).
/// </summary>
public sealed class BoxesOverlay : Window
{
    public sealed record Item(PixelRect Rect, string Text);

    private readonly Canvas _canvas = new() { Background = Brushes.Transparent };
    private readonly bool _clickable;
    private IntPtr _hwnd;
    private IReadOnlyList<Item> _items = [];
    private PixelRect _screen;

    public BoxesOverlay(bool clickable)
    {
        _clickable = clickable;
        Title = "Alachemin çeviri kutusu";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        Content = _canvas;
        if (clickable) MouseLeftButtonDown += (_, _) => Dismissed?.Invoke();
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            WindowTools.MakeOverlay(_hwnd);
            WindowTools.SetClickThrough(_hwnd, !_clickable);
        };
    }

    /// <summary>Kullanıcı kutuya tıkladı (yalnız tıklanabilir kutuda).</summary>
    public event Action? Dismissed;

    /// <summary>Pencereyi <paramref name="screen"/> (ekran pikseli) üzerine koyar ve kutuları çizer.</summary>
    public void Present(PixelRect screen, IReadOnlyList<Item> items)
    {
        _items = items;
        _screen = screen;
        if (!IsVisible)
        {
            Left = -32000; Top = -32000; Width = 10; Height = 10;
            Show();
        }
        WindowTools.ExcludeFromCapture(_hwnd, OverlayWindow.SourceIsMonitor);
        WindowTools.Place(_hwnd, screen);
        Dispatcher.InvokeAsync(Layout, DispatcherPriority.Background);
    }

    private void Layout()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        _canvas.Children.Clear();
        const double pad = 3;
        double needed = 0;
        foreach (var it in _items)
        {
            double x = it.Rect.X / dpi.DpiScaleX, y = it.Rect.Y / dpi.DpiScaleY;
            double w = it.Rect.Width / dpi.DpiScaleX, h = it.Rect.Height / dpi.DpiScaleY;
            // Yazı boyu kutu yüksekliğine ve genişliğine sığacak en büyük boy; sığmazsa kutu aşağı uzar.
            var size = FitFont.Fit(it.Text, w - 2 * pad, h - 2 * pad, 9, 40);
            var text = new TextBlock
            {
                Text = it.Text,
                FontSize = size,
                FontWeight = FontWeights.Medium,
                Foreground = Brushes.White,
                TextWrapping = TextWrapping.Wrap,
            };
            var box = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xEC, 0x10, 0x12, 0x18)),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(pad),
                Width = Math.Max(20, w),
                MinHeight = h,
                Child = text,
            };
            // Uzayan kutu pencerenin altından taşıp kesilmesin: yukarı kayar, o da yetmezse pencere büyür.
            box.Measure(new Size(box.Width, double.PositiveInfinity));
            var tall = box.DesiredSize.Height;
            needed = Math.Max(needed, tall);
            y = Math.Max(0, Math.Min(y, _screen.Height / dpi.DpiScaleY - tall));
            Canvas.SetLeft(box, x);
            Canvas.SetTop(box, y);
            _canvas.Children.Add(box);
        }
        var px = (int)Math.Ceiling(needed * dpi.DpiScaleY);
        WindowTools.Place(_hwnd, px > _screen.Height ? LineFit.GrowDown(_screen, px, WindowTools.ScreenAt(_screen)) : _screen);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Dispatcher.InvokeAsync(Layout, DispatcherPriority.Background);
    }
}

/// <summary>
/// "Alan seçip çevir": o anki kareyi dondurup oyun penceresinin üstünde gösterir; kullanıcı fareyle dikdörtgen sürükler.
/// Sonuç kareye oranlı alandır (Esc / kapatma = null). Pencere odak alır (Esc için).
/// </summary>
public sealed class FreezeSelectWindow : Window
{
    private readonly TaskCompletionSource<NormRect?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Grid _root = new() { Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Cross };
    private readonly Rectangle _selection;
    private System.Windows.Point? _start;

    public FreezeSelectWindow(Frame frame)
    {
        Title = "Alachemin alan seç";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;

        var bitmap = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null, frame.Bgra, frame.Stride);
        bitmap.Freeze();
        var accent = new SolidColorBrush(Color.FromRgb(0x6E, 0xE7, 0xC8));
        _selection = new Rectangle
        {
            Stroke = accent, StrokeThickness = 2, StrokeDashArray = [4, 3],
            Fill = new SolidColorBrush(Color.FromArgb(0x30, 0x6E, 0xE7, 0xC8)),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed, IsHitTestVisible = false,
        };
        var hint = new TextBlock
        {
            Text = Dil.T("Çevrilecek yazının üstünde fareyle bir dikdörtgen sürükle · Esc: vazgeç", "Drag a rectangle over the text to translate · Esc: cancel"),
            Foreground = Brushes.White, FontSize = 14, Margin = new Thickness(14, 10, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
        };
        _root.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Fill, IsHitTestVisible = false });
        _root.Children.Add(new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0x38, 0, 0, 0)), IsHitTestVisible = false });
        _root.Children.Add(_selection);
        _root.Children.Add(hint);
        Content = _root;

        _root.MouseLeftButtonDown += (_, e) =>
        {
            _start = e.GetPosition(_root);
            _root.CaptureMouse();
        };
        _root.MouseMove += (_, e) =>
        {
            if (_start is not { } s) return;
            var p = e.GetPosition(_root);
            _selection.Margin = new Thickness(Math.Min(s.X, p.X), Math.Min(s.Y, p.Y), 0, 0);
            _selection.Width = Math.Abs(p.X - s.X);
            _selection.Height = Math.Abs(p.Y - s.Y);
            _selection.Visibility = Visibility.Visible;
        };
        _root.MouseLeftButtonUp += (_, e) =>
        {
            if (_start is not { } s) return;
            _start = null;
            _root.ReleaseMouseCapture();
            var p = e.GetPosition(_root);
            var area = FreeArea.FromDrag(s.X, s.Y, p.X, p.Y, _root.ActualWidth, _root.ActualHeight);
            if (area is null) { _selection.Visibility = Visibility.Collapsed; return; } // tıklama; yeniden dene
            _result.TrySetResult(area);
            Close();
        };
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
    }

    /// <summary>Pencereyi kaynak pencerenin ekran pikseli üstüne koyar ve seçimi bekler.</summary>
    public Task<NormRect?> RunAsync(PixelRect screen)
    {
        Left = -32000; Top = -32000; Width = 10; Height = 10;
        Show();
        var hwnd = new WindowInteropHelper(this).Handle;
        // Başka ölçekli ekrana geçince WPF kendi önerdiği boya getirir; oyunun tam üstüne yeniden konur.
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(() => WindowTools.Place(hwnd, screen));
        WindowTools.Place(hwnd, screen);
        Activate();
        Focus();
        return _result.Task;
    }

    protected override void OnClosed(EventArgs e)
    {
        _result.TrySetResult(null);
        base.OnClosed(e);
    }
}

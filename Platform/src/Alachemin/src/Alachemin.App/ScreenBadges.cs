using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Alachemin.Core.Geometry;
using Alachemin.Windows.Overlay;

namespace Alachemin.App;

/// <summary>"Ekranları tanı": her monitörün ortasında 3 sn büyük numara (1 = ana ekran). Tıklama geçirgen, odak almaz.</summary>
internal static class ScreenBadges
{
    private const int Size = 260;

    public static void ShowAll()
    {
        foreach (var m in Monitors.All()) Show(m);
    }

    private static void Show(MonitorInfo m)
    {
        var accent = (Color)ColorConverter.ConvertFromString("#7FD4E6");
        var text = new TextBlock
        {
            Text = m.Number.ToString(),
            FontSize = 150, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var caption = new TextBlock
        {
            Text = m.Primary ? "Ana ekran" : $"{m.Bounds.Width}×{m.Bounds.Height}",
            FontSize = 18, Foreground = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 22),
        };
        var grid = new Grid();
        grid.Children.Add(text);
        grid.Children.Add(caption);
        var window = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
            Topmost = true, ShowActivated = false, ResizeMode = ResizeMode.NoResize, Width = 10, Height = 10, Left = -32000, Top = -32000,
            Content = new Border
            {
                CornerRadius = new CornerRadius(36), Child = grid,
                Background = new SolidColorBrush(Color.FromArgb(225, 18, 20, 28)),
                BorderBrush = new SolidColorBrush(accent), BorderThickness = new Thickness(4),
            },
        };
        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            WindowTools.MakeOverlay(hwnd);
            // Ekranın ölçeği farklıysa WPF pencereyi kendi önerdiği yere alır; o ekranın ölçeğiyle yeniden ortalanır.
            window.DpiChanged += (_, e) => window.Dispatcher.InvokeAsync(() => Center(hwnd, e.NewDpi.DpiScaleX));
            Center(hwnd, VisualTreeHelper.GetDpi(window).DpiScaleX);
        };

        // Fiziksel piksellerle, monitörün tam ortasına.
        void Center(IntPtr hwnd, double scale)
        {
            var b = m.Bounds;
            var px = (int)(Size * Math.Max(1, scale));
            WindowTools.Place(hwnd, new PixelRect(b.X + (b.Width - px) / 2, b.Y + (b.Height - px) / 2, px, px));
        }
        window.Show();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) => { timer.Stop(); window.Close(); };
        timer.Start();
    }
}

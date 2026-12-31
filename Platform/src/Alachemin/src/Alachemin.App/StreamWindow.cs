using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Alachemin.Core.Pipeline;
using Alachemin.Core.Settings;

namespace Alachemin.App;

/// <summary>
/// "Alachemin Yayın": sıradan (en üstte olmayan) 1280×720 pencere, düz kroma zemin (yeşil/mavi/siyah) ve üstünde güncel çeviri.
/// OBS tarayıcı kaynağı kullanamayan uygulamalar bu pencereyi yakalayıp kromayı keser. Görünüm, katmanla aynı altyazı stilidir.
/// </summary>
public sealed class StreamWindow : Window
{
    private readonly Func<AppSettings> _settings;
    private readonly TextBlock _speaker;
    private readonly StackPanel _previous = new();
    private readonly TextBlock _text;
    private readonly Border _box;
    private SubtitleState _state = SubtitleState.Empty;

    public StreamWindow(Func<AppSettings> settings)
    {
        _settings = settings;
        Title = "Alachemin Yayın";
        Width = 1280;
        Height = 720;
        MinWidth = 320;
        MinHeight = 180;
        ShowActivated = false;
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/alachemin.ico"));

        _speaker = new TextBlock { FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 2), Visibility = Visibility.Collapsed };
        _text = new TextBlock { FontWeight = FontWeights.Medium, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        var stack = new StackPanel();
        stack.Children.Add(_previous);
        stack.Children.Add(_speaker);
        stack.Children.Add(_text);
        _box = new Border
        {
            CornerRadius = new CornerRadius(10),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 40),
            Child = stack,
            Visibility = Visibility.Collapsed,
        };
        Content = _box;
        SizeChanged += (_, _) => Refresh();
        Refresh();
    }

    /// <summary>Herhangi bir iş parçacığından çağrılabilir.</summary>
    public void Display(SubtitleState state) => Dispatcher.InvokeAsync(() => { _state = state; Refresh(); });

    /// <summary>Zemin rengi ya da görünüm ayarı değişti.</summary>
    public void ApplySettings() => Dispatcher.InvokeAsync(Refresh);

    private void Refresh()
    {
        var s = _settings();
        Background = new SolidColorBrush(SubtitleLook.FromHex(StreamChroma.Hex(s.StreamBackground)));
        var text = SubtitleLook.TextOf(_state);
        var failed = _state.Status == SubtitleStatus.Failed;
        _text.Text = text ?? "";
        SubtitleLook.Apply(_text, _speaker, _box, s.Style, _state, failed);
        // Yazı boyu pencere yüksekliğiyle orantılı; en çok seçilen satır kadar, sığmazsa küçülür.
        var size = Math.Clamp(ActualHeight * 0.06, 12, 120);
        _speaker.FontSize = Math.Max(11, size * 0.7);
        var full = s.Style.BoxFullWidth;
        _box.HorizontalAlignment = full ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        _box.MaxWidth = full ? double.PositiveInfinity : Math.Max(100, ActualWidth * 0.9);
        var frame = s.Style.Frame && !full;
        if (frame) _box.Width = Math.Max(100, ActualWidth * 0.9); else _box.Width = double.NaN;
        SubtitleLook.FitLines(_text, (full ? ActualWidth - 16 : _box.MaxWidth) - size * 1.2 - (frame ? 3 : 0), size, s.Style.MaxLines);
        _box.MinHeight = frame ? size * 1.3 * Math.Min(2, s.Style.MaxLines) + size * 0.45 : 0;
        _box.CornerRadius = new CornerRadius(full ? 0 : frame ? 14 : 10);
        SubtitleLook.ApplyPrevious(_previous, s.Style, _state, size, failed);
        _box.Padding = new Thickness(size * 0.6, size * 0.2, size * 0.6, size * 0.25);
        _box.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }
}

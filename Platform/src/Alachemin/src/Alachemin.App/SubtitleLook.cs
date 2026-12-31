using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Alachemin.Core.Output;
using Alachemin.Core.Pipeline;
using Alachemin.Core.Settings;

namespace Alachemin.App;

/// <summary>Altyazı görünümü (<see cref="SubtitleStyle"/>) WPF öğelerine: ekran katmanı ve yayın penceresi aynı kodu kullanır.</summary>
internal static class SubtitleLook
{
    /// <summary>Yazı tipi, renk, kontur, kutu ve konuşmacı ayarını uygular (yazı boyu çağıranın işi).</summary>
    public static void Apply(TextBlock text, TextBlock speaker, Border box, SubtitleStyle st, SubtitleState state, bool failed)
    {
        var font = new FontFamily(st.FontFamily);
        text.FontFamily = font;
        text.FontWeight = st.Bold ? FontWeights.Bold : FontWeights.SemiBold;
        speaker.FontFamily = font;
        text.Foreground = failed ? new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x8A)) : new SolidColorBrush(FromHex(st.TextColor));
        text.Effect = st.Outline
            ? new DropShadowEffect { BlurRadius = 2 + st.OutlineStrength * 1.2, ShadowDepth = st.OutlineStrength * 0.3, Opacity = 1, Color = Colors.Black }
            : null;
        box.Background = st.Box
            ? new SolidColorBrush(Color.FromArgb((byte)Math.Round(st.BoxOpacity * 2.55), 0x0B, 0x0E, 0x16))
            : Brushes.Transparent;
        var frame = st.Frame && !st.BoxFullWidth;
        box.BorderBrush = frame ? new SolidColorBrush(Color.FromArgb(0x5C, 0xFF, 0xFF, 0xFF)) : null;
        box.BorderThickness = new Thickness(frame ? 1.5 : 0);
        speaker.Foreground = new SolidColorBrush(FromHex(st.SpeakerColors ? SpeakerPalette.ColorFor(state.Speaker) : SpeakerPalette.Default));
        speaker.Text = state.Speaker ?? "";
        speaker.Visibility = state.Speaker is null || failed || !st.ShowSpeaker ? Visibility.Collapsed : Visibility.Visible;
        if (st.SpeakerInline && st.ShowSpeaker && !failed) InlineSpeakers(text, state.Speaker, speaker.Foreground, st);
        if (st.SpeakerInline) speaker.Visibility = Visibility.Collapsed;
    }

    private static readonly System.Text.RegularExpressions.Regex LineLabel = new(@"^(?<name>\p{Lu}[\p{L}0-9.'\-]{0,15}(?: \p{Lu}[\p{L}0-9.'\-]{0,15}){0,2}):\s+(?<rest>.*)$");

    /// <summary>
    /// "Ad: metin" biçimi: satırın konuşmacısı ilk satırın başına, sonraki satırlardaki "Ad:" etiketleri (ikinci konuşmacı)
    /// kendi rengiyle yazılır. Metnin kendisi TextBlock.Text yerine Inlines olarak kurulur.
    /// </summary>
    private static void InlineSpeakers(TextBlock text, string? speaker, Brush mainBrush, SubtitleStyle st)
    {
        var body = text.Text;
        if (string.IsNullOrEmpty(body)) return;
        var lines = body.Split('\n');
        var labeled = speaker is not null || lines.Skip(1).Any(l => LineLabel.IsMatch(l));
        if (!labeled) return;
        text.Inlines.Clear();
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) text.Inlines.Add(new LineBreak());
            var line = lines[i];
            string? name = i == 0 ? speaker : null;
            var m = LineLabel.Match(line);
            if (m.Success && (i > 0 || speaker is null)) { name = m.Groups["name"].Value; line = m.Groups["rest"].Value; }
            if (name is not null)
            {
                var brush = i == 0 && speaker is not null ? mainBrush : new SolidColorBrush(FromHex(st.SpeakerColors ? SpeakerPalette.ColorFor(name) : SpeakerPalette.Default));
                text.Inlines.Add(new Run(name + ": ") { Foreground = brush });
            }
            text.Inlines.Add(new Run(line));
        }
    }

    /// <summary>
    /// Yazıyı <paramref name="width"/> genişlikte en çok <paramref name="maxLines"/> satıra sığdırır: sığmayan uzun çeviri
    /// küçülür (<see cref="LineFit"/>), en küçük boyda da sığmazsa sonuna "…" gelir. WPF TextBlock'ta MaxLines yok; sabit satır yüksekliği kullanılır.
    /// </summary>
    public static void FitLines(TextBlock text, double width, double fontSize, int maxLines)
    {
        text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.ClipToBounds = true;
        text.MaxHeight = double.PositiveInfinity;
        LineFit.Scale(k =>
        {
            text.FontSize = fontSize * k;
            text.LineHeight = fontSize * k * 1.3;
            text.Measure(new Size(Math.Max(1, width), double.PositiveInfinity));
            return (int)Math.Round(text.DesiredSize.Height / text.LineHeight);
        }, maxLines);
        text.MaxHeight = text.LineHeight * maxLines + 0.5;
    }

    /// <summary>
    /// "Önceki satırları üstte tut": durumdaki önceki satırları (en yeni en altta) soluk, küçük ve tek satır olarak
    /// <paramref name="previous"/> panelinde çizer. Ayar kapalıysa ya da hata gösteriliyorsa panel boşalır.
    /// </summary>
    public static void ApplyPrevious(StackPanel previous, SubtitleStyle st, SubtitleState state, double fontSize, bool failed)
    {
        previous.Children.Clear();
        if (!st.StackPrevious || failed || state.Previous is not { Count: > 0 } lines) return;
        var shown = lines.Skip(Math.Max(0, lines.Count - st.StackCount)).ToArray();
        var color = new SolidColorBrush(FromHex(st.TextColor));
        for (var i = 0; i < shown.Length; i++)
        {
            var fromNewest = shown.Length - 1 - i; // 0 = en yeni önceki satır
            var line = shown[i];
            previous.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(line.Speaker) || !st.ShowSpeaker ? line.Text : line.Speaker + ": " + line.Text,
                FontFamily = new FontFamily(st.FontFamily),
                FontSize = Math.Max(10, fontSize * 0.78),
                FontWeight = st.Bold ? FontWeights.Bold : FontWeights.Normal,
                Foreground = color,
                Opacity = fromNewest == 0 ? 0.6 : 0.35,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                Margin = new Thickness(0, 0, 0, 2),
                Effect = st.Outline ? new DropShadowEffect { BlurRadius = 2 + st.OutlineStrength * 0.8, ShadowDepth = st.OutlineStrength * 0.2, Opacity = 1, Color = Colors.Black } : null,
            });
        }
    }

    /// <summary>Durumdan gösterilecek metin (hazır/çevriliyor: çeviri; hata: uyarı; yoksa null).</summary>
    public static string? TextOf(SubtitleState s) => s.Status switch
    {
        SubtitleStatus.Ready => s.Target,
        SubtitleStatus.Translating => s.Target, // önceki çeviri sürümü varsa göster, yoksa boş kal (titreme olmasın)
        SubtitleStatus.Failed => "⚠ " + s.Error,
        _ => null,
    };

    public static Color FromHex(string hex) =>
        Color.FromRgb(Convert.ToByte(hex.Substring(1, 2), 16), Convert.ToByte(hex.Substring(3, 2), 16), Convert.ToByte(hex.Substring(5, 2), 16));
}

namespace Alachemin.Core.Pipeline;

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<SubtitleStatus>))]
public enum SubtitleStatus
{
    /// <summary>Ekranda altyazı yok.</summary>
    Empty,
    /// <summary>Kaynak metin göründü, çeviri bekleniyor.</summary>
    Translating,
    /// <summary>Çeviri hazır.</summary>
    Ready,
    /// <summary>Çeviri başarısız; <see cref="SubtitleState.Error"/> sebebi söyler.</summary>
    Failed,
}

/// <summary>
/// Çıkışların (katman, OBS, TV, arayüz) gösterdiği tek gerçek: şu anki altyazı ve çevirisi.
/// </summary>
public sealed record SubtitleState(
    long Id,
    SubtitleStatus Status,
    string Source,
    string? Speaker,
    string? Target,
    string? Error,
    string? Engine,
    long Milliseconds,
    bool FromCache,
    SourceGeometry? Geometry = null,
    string? SpeakerColor = null,
    IReadOnlyList<StackedLine>? Previous = null)
{
    public static SubtitleState Empty { get; } = new(0, SubtitleStatus.Empty, "", null, null, null, null, 0, false);
}

/// <summary>
/// Orijinal altyazının pencere içindeki yeri ve satır yüksekliği (pencereye oranlı). Katman çeviriyi aynı yerde ve
/// aynı boyda gösterir; OBS/TV sayfası yazı boyunu buna göre ölçekler.
/// </summary>
public sealed record SourceGeometry(Geometry.NormRect Box, double LineHeight, int LineCount)
{
    /// <param name="lines">OCR satırları (kutular kırpılan alana oranlı).</param>
    /// <param name="area">Kırpılan alanın pencere içindeki yeri.</param>
    public static SourceGeometry? From(IReadOnlyList<Reading.OcrLine> lines, Geometry.NormRect area)
    {
        var real = lines.Where(l => l.Width > 0 && l.Height > 0 && l.Text.Trim().Length > 0).ToArray();
        if (real.Length == 0) return null;
        var left = real.Min(l => l.X);
        var top = real.Min(l => l.Y);
        var right = real.Max(l => l.X + l.Width);
        var bottom = real.Max(l => l.Y + l.Height);
        var heights = real.Select(l => l.Height).Order().ToArray();
        var median = heights[heights.Length / 2];
        var box = new Geometry.NormRect(
            area.Left + left * area.Width, area.Top + top * area.Height,
            area.Left + right * area.Width, area.Top + bottom * area.Height);
        return new SourceGeometry(box, median * area.Height, real.Length);
    }
}

/// <summary>Yeni satırın üstünde soluk gösterilen önceki satır (konuşmacı + çeviri).</summary>
public sealed record StackedLine(string? Speaker, string Text);

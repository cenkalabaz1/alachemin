using System.Text.RegularExpressions;
using Alachemin.Core.Geometry;

namespace Alachemin.Core.Settings;

/// <summary>
/// Altyazı görünümü (yazı tipi, renk, kontur, arka plan kutusu, satır sayısı, konuşmacı). Aynı kayıt PC katmanına,
/// OBS'a ve TV'ye uygulanır. Yazı BOYU ayrı ayarda durur (<see cref="AppSettings.OverlayScale"/>). Spesifikasyon §5.8, §11.
/// </summary>
public sealed record SubtitleStyle
{
    /// <summary>Seçilebilen yazı tipleri: Windows'ta hep bulunan, okunaklı olanlar (OBS/TV'de yoksa tarayıcı yedeğe düşer).</summary>
    public static readonly string[] Fonts =
        ["Segoe UI", "Bahnschrift", "Arial", "Verdana", "Tahoma", "Calibri", "Trebuchet MS", "Georgia", "Consolas"];

    public string FontFamily { get; init; } = "Segoe UI";

    /// <summary>Yazı rengi, "#RRGGBB".</summary>
    public string TextColor { get; init; } = "#FFFFFF";

    /// <summary>Kontur / gölge.</summary>
    public bool Outline { get; init; } = true;

    /// <summary>Kontur / gölge gücü, 1–10.</summary>
    public int OutlineStrength { get; init; } = 4;

    /// <summary>Arka plan kutusu (orijinal altyazıyı örtmek için açık kalması önerilir).</summary>
    public bool Box { get; init; } = true;

    /// <summary>Kutu donukluğu yüzdesi, 0 (şeffaf) – 100 (tam dolu).</summary>
    public int BoxOpacity { get; init; } = 90;

    /// <summary>En çok satır, 1–3; sığmayan metin "…" ile kesilir.</summary>
    public int MaxLines { get; init; } = 3;

    public bool ShowSpeaker { get; init; } = true;

    /// <summary>Konuşmacı adı metnin başında, aynı satırda ve renkli ("Lucia: …"); kapalı = adın ayrı satırda, üstte.</summary>
    public bool SpeakerInline { get; init; } = true;

    /// <summary>Konuşmacı adı, ada göre sabit bir renkle yazılır (<see cref="Pipeline.SpeakerPalette"/>).</summary>
    public bool SpeakerColors { get; init; }

    /// <summary>Arka plan kutusu tüm bant genişliğini kaplar (kapalı = yazı kadar).</summary>
    public bool BoxFullWidth { get; init; }

    /// <summary>
    /// Sabit yazı boyu: çeviri oyun yazısının ölçülen boyuna göre değişmez, hep aynı boyda kalır (boy yalnız
    /// <see cref="AppSettings.OverlayScale"/> ile ayarlanır). Kapalı = oyun yazısının boyunu izler.
    /// </summary>
    public bool FixedSize { get; init; } = true;

    /// <summary>
    /// Sabit çerçeve: kutu ince kenarlıklı, köşeleri yuvarlak; genişliği ve en az iki satırlık yüksekliği satırdan satıra
    /// değişmez (yazı kısalıp uzayınca kutu zıplamaz). <see cref="BoxFullWidth"/> açıkken uygulanmaz.
    /// </summary>
    public bool Frame { get; init; } = true;

    /// <summary>Kalın yazı.</summary>
    public bool Bold { get; init; }

    /// <summary>Satır değişince önceki 1–2 satırı soluk olarak yenisinin üstünde tut (kapalı = yeni satır öncekinin yerine geçer).</summary>
    public bool StackPrevious { get; init; }

    /// <summary>Üstte tutulacak önceki satır sayısı, 1–2.</summary>
    public int StackCount { get; init; } = 2;

    private static readonly Regex Hex = new("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

    public SubtitleStyle Sanitized() => this with
    {
        FontFamily = Fonts.FirstOrDefault(f => string.Equals(f, FontFamily?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "Segoe UI",
        TextColor = TextColor is not null && Hex.IsMatch(TextColor.Trim()) ? TextColor.Trim().ToUpperInvariant() : "#FFFFFF",
        OutlineStrength = Math.Clamp(OutlineStrength, 1, 10),
        BoxOpacity = Math.Clamp(BoxOpacity, 0, 100),
        MaxLines = Math.Clamp(MaxLines, 1, 3),
        StackCount = Math.Clamp(StackCount, 1, 2),
    };
}

/// <summary>
/// Altyazının ekranda kalma süresi (SONRA-PATCH 3). Süre çevirinin göründüğü andan sayılır.
/// </summary>
public sealed record DisplayTiming
{
    /// <summary>En kısa gösterim (sn): daha yeni satır gelse de bu süre dolmadan değişmez.</summary>
    public double MinSeconds { get; init; } = 1.2;

    /// <summary>En uzun gösterim (sn); 0 = sınırsız (orijinal kalkana kadar).</summary>
    public double MaxSeconds { get; init; } = 8;

    /// <summary>Okuma hızı (karakter/sn): çeviri en az uzunluk/hız sn kalır; 0 = kapalı.</summary>
    public double CharsPerSecond { get; init; } = 15;

    /// <summary>Orijinal yazı ekrandan kalktıktan sonra çevirinin tutulduğu süre (sn), en çok 3.</summary>
    public double HoldSeconds { get; init; } = 0.5;

    public const double MaxHold = 3;

    public DisplayTiming Sanitized()
    {
        var min = Math.Clamp(Fix(MinSeconds, 1.2), 0, 10);
        var max = Fix(MaxSeconds, 8);
        max = max <= 0 ? 0 : Math.Clamp(Math.Max(max, min), 1, 60);
        var cps = Fix(CharsPerSecond, 15);
        return new DisplayTiming
        {
            MinSeconds = min,
            MaxSeconds = max,
            CharsPerSecond = cps <= 0 ? 0 : Math.Clamp(cps, 5, 60),
            HoldSeconds = Math.Clamp(Fix(HoldSeconds, 0.5), 0, MaxHold),
        };
    }

    private static double Fix(double v, double fallback) => double.IsFinite(v) ? v : fallback;
}

/// <summary>Oyuna özel görünüm ve yerleşim (SONRA-PATCH 4 / V3). Boş oyun adı = genel profil.</summary>
/// <param name="Name">Kütüphanede gösterilen ad (anahtar küçük harfli olduğu için yazıldığı gibi saklanır).</param>
/// <param name="LastUsedUtc">Profilin son kaydedildiği / kullanıldığı an (kütüphane sıralaması).</param>
public sealed record GameProfile(SubtitleStyle Style, OverlayPlacement Placement, int OverlayScale, NormRect SubtitleArea, NormRect? CustomBand = null, IReadOnlyList<Alachemin.Core.Pipeline.ExtraRegion>? ExtraRegions = null,
    string? Name = null, DateTime? LastUsedUtc = null,
    string? SourceWindowTitle = null, string? SourceWindowProcess = null, int? OverlayScreen = null)
{
    public GameProfile Sanitized() => this with
    {
        Style = (Style ?? new SubtitleStyle()).Sanitized(),
        Placement = Enum.IsDefined(Placement) ? Placement : OverlayPlacement.Above,
        OverlayScale = Math.Clamp(OverlayScale, 50, 200),
        SubtitleArea = SubtitleArea.Normalized(),
        CustomBand = CustomBand?.Normalized(),
        ExtraRegions = Alachemin.Core.Pipeline.ExtraRegions.Sanitize(ExtraRegions),
        Name = string.IsNullOrWhiteSpace(Name) ? null : Name.Trim().Length > 80 ? Name.Trim()[..80] : Name.Trim(),
        SourceWindowTitle = string.IsNullOrWhiteSpace(SourceWindowTitle) ? null : SourceWindowTitle.Trim().Length > 260 ? SourceWindowTitle.Trim()[..260] : SourceWindowTitle.Trim(),
        SourceWindowProcess = string.IsNullOrWhiteSpace(SourceWindowProcess) ? null : SourceWindowProcess.Trim(),
        OverlayScreen = OverlayScreen is null ? null : Math.Clamp(OverlayScreen.Value, 0, 8),
    };
}

/// <summary>Yayın penceresinin zemin renkleri (kroma anahtarı için düz renk).</summary>
public static class StreamChroma
{
    public static readonly string[] Names = ["green", "blue", "black"];

    public static bool IsKnown(string? name) => name is not null && Names.Contains(name);

    /// <summary>Zemin rengi (#RRGGBB); bilinmeyen ad yeşil sayılır.</summary>
    public static string Hex(string? name) => name switch
    {
        "blue" => "#0047BB",
        "black" => "#000000",
        _ => "#00B140",
    };
}

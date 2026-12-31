namespace Alachemin.Core.Settings;

/// <summary>
/// Kararlılaştırıcı ve cümle birleştirici için çözülmüş sayılar (arayüz hız modu: Hızlı / Dengeli / Doğru).
/// Spesifikasyon (arayüz envanteri §2.3, §2.5): hız modu, bozuk ve yarım okunan satır bekleme sürgüleri.
/// </summary>
/// <param name="StableReads">Yeni metnin gösterilmesi için gereken aynı okuma sayısı (noktalamayla biten temiz metin yine ilk okumada geçer).</param>
/// <param name="GarbledSeconds">Bozuk görünen okumanın aynı kalması gereken süre.</param>
/// <param name="IncompleteSeconds">Cümle bitmemiş (noktalamasız) metnin, ilk görüldüğü andan sayılarak en çok ne kadar bekletildiği; 0 = bekletme yok.</param>
/// <param name="JoinSeconds">Yarım satırın devamının beklendiği süre (<see cref="Pipeline.SentenceJoiner.Window"/>).</param>
public sealed record SpeedTuning(int StableReads, double GarbledSeconds, double IncompleteSeconds, double JoinSeconds)
{
    /// <summary>Bugüne kadarki sabit değerler: 2 okuma, 700 ms, bekletme yok, 5 sn.</summary>
    public static SpeedTuning Balanced { get; } = new(2, 0.7, 0, 5);
}

/// <summary>
/// Çeviri hızı ayarı: üç hazır mod ve "Gelişmiş" sürgüler. <see cref="Custom"/> kapalıyken sayılar modun hazır değerinden gelir;
/// sürgü oynatılınca <see cref="Custom"/> açılır ve sürgü değerleri kullanılır. Varsayılan Dengeli = eski sabit değerler.
/// </summary>
public sealed record TranslationSpeed
{
    public const string Fast = "fast", Balanced = "balanced", Accurate = "accurate";

    public static readonly string[] Modes = [Fast, Balanced, Accurate];

    public string Mode { get; init; } = Balanced;

    /// <summary>Gelişmiş sürgüler kullanılıyor (mod yerine).</summary>
    public bool Custom { get; init; }

    public int StableReads { get; init; } = 2;
    public double GarbledSeconds { get; init; } = 0.7;
    public double IncompleteSeconds { get; init; }
    public double JoinSeconds { get; init; } = 5;

    public static SpeedTuning Preset(string? mode) => mode switch
    {
        Fast => new SpeedTuning(1, 0.4, 0, 3),
        Accurate => new SpeedTuning(3, 1.0, 0.5, 8),
        _ => SpeedTuning.Balanced,
    };

    /// <summary>Uygulanacak sayılar (hep sınırlı).</summary>
    public SpeedTuning Resolve() => Clamp(Custom ? new SpeedTuning(StableReads, GarbledSeconds, IncompleteSeconds, JoinSeconds) : Preset(Mode));

    public static SpeedTuning Clamp(SpeedTuning t) => new(
        Math.Clamp(t.StableReads, 1, 4),
        Math.Clamp(Finite(t.GarbledSeconds, 0.7), 0.2, 2.0),
        Math.Clamp(Finite(t.IncompleteSeconds, 0), 0, 1.5),
        Math.Clamp(Finite(t.JoinSeconds, 5), 1, 10));

    /// <summary>Geçersiz mod Dengeli olur, sürgü değerleri sınırlanır; sürgüler hazır mod seçilince o modun değerlerini gösterir.</summary>
    public TranslationSpeed Sanitized()
    {
        var mode = Modes.Contains(Mode) ? Mode : Balanced;
        var shown = Clamp(new SpeedTuning(StableReads, GarbledSeconds, IncompleteSeconds, JoinSeconds));
        if (!Custom) shown = Preset(mode);
        return new TranslationSpeed
        {
            Mode = mode,
            Custom = Custom,
            StableReads = shown.StableReads,
            GarbledSeconds = shown.GarbledSeconds,
            IncompleteSeconds = shown.IncompleteSeconds,
            JoinSeconds = shown.JoinSeconds,
        };
    }

    private static double Finite(double v, double fallback) => double.IsFinite(v) ? v : fallback;
}

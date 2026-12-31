namespace Alachemin.Core.Settings;

/// <summary>
/// Dublaj (sesli okuma) ayarları (SONRA-PATCH 2, spec §10 "Hızlı" motor). Ses kimliği boşsa ilk Türkçe ses
/// kullanılır; kayıtlı ses ya da cihaz artık yoksa varsayılana dönülür.
/// </summary>
public sealed record DubbingSettings
{
    public const int MaxSpeakers = 60;

    /// <summary>Ses seviyesi, 0–100.</summary>
    public int Volume { get; init; } = 100;

    /// <summary>Konuşma hızı, 0.5–2.0 (1 = normal).</summary>
    public double Rate { get; init; } = 1.0;

    /// <summary>Perde, 0.5–1.5 (1 = normal).</summary>
    public double Pitch { get; init; } = 1.0;

    /// <summary>Varsayılan ses kimliği; boş = ilk Türkçe ses.</summary>
    public string VoiceId { get; init; } = "";

    /// <summary>Çıkış cihazı kimliği; boş = sistem varsayılanı.</summary>
    public string DeviceId { get; init; } = "";

    /// <summary>Yeni satır gelince çalan okuma kesilsin (açık = önceki davranış).</summary>
    public bool InterruptOnNew { get; init; } = true;

    /// <summary>Konuşmacı eşlemesi yoksa, ≥2 Türkçe ses varken sesleri konuşmacı adına göre dönüşümlü kullan.</summary>
    public bool AutoAlternate { get; init; }

    /// <summary>Dublaj konuşurken oyunun ses oturumunu kıs (varsayılan kapalı).</summary>
    public bool DuckGame { get; init; }

    /// <summary>Kısıldığında oyun sesi, mevcut seviyenin yüzdesi, 0–100 (varsayılan 40).</summary>
    public int DuckPercent { get; init; } = 40;

    /// <summary>Konuşmacı adı (küçük harfli) → ses kimliği.</summary>
    public Dictionary<string, string> SpeakerVoices { get; init; } = new();

    public static string SpeakerKey(string? name) => (name ?? "").Trim().ToLowerInvariant();

    public DubbingSettings Sanitized()
    {
        var map = new Dictionary<string, string>();
        foreach (var (key, value) in SpeakerVoices ?? new())
        {
            var k = SpeakerKey(key);
            if (k.Length == 0 || k.Length > 60 || string.IsNullOrWhiteSpace(value) || map.Count >= MaxSpeakers) continue;
            map[k] = value.Trim();
        }
        return this with
        {
            Volume = Math.Clamp(Volume, 0, 100),
            DuckPercent = Math.Clamp(DuckPercent, 0, 100),
            Rate = Math.Clamp(double.IsFinite(Rate) ? Rate : 1.0, 0.5, 2.0),
            Pitch = Math.Clamp(double.IsFinite(Pitch) ? Pitch : 1.0, 0.5, 1.5),
            VoiceId = (VoiceId ?? "").Trim(),
            DeviceId = (DeviceId ?? "").Trim(),
            SpeakerVoices = map,
        };
    }
}

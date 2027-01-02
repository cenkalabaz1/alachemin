using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Alachemin.Core.Geometry;
using Alachemin.Core.Pipeline;

namespace Alachemin.Core.Settings;

/// <summary>Çeviri motoru seçimi.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TranslatorKind>))]
public enum TranslatorKind
{
    /// <summary>İnternetsiz yerel model (A8'de gelir).</summary>
    Offline,
    DeepL,
    /// <summary>OpenAI uyumlu herhangi bir uç: OpenAI, Ollama, LM Studio, vb.</summary>
    OpenAiCompatible,
    Gemini,
    Claude,
}


/// <summary>Çeviri katmanının oyun penceresindeki yeri.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OverlayPlacement>))]
public enum OverlayPlacement
{
    /// <summary>Orijinal altyazının üstüne, onu örterek (varsayılan).</summary>
    Cover,
    /// <summary>Orijinal altyazının hemen üstünde; orijinal görünür kalır.</summary>
    Above,
    /// <summary>Pencerenin en altında, sabit.</summary>
    Bottom,
    /// <summary>Pencerenin en üstünde, sabit.</summary>
    Top,
    /// <summary>Kullanıcının konumlandırma modunda sürükleyip bıraktığı yer (<see cref="AppSettings.CustomBand"/>).</summary>
    Custom,
}
/// <summary>Çevirinin nerede gösterileceği; birden çok seçilebilir.</summary>
[Flags]
[JsonConverter(typeof(JsonStringEnumConverter<OutputTargets>))]
public enum OutputTargets
{
    None = 0,
    Overlay = 1,
    Obs = 2,
    Tv = 4,
}

/// <summary>
/// Düz metin ayarlar (settings.json). SIR İÇERMEZ — anahtarlar <see cref="ISecretStore"/>'da durur.
/// </summary>
public sealed record AppSettings
{
    /// <summary>2: kısayol varsayılanları değişti (1.0.7). Küçük sürümlü kayıt <see cref="Sanitized"/>'da bir kez yükseltilir.</summary>
    public int SchemaVersion { get; init; } = CurrentSchema;
    private const int CurrentSchema = 2;

    /// <summary>Okunacak pencerenin başlığı (yakalama seçimi; tutamaç oturumlar arası saklanmaz).</summary>
    public string? SourceWindowTitle { get; init; }

    /// <summary>Okunacak pencerenin uygulaması (ör. msedge); başlık değişince pencere bununla bulunur.</summary>
    public string? SourceWindowProcess { get; init; }

    /// <summary>Altyazı okuma alanı.</summary>
    public NormRect SubtitleArea { get; init; } = NormRect.SubtitleBand;

    /// <summary>Ana alana ek, oyun profiline bağlı adlı okuma alanları (en çok 3; WP-H).</summary>
    public List<ExtraRegion> ExtraRegions { get; init; } = [];

    public TranslatorKind Translator { get; init; } = TranslatorKind.Offline;

    /// <summary>Çevrimdışı motorda kullanılan model (Models.ModelSpec.Id).</summary>
    public string OfflineModel { get; init; } = "opus-mt-tc-big-en-tr";

    /// <summary>Çeviride "sen" hitabı (oyun diyaloğu). Şimdilik TranslateGemma uygular; OPUS-MT'de etkisi yok.</summary>
    public bool InformalAddress { get; init; } = true;

    /// <summary>OpenAI uyumlu uç adresi. Varsayılan yerel Ollama.</summary>
    public string LlmBaseUrl { get; init; } = "http://127.0.0.1:11434/v1";

    public string LlmModel { get; init; } = "qwen2.5:7b";

    /// <summary>Claude model kimliği.</summary>
    public string ClaudeModel { get; init; } = "claude-haiku-5-5";

    /// <summary>Gemini model adı.</summary>
    public string GeminiModel { get; init; } = "gemini-2.5-flash";

    /// <summary>Oynanan oyunun adı (isteğe bağlı); dil modeline bağlam olarak verilir. Değişince tüm bağlam sıfırlanır.</summary>
    public string GameName { get; init; } = "";

    /// <summary>Çeviri hızı (Hızlı / Dengeli / Doğru + Gelişmiş sürgüler); varsayılan Dengeli = eski sabit değerler.</summary>
    public TranslationSpeed Speed { get; init; } = new();

    /// <summary>Çevrimdışı motorların (OPUS-MT, Gemma) işlemci iş parçacığı sayısı, 1–8. Model yeniden yüklenince geçerli olur.</summary>
    public int OfflineThreads { get; init; } = 4;

    /// <summary>Kullanıcının çeviri talimatına eklediği metin (en çok <see cref="MaxExtraInstruction"/> karakter).</summary>
    public string ExtraInstruction { get; init; } = "";

    public const int MaxExtraInstruction = 1000;

    public OutputTargets Outputs { get; init; } = OutputTargets.Overlay;

    /// <summary>Katmanın yeri (önizlemede "Çeviri burada" kutusu bunu gösterir).</summary>
    /// <summary>Varsayılan: oyunun kendi yazısının üstünde (orijinali kapatmaz).</summary>
    public OverlayPlacement Placement { get; init; } = OverlayPlacement.Above;

    /// <summary>Özel yerleşimde katmanın kaynak pencereye oranlı bandı (null = henüz konumlandırılmadı).</summary>
    public NormRect? CustomBand { get; init; }

    /// <summary>Katman fare tıklamalarını oyuna geçirir (varsayılan açık). Kapalıyken katman fareyi alır.</summary>
    public bool OverlayClickThrough { get; init; } = true;

    /// <summary>Eylem → tuş birleşimi ("Ctrl+Alt+B"); bkz. <see cref="HotkeyActions"/>. Eksik/geçersiz olan varsayılana döner.</summary>
    public Dictionary<string, string> Shortcuts { get; init; } = HotkeyMap.Defaults();

    /// <summary>Pencereyi kapatınca uygulama sistem tepsisine küçülür (varsayılan kapalı).</summary>
    public bool MinimizeToTray { get; init; }

    /// <summary>Yayın penceresi ("Alachemin Yayın": düz renk zeminli, yakalanabilir pencere) açık mı.</summary>
    public bool StreamWindow { get; init; }

    /// <summary>Yayın penceresinin zemin rengi: "green", "blue" ya da "black".</summary>
    public string StreamBackground { get; init; } = "green";

    /// <summary>Katman yazı boyu yüzdesi (orijinal altyazı boyuna göre; 50–200).</summary>
    public int OverlayScale { get; init; } = 100;

    /// <summary>Altyazı görünümü (yazı tipi, renk, kontur, kutu, satır sayısı, konuşmacı); katman, OBS ve TV aynısını kullanır.</summary>
    public SubtitleStyle Style { get; init; } = new();

    /// <summary>Altyazının ekranda kalma süresi.</summary>
    public DisplayTiming Timing { get; init; } = new();

    /// <summary>Oyuna özel görünüm/yerleşim/alan profilleri (anahtar: küçük harfli oyun adı; "" = genel).</summary>
    public Dictionary<string, GameProfile> Profiles { get; init; } = new();

    public const int MaxProfiles = 100;

    /// <summary>
    /// Kütüphane otomatik tanı: pencere adından ya da okunan altyazılardaki özel adlardan oyun tanınınca o oyuna geçilir ve
    /// hazır sözlüğü kurulur (kullanıcının terimleri korunur).
    /// </summary>
    public bool AutoGame { get; init; } = true;

    /// <summary>Adsız satırlar: Auto = oyun hep "Ad: …" yazıyorsa adsızlar atlanır (görev ipuçları hariç).</summary>
    [System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<Pipeline.NamelessLines>))]
    public Pipeline.NamelessLines NamelessLines { get; init; } = Pipeline.NamelessLines.Auto;

    /// <summary>Çeviriyi sesli oku (Windows sesi).</summary>
    public bool Dubbing { get; init; }

    /// <summary>Dublaj ses/hız/perde, ses ve cihaz seçimi, kuyruk davranışı, karakter sesleri (SONRA-PATCH 2).</summary>
    public DubbingSettings DubbingOptions { get; init; } = new();

    /// <summary>Sunucuyu yerel ağa aç (TV için). Kapalıyken yalnız bu bilgisayar erişir.</summary>
    public bool ServerLan { get; init; }

    /// <summary>OBS/TV için yerel sunucunun portu.</summary>
    public int ServerPort { get; init; } = 47811;

    /// <summary>Arayüz dili; şimdilik yalnız "tr".</summary>
    public string UiLanguage { get; init; } = "tr";

    /// <summary>Arayüz teması: "dark", "light" ya da "system" (Windows'u izler).</summary>
    public string UiTheme { get; init; } = "dark";

    /// <summary>Vurgu rengi: mint, blue, violet, amber, rose ya da sokak stili sunset, gold, neon.</summary>
    public string UiAccent { get; init; } = "sunset";

    /// <summary>"comfortable" ya da "compact".</summary>
    public string UiDensity { get; init; } = "comfortable";

    /// <summary>Açılışta güncelleme denetlensin mi (yalnız bildirir, kendiliğinden kurmaz).</summary>
    public bool UpdateCheckOnStart { get; init; } = true;

    /// <summary>Çeviri katmanı hangi ekranda: 0 = kaynak pencerenin üstünde (varsayılan), 1.. = o ekranın tamamına göre.</summary>
    public int OverlayScreen { get; init; }

    /// <summary>Alachemin hesap sunucusu adresi; boş = bu bilgisayar (http://localhost:49755). Güncelleme de buradan gelir. Hesaba kaydedilmez.</summary>
    public string AccountServer { get; init; } = "";

    public static readonly string[] UiAccents = ["mint", "blue", "violet", "amber", "rose", "sunset", "gold", "neon"];

    /// <summary>Geçersiz/sınır dışı değerleri düzeltir (elle düzenlenmiş dosyaya karşı).</summary>
    public AppSettings Sanitized() => this with
    {
        SubtitleArea = SubtitleArea.Normalized(),
        ExtraRegions = Pipeline.ExtraRegions.Sanitize(ExtraRegions),
        ExtraInstruction = (ExtraInstruction ?? "") is { Length: > MaxExtraInstruction } longText ? longText[..MaxExtraInstruction] : ExtraInstruction ?? "",
        LlmBaseUrl = string.IsNullOrWhiteSpace(LlmBaseUrl) ? "http://127.0.0.1:11434/v1" : LlmBaseUrl.Trim(),
        LlmModel = (LlmModel ?? "").Trim(),
        ClaudeModel = string.IsNullOrWhiteSpace(ClaudeModel) ? "claude-haiku-5-5" : ClaudeModel.Trim(),
        GeminiModel = string.IsNullOrWhiteSpace(GeminiModel) ? "gemini-2.5-flash" : GeminiModel.Trim(),
        OfflineThreads = Math.Clamp(OfflineThreads, 1, 8),
        Speed = (Speed ?? new TranslationSpeed()).Sanitized(),
        OverlayScale = Math.Clamp(OverlayScale, 50, 200),
        Style = (Style ?? new SubtitleStyle()).Sanitized(),
        Timing = (Timing ?? new DisplayTiming()).Sanitized(),
        DubbingOptions = (DubbingOptions ?? new DubbingSettings()).Sanitized(),
        Profiles = SanitizedProfiles(),
        CustomBand = CustomBand?.Normalized(),
        SchemaVersion = Math.Max(SchemaVersion, CurrentSchema),
        Shortcuts = HotkeyMap.Sanitize(SchemaVersion < CurrentSchema ? HotkeyMap.Upgrade(Shortcuts) : Shortcuts),
        StreamBackground = StreamChroma.IsKnown(StreamBackground) ? StreamBackground : "green",
        Placement = Enum.IsDefined(Placement) ? Placement : OverlayPlacement.Above,
        ServerPort = ServerPort is >= 1024 and <= 65535 ? ServerPort : 47811,
        UiLanguage = UiLanguage == "en" ? "en" : "tr",
        UiTheme = UiTheme is "dark" or "light" or "system" ? UiTheme : "dark",
        UiAccent = UiAccents.Contains(UiAccent) ? UiAccent : "sunset",
        UiDensity = UiDensity is "comfortable" or "compact" ? UiDensity : "comfortable",
        OverlayScreen = Math.Clamp(OverlayScreen, 0, 8),
        AccountServer = string.IsNullOrWhiteSpace(AccountServer) || Account.AccountClient.ParseServer(AccountServer) is null ? "" : AccountServer.Trim().TrimEnd('/'),
        GameName = (GameName ?? "").Trim() is { Length: > 80 } longName ? longName[..80] : (GameName ?? "").Trim(),
    };

    /// <summary>Arayüz formlarının topluca kaydettiği alanlar; öbürlerinin kendi istekleri vardır.</summary>
    private static readonly string[] UiFields = [nameof(Translator), nameof(LlmBaseUrl), nameof(LlmModel), nameof(ExtraInstruction), nameof(GameName),
        nameof(ClaudeModel), nameof(GeminiModel), nameof(AutoGame), nameof(NamelessLines)];

    /// <summary><paramref name="edits"/> içindeki <see cref="UiFields"/> alanlarını alır; gelmeyen ve listede olmayan alan değişmez.</summary>
    public AppSettings WithUiEdits(JsonObject edits)
    {
        var merged = JsonSerializer.SerializeToNode(this, JsonOptions)!.AsObject();
        foreach (var field in UiFields.Select(JsonNamingPolicy.CamelCase.ConvertName))
            if (edits.TryGetPropertyValue(field, out var value)) merged[field] = value?.DeepClone();
        return merged.Deserialize<AppSettings>(JsonOptions)!;
    }

    /// <summary>Profil anahtarı: kırpılmış, küçük harfli oyun adı (boş = genel).</summary>
    public static string ProfileKey(string? game) => (game ?? "").Trim().ToLowerInvariant();

    private Dictionary<string, GameProfile> SanitizedProfiles()
    {
        var result = new Dictionary<string, GameProfile>();
        foreach (var (key, value) in Profiles ?? new())
        {
            if (value is null || result.Count >= MaxProfiles) continue;
            result[ProfileKey(key)] = value.Sanitized();
        }
        return result;
    }

    /// <summary>Etkin görünüm/yerleşim/alanı <paramref name="game"/> adlı profile yazar (boş ad = genel).</summary>
    public AppSettings WithProfileSaved(string? game)
    {
        var key = ProfileKey(game);
        var profiles = new Dictionary<string, GameProfile>(Profiles ?? new());
        var name = profiles.TryGetValue(key, out var old) && !string.IsNullOrWhiteSpace(old.Name) ? old.Name : (game ?? "").Trim();
        profiles[key] = new GameProfile(Style, Placement, OverlayScale, SubtitleArea, CustomBand, Pipeline.ExtraRegions.Sanitize(ExtraRegions),
            name.Length > 0 ? name : null, DateTime.UtcNow, SourceWindowTitle, SourceWindowProcess, OverlayScreen);
        return this with { Profiles = profiles };
    }

    /// <summary>Kütüphaneden oyun profilini siler. Genel profil (boş ad) silinmez. Etkin görünüm değişmez.</summary>
    public AppSettings WithoutProfile(string? game)
    {
        var key = ProfileKey(game);
        if (key.Length == 0 || Profiles is null || !Profiles.ContainsKey(key)) return this;
        var profiles = new Dictionary<string, GameProfile>(Profiles);
        profiles.Remove(key);
        return this with { Profiles = profiles };
    }

    /// <summary>
    /// Oyun adı <paramref name="previousGame"/>'den bu ayarın <see cref="GameName"/>'ine değişti: eski oyunun etkin
    /// görünümü kaydedilir, yeni oyunun profili (yoksa genel profil, o da yoksa mevcut görünüm) etkin olur.
    /// </summary>
    public AppSettings SwitchedGame(string? previousGame)
    {
        var saved = WithProfileSaved(previousGame);
        if (!saved.Profiles.TryGetValue(ProfileKey(GameName), out var p) && !saved.Profiles.TryGetValue("", out p)) return saved;
        return saved with
        {
            Style = p.Style, Placement = p.Placement, OverlayScale = p.OverlayScale, SubtitleArea = p.SubtitleArea, CustomBand = p.CustomBand, ExtraRegions = Pipeline.ExtraRegions.Sanitize(p.ExtraRegions),
            // Her oyunun kendi kaynağı (pencere ya da ekran) ve katman ekranı; profilde yoksa mevcut kalır.
            SourceWindowTitle = p.SourceWindowTitle ?? SourceWindowTitle,
            SourceWindowProcess = p.SourceWindowTitle is null ? SourceWindowProcess : p.SourceWindowProcess,
            OverlayScreen = p.OverlayScreen ?? OverlayScreen,
        };
    }

    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };
}

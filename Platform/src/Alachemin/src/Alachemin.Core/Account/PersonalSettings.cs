using System.Text.Json;
using System.Text.Json.Nodes;
using Alachemin.Core.Settings;

namespace Alachemin.Core.Account;

/// <summary>Eşitlemede yapılacak iş.</summary>
public enum SyncStep { Same, Push, Pull, Ask }

/// <summary>
/// Hesaba kaydedilen KİŞİSELLEŞTİRME: ayarların yalnız beyaz listedeki alanları. Çeviri motoru ve model ayarları,
/// sunucu/güncelleme ayarları, API anahtarları (zaten settings.json'da değil) ve geçmiş hesaba gitmez. Sözlük ve kütüphane dosyaları: PersonalFiles.
/// Liste bilerek beyaz listedir: ayarlara yeni alan eklenince, buraya yazılmadıkça hesaba gitmez.
/// </summary>
public static class PersonalSettings
{
    /// <summary>Hesaba giden alanlar (settings.json'daki camelCase adlarıyla).</summary>
    public static IReadOnlyList<string> Keys { get; } =
    [
        "uiLanguage", "uiTheme", "uiAccent", "uiDensity",
        "style", "timing", "overlayScale", "placement", "customBand", "overlayClickThrough", "streamBackground",
        "sourceWindowTitle", "sourceWindowProcess", "subtitleArea", "extraRegions",
        "gameName", "profiles", "autoGame", "namelessLines",
        "shortcuts", "minimizeToTray",
        "dubbing", "dubbingOptions",
    ];

    /// <summary>Arayüzde "hesaba kaydedilenler" listesi (bilgi amaçlı).</summary>
    public static IReadOnlyList<string> Synced { get; } =
    [
        "Tema, vurgu rengi, yoğunluk ve arayüz dili",
        "Altyazı görünümü, ekranda kalma süresi, yazı boyu ve katman yeri",
        "Okuma alanı, ek alanlar ve kaynak pencere",
        "Oyun adı ve oyun profilleri",
        "Kısayollar ve tepsiye küçültme",
        "Seslendirme tercihleri",
        "Oyun sözlüklerin ve eklediğin kütüphaneler",
    ];

    /// <summary>Arayüzde "hesaba kaydedilmeyenler" listesi için (bilgi amaçlı).</summary>
    public static IReadOnlyList<string> NeverSynced { get; } =
    [
        "Çeviri motoru ve model seçimi, hız ve talimat ayarları",
        "API anahtarları ve eşleme anahtarları",
        "Çeviri geçmişi ve indirilen modeller",
        "Bu bilgisayara özgü olanlar: çıkış seçimi (OBS/TV), katman ekranı, yerel sunucu, güncelleme",
    ];

    /// <summary>Ayarların kişiselleştirme kısmı (hesaba gönderilecek nesne).</summary>
    public static JsonObject Extract(AppSettings settings)
    {
        var all = JsonSerializer.SerializeToNode(settings.Sanitized(), AppSettings.JsonOptions)!.AsObject();
        var result = new JsonObject();
        foreach (var key in Keys)
            if (all.TryGetPropertyValue(key, out var value)) result[key] = value?.DeepClone();
        return WithoutMachineFields(result);
    }

    /// <summary>
    /// Listedeki alanların içinde kalan, bu bilgisayara özgü değerler (ses çıkış cihazı, profilin katman ekranı) olmadan kopya.
    /// Eski sürümün hesaba yazdığı kayıt da karşılaştırmadan önce buradan geçer.
    /// </summary>
    public static JsonObject WithoutMachineFields(JsonObject personal)
    {
        var o = personal.DeepClone().AsObject();
        (o["dubbingOptions"] as JsonObject)?.Remove("deviceId");
        if (o["profiles"] is JsonObject profiles)
            foreach (var (_, p) in profiles) (p as JsonObject)?.Remove("overlayScreen");
        return o;
    }

    /// <summary>
    /// Hesaptaki kişiselleştirmeyi yerel ayarların üstüne uygular. Yalnız beyaz listedeki alanlar alınır; motor ayarları
    /// ve listede olmayan her şey yerelde olduğu gibi kalır. Bozuk/uyumsuz alan yok sayılır.
    /// </summary>
    public static AppSettings Apply(AppSettings local, JsonObject personal)
    {
        var merged = JsonSerializer.SerializeToNode(local, AppSettings.JsonOptions)!.AsObject();
        personal = WithoutMachineFields(personal);
        // Bu bilgisayarın ses cihazı ve profil ekranları yerinde kalır.
        if (personal["dubbingOptions"] is JsonObject d) d["deviceId"] = local.DubbingOptions?.DeviceId;
        if (personal["profiles"] is JsonObject profiles)
            foreach (var (key, p) in profiles)
                if (p is JsonObject po && local.Profiles?.GetValueOrDefault(key)?.OverlayScreen is { } screen) po["overlayScreen"] = screen;
        foreach (var key in Keys)
        {
            if (!personal.TryGetPropertyValue(key, out var value)) continue;
            var before = merged[key]?.DeepClone();
            merged[key] = value?.DeepClone();
            try { _ = merged.Deserialize<AppSettings>(AppSettings.JsonOptions); }
            catch (JsonException) { merged[key] = before; }   // bu alan okunamadı: yerel değer kalır
        }
        var result = merged.Deserialize<AppSettings>(AppSettings.JsonOptions) ?? local;
        // Hesaptaki kaydı eski sürüm yazmış olabilir; kaydın sürümü hesapta yoktur. Burada zaten aynıysa kullanıcının kendi seçimidir.
        if (personal["shortcuts"] is { } kayit && !JsonNode.DeepEquals(kayit, JsonSerializer.SerializeToNode(local.Shortcuts, AppSettings.JsonOptions))) result = result with { Shortcuts = HotkeyMap.Upgrade(result.Shortcuts) };
        return result.Sanitized();
    }

    /// <summary>
    /// Eşitlemede sıradaki adım. İki taraf da son eşitlemeden beri değiştiyse (ya da yeni girişte farklıysa) hiçbiri ezilmez, kullanıcıya sorulur.
    /// </summary>
    public static SyncStep Next(JsonObject? account, JsonObject local, bool accountChanged, bool localChanged, bool firstLogin) =>
        account is null ? SyncStep.Push
        : SameAs(WithoutMachineFields(account), local) ? SyncStep.Same
        : firstLogin || accountChanged == localChanged ? SyncStep.Ask
        : accountChanged ? SyncStep.Pull : SyncStep.Push;

    /// <summary>İki kişiselleştirme aynı mı (alan sırası önemsiz).</summary>
    public static bool SameAs(JsonObject a, JsonObject b) => JsonNode.DeepEquals(a, b);
}

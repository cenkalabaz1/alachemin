using System.Text.Json;

namespace Alachemin.Core.Settings;

/// <summary>Sırların (API anahtarları, eşleme anahtarları) saklandığı yer. Değerler hiçbir zaman günlüğe yazılmaz.</summary>
public interface ISecretStore
{
    string? Get(string name);
    void Set(string name, string? value);
    bool Has(string name);
}

/// <summary>Bilinen sır adları; arayüzden yalnız bunlar yazılabilir.</summary>
public static class SecretNames
{
    public const string DeepLKey = "deepl.key";
    public const string OpenAiKey = "openai.key";
    public const string GeminiKey = "gemini.key";
    public const string ClaudeKey = "claude.key";
    public const string LocalLlmKey = "local-llm.key";
    public const string ServerAccessKey = "server.access-key";
    /// <summary>TV için kısa anahtar (kumandayla yazılabilsin diye); yalnız yerel ağ açıkken geçerli.</summary>
    public const string ServerTvKey = "server.tv-key";
    /// <summary>Paylaşım dosyalarını (.alpack) imzalayan özel anahtar (PKCS#8, base64).</summary>
    public const string PackSigningKey = "pack.signing-key";
    /// <summary>Alachemin hesabının oturum anahtarı (hesap sunucusunun çerezi); çıkışta silinir.</summary>
    public const string AccountSession = "account.session";

    public static IReadOnlyList<string> UserEditable { get; } =
        [DeepLKey, OpenAiKey, GeminiKey, ClaudeKey, LocalLlmKey];

    public static bool IsUserEditable(string name) => UserEditable.Contains(name);
}

/// <summary>settings.json okuma/yazma. Bozuk dosya varsayılana döner, eskisi .bad olarak saklanır.</summary>
public sealed class JsonSettingsStore(string path)
{
    public string Path { get; } = path;

    public AppSettings Load()
    {
        if (!File.Exists(Path)) return new AppSettings();
        try
        {
            var loaded = JsonSerializer.Deserialize<AppSettings>(AtomicFile.Read(Path).AsSpan().TrimStart("\uFEFF"u8), AppSettings.JsonOptions);
            return (loaded ?? new AppSettings()).Sanitized();
        }
        catch (JsonException)
        {
            try { File.Copy(Path, Path + ".bad", overwrite: true); } catch (IOException) { }
            return new AppSettings();
        }
    }

    /// <summary>Her başarılı kayıttan sonra (hesap eşitlemesi dinler).</summary>
    public event Action<AppSettings>? Saved;

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        AtomicFile.Write(Path, JsonSerializer.SerializeToUtf8Bytes(settings.Sanitized(), AppSettings.JsonOptions));
        Saved?.Invoke(settings);
    }
}

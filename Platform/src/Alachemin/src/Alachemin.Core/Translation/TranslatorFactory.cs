using Alachemin.Core.Settings;

namespace Alachemin.Core.Translation;

/// <summary>Ayarlara göre motor kurar. Anahtar eksikse anlaşılır bir hata veren motor döner (uygulama çökmez).</summary>
public static class TranslatorFactory
{
    /// <param name="offline">Çevrimdışı motor (model indirildiyse); yüklemesi pahalı olduğu için uygulama tek kopya tutar.</param>
    public static ITranslator Create(AppSettings s, ISecretStore secrets, HttpClient http, Func<ITranslator?>? offline = null) => s.Translator switch
    {
        TranslatorKind.DeepL => Need(secrets, SecretNames.DeepLKey, "DeepL", key => new DeepLTranslator(http, key)),
        TranslatorKind.OpenAiCompatible => new OpenAiCompatibleTranslator(http, s.LlmBaseUrl, s.LlmModel, LlmKey(s, secrets)),
        TranslatorKind.Gemini => Need(secrets, SecretNames.GeminiKey, "Gemini", key => new GeminiTranslator(http, s.GeminiModel, key)),
        TranslatorKind.Claude => Need(secrets, SecretNames.ClaudeKey, "Claude", key => new ClaudeTranslator(key, s.ClaudeModel)),
        TranslatorKind.Offline => offline?.Invoke() ?? new UnavailableTranslator("offline:nomodel", "Çevrimdışı model indirilmedi (Çeviri sayfası → Çevrimdışı model → İndir)."),
        _ => new UnavailableTranslator("none", "Çeviri motoru seçilmedi."),
    };

    /// <summary>Yerel adres (Ollama/LM Studio) yerel anahtarı, uzak adres OpenAI anahtarını kullanır.</summary>
    private static string? LlmKey(AppSettings s, ISecretStore secrets) =>
        Uri.TryCreate(s.LlmBaseUrl, UriKind.Absolute, out var u) && u.IsLoopback
            ? secrets.Get(SecretNames.LocalLlmKey)
            : secrets.Get(SecretNames.OpenAiKey) ?? secrets.Get(SecretNames.LocalLlmKey);

    private static ITranslator Need(ISecretStore secrets, string name, string label, Func<string, ITranslator> make)
    {
        var key = secrets.Get(name);
        return string.IsNullOrWhiteSpace(key)
            ? new UnavailableTranslator(label.ToLowerInvariant() + ":nokey", $"{label} anahtarı girilmedi (Çeviri sayfası → Anahtarlar).")
            : make(key);
    }
}

/// <summary>Kullanılamayan motor: her istekte sebebini söyler.</summary>
public sealed class UnavailableTranslator(string name, string reason) : ITranslator
{
    public string Name { get; } = name;
    public string Reason { get; } = reason;
    public Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct) => throw new TranslationException(Reason);
}

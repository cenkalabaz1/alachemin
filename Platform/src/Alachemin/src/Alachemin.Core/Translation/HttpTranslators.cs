using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Alachemin.Core.Settings;

namespace Alachemin.Core.Translation;

/// <summary>HTTP tabanlı motorlar için ortak hata çevirisi.</summary>
internal static class Http
{
    public static async Task<JsonNode> SendJsonAsync(HttpClient http, HttpRequestMessage request, string engine, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct);
        }
        catch (HttpRequestException e)
        {
            throw new TranslationException($"{engine}: sunucuya ulaşılamadı ({SecretMasker.Mask(e.Message)}).", e);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new TranslationException($"{engine}: yanıt zaman aşımına uğradı.", e);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new RateLimitException(Describe(engine, response.StatusCode, body), RetryAfterOf(response));
            if (!response.IsSuccessStatusCode)
                throw new TranslationException(Describe(engine, response.StatusCode, body));
            try
            {
                return JsonNode.Parse(body) ?? throw new TranslationException($"{engine}: boş yanıt.");
            }
            catch (System.Text.Json.JsonException e)
            {
                throw new TranslationException($"{engine}: yanıt okunamadı.", e);
            }
        }
    }

    /// <summary>Retry-After başlığı (saniye ya da tarih); yoksa null.</summary>
    internal static TimeSpan? RetryAfterOf(HttpResponseMessage response)
    {
        var h = response.Headers.RetryAfter;
        if (h?.Delta is { } delta) return delta;
        if (h?.Date is { } date) return date - DateTimeOffset.UtcNow;
        return null;
    }

    private static string Describe(string engine, HttpStatusCode code, string body)
    {
        var hint = code switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "anahtar geçersiz ya da yetkisiz",
            HttpStatusCode.NotFound => "adres ya da model bulunamadı",
            HttpStatusCode.TooManyRequests => "istek sınırı aşıldı, biraz bekle",
            (HttpStatusCode)456 => "kota doldu",
            >= HttpStatusCode.InternalServerError => "sunucu hatası",
            _ => "istek reddedildi",
        };
        // Sunucu hata gövdesinde gönderdiğimiz anahtarı yankılayabilir (örn. "Incorrect API key provided: sk-…").
        var detail = SecretMasker.Mask(body);
        if (detail.Length > 200) detail = detail[..200]; // önce maskele: ortadan kesilen anahtar tanınmaz
        return $"{engine}: {hint} (HTTP {(int)code}). {detail}".Trim();
    }
}

/// <summary>DeepL /v2/translate. ":fx" ile biten anahtar ücretsiz uca gider. Bağlam "context" alanıyla verilir.</summary>
public sealed class DeepLTranslator(HttpClient http, string apiKey) : ITranslator
{
    public string Name => "deepl";

    public async Task<string> TranslateAsync(TranslationRequest r, CancellationToken ct)
    {
        var host = apiKey.EndsWith(":fx", StringComparison.Ordinal) ? "api-free.deepl.com" : "api.deepl.com";
        // Sözlük terimleri XML yer tutucusuyla korunur; DeepL etiket içini çevirmez.
        var slots = (IReadOnlyList<GlossaryTerm>)[];
        var text = r.Text;
        if (r.Glossary.Count > 0) (text, slots) = new Glossary(r.Glossary).Protect(r.Text);
        var body = new JsonObject
        {
            ["text"] = new JsonArray(text),
            ["source_lang"] = r.SourceLanguage.ToUpperInvariant(),
            ["target_lang"] = r.TargetLanguage.ToUpperInvariant(),
        };
        if (r.Context.Count > 0)
            body["context"] = string.Join("\n", r.Context.Select(c => c.Source));
        if (slots.Count > 0)
        {
            body["tag_handling"] = "xml";
            body["ignore_tags"] = new JsonArray("x");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://{host}/v2/translate")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("DeepL-Auth-Key", apiKey);
        var json = await Http.SendJsonAsync(http, request, "DeepL", ct);
        var translated = json["translations"]?[0]?["text"]?.GetValue<string>()?.Trim()
                         ?? throw new TranslationException("DeepL: yanıtta çeviri yok.");
        return slots.Count > 0 ? Glossary.Restore(translated, slots) : translated;
    }
}

/// <summary>OpenAI uyumlu /chat/completions (OpenAI, Ollama, LM Studio, OpenRouter...). Anahtar isteğe bağlı.</summary>
public sealed class OpenAiCompatibleTranslator(HttpClient http, string baseUrl, string model, string? apiKey) : ITranslator
{
    public string Name => $"llm:{model}";

    public async Task<string> TranslateAsync(TranslationRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(model)) throw new TranslationException("Model adı boş; Ayarlar → Çeviri'den bir model yaz.");
        var body = new JsonObject
        {
            ["model"] = model,
            ["temperature"] = 0,
            ["max_tokens"] = 400,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = PromptBuilder.System(r) },
                new JsonObject { ["role"] = "user", ["content"] = PromptBuilder.User(r) }),
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/chat/completions")
        {
            Content = JsonContent.Create(body),
        };
        if (!string.IsNullOrWhiteSpace(apiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        var json = await Http.SendJsonAsync(http, request, "Dil modeli", ct);
        var text = json["choices"]?[0]?["message"]?["content"]?.GetValue<string>()
                   ?? throw new TranslationException("Dil modeli: yanıtta metin yok.");
        return PromptBuilder.CleanReply(text, r.Speaker);
    }
}

/// <summary>Google Gemini generateContent.</summary>
public sealed class GeminiTranslator(HttpClient http, string model, string apiKey) : ITranslator
{
    public string Name => $"gemini:{model}";

    public async Task<string> TranslateAsync(TranslationRequest r, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = PromptBuilder.System(r) }) },
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = PromptBuilder.User(r) }),
            }),
            ["generationConfig"] = new JsonObject { ["temperature"] = 0, ["maxOutputTokens"] = 400 },
        };
        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Add("x-goog-api-key", apiKey);
        var json = await Http.SendJsonAsync(http, request, "Gemini", ct);
        var parts = json["candidates"]?[0]?["content"]?["parts"]?.AsArray();
        var text = parts is null ? null : string.Concat(parts.Select(p => p?["text"]?.GetValue<string>() ?? ""));
        if (string.IsNullOrWhiteSpace(text))
        {
            var reason = json["candidates"]?[0]?["finishReason"]?.GetValue<string>() ?? json["promptFeedback"]?["blockReason"]?.GetValue<string>();
            throw new TranslationException($"Gemini: çeviri dönmedi{(reason is null ? "" : $" ({reason})")}.");
        }
        return PromptBuilder.CleanReply(text, r.Speaker);
    }
}

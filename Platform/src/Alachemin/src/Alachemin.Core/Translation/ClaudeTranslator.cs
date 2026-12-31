using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta;
using Anthropic.Models.Beta.Messages;
using Alachemin.Core.Settings;

namespace Alachemin.Core.Translation;

/// <summary>
/// Anthropic Claude (resmî Anthropic C# SDK'sı). Altyazı kısa ve gecikmeye duyarlı olduğu için düşük "effort"
/// kullanılır. Güvenlik sınıflandırıcısı bir isteği reddederse sunucu tarafı yedek model devreye girer
/// (server-side fallback, "default" yönlendirme).
/// </summary>
public sealed class ClaudeTranslator(string apiKey, string model) : ITranslator
{
    public const string DefaultModel = "claude-haiku-5-5";

    private readonly AnthropicClient _client = new() { ApiKey = apiKey };

    public string Name => $"claude:{model}";

    public async Task<string> TranslateAsync(TranslationRequest r, CancellationToken ct)
    {
        var parameters = new MessageCreateParams
        {
            Model = model,
            MaxTokens = 2000,
            System = PromptBuilder.System(r),
            Messages = [new BetaUserMessageParam { Content = PromptBuilder.User(r) }],
            OutputConfig = new BetaOutputConfig { Effort = Effort.Low },
        };
        // Haiku 5.5 sunucu tarafı yedeği desteklemez (fallbacks → 400); yalnız diğer modellerde istenir.
        if (!model.Contains("haiku", StringComparison.OrdinalIgnoreCase))
            parameters = parameters with { Betas = [AnthropicBeta.ServerSideFallback2026_07_01], Fallbacks = new Default() };

        BetaMessage response;
        try
        {
            response = await _client.Beta.Messages.Create(parameters, ct);
        }
        catch (AnthropicRateLimitException e)
        {
            throw new RateLimitException("Claude: istek sınırı aşıldı, biraz bekle (HTTP 429).", null, e);
        }
        catch (AnthropicApiException e)
        {
            throw new TranslationException($"Claude: istek başarısız ({SecretMasker.Mask(e.Message)}).", e);
        }
        catch (HttpRequestException e)
        {
            throw new TranslationException($"Claude: sunucuya ulaşılamadı ({SecretMasker.Mask(e.Message)}).", e);
        }

        if (response.StopReason == "refusal")
            throw new TranslationException("Claude: bu satırı çevirmeyi reddetti.");

        var text = string.Concat(response.Content.Select(b => b.Value).OfType<BetaTextBlock>().Select(t => t.Text));
        if (string.IsNullOrWhiteSpace(text)) throw new TranslationException("Claude: yanıtta metin yok.");
        return PromptBuilder.CleanReply(text, r.Speaker);
    }
}

using System.Text.RegularExpressions;

namespace Alachemin.Core.Settings;

/// <summary>
/// Günlüğe ve hata iletilerine giden metinden anahtar/jeton benzeri değerleri siler (spec §6.4).
/// İki katman: bilinen gerçek anahtarlar (uygulama kaydeder) ve biçime bakan kalıplar (sk-…, ?k=…, Bearer …, x-api-key: …).
/// </summary>
public static partial class SecretMasker
{
    public const string Redacted = "***";
    private static readonly HashSet<string> Known = new(StringComparer.Ordinal);
    private static readonly Lock Gate = new();

    /// <summary>Gerçek bir anahtar değerini kaydeder; metinde aynen geçerse silinir. Çok kısa değerler (&lt;6) yok sayılır.</summary>
    public static void AddKnown(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret) || secret.Trim().Length < 6) return;
        lock (Gate) Known.Add(secret.Trim());
    }

    public static string Mask(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        string[] known;
        lock (Gate) known = [.. Known];
        foreach (var secret in known.OrderByDescending(s => s.Length))
            text = text.Replace(secret, Redacted, StringComparison.Ordinal);

        text = JsonField().Replace(text, "$1" + Redacted);
        text = Header().Replace(text, "$1" + Redacted);
        text = Scheme().Replace(text, "$1 " + Redacted);
        text = QueryParam().Replace(text, "$1" + Redacted);
        text = Prefixed().Replace(text, Redacted);
        text = DeepLKey().Replace(text, Redacted);
        return text;
    }

    // "api_key": "değer"  (JSON gövdesi)
    [GeneratedRegex("(\"(?:api[_-]?key|x-api-key|x-goog-api-key|access[_-]?token|token|authorization|password)\"\\s*:\\s*\")[^\"]+", RegexOptions.IgnoreCase)]
    private static partial Regex JsonField();

    // x-api-key: değer  /  Authorization: Bearer değer  (başlık satırı)
    [GeneratedRegex("\\b((?:x-api-key|x-goog-api-key|api-key|authorization)\\s*[:=]\\s*)(?:(?:Bearer|Basic|DeepL-Auth-Key)\\s+)?[^\\s,;\"']+", RegexOptions.IgnoreCase)]
    private static partial Regex Header();

    // Bearer xxx / DeepL-Auth-Key xxx
    [GeneratedRegex(@"\b(Bearer|DeepL-Auth-Key)\s+(?!\*\*\*)[A-Za-z0-9._~+/=:\-]{6,}", RegexOptions.IgnoreCase)]
    private static partial Regex Scheme();

    // ?k=xxx  &key=xxx  &api_key=xxx  &token=xxx
    [GeneratedRegex("([?&](?:k|key|api[_-]?key|token|access[_-]?token)=)[^&\\s\"']+", RegexOptions.IgnoreCase)]
    private static partial Regex QueryParam();

    // sk-…, sk-ant-…, AIza… (Google)
    [GeneratedRegex(@"\bsk-[A-Za-z0-9_\-]{8,}|\bAIza[0-9A-Za-z_\-]{20,}")]
    private static partial Regex Prefixed();

    // DeepL anahtarı: GUID biçimi, ücretsiz katmanda ":fx" ekli
    [GeneratedRegex(@"\b[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}(?::fx)?")]
    private static partial Regex DeepLKey();
}

using System.Text;

namespace Alachemin.Core.Translation;

/// <summary>
/// Dil modelleri (OpenAI uyumlu, Gemini, Claude) için istem metni. Metin bu proje için yazıldı.
/// Sistem kısmı sabit tutulur (önbelleğe uygun); değişen her şey kullanıcı mesajına girer.
/// </summary>
public static class PromptBuilder
{
    public static string System(TranslationRequest r)
    {
        var sb = new StringBuilder();
        sb.Append("You translate video game subtitles from ").Append(LanguageName(r.SourceLanguage))
          .Append(" into ").Append(LanguageName(r.TargetLanguage)).AppendLine(".");
        sb.AppendLine("The player reads your line on screen while the scene plays, so it must be short, natural and spoken-sounding.");
        sb.AppendLine("Rules:");
        sb.AppendLine("- Reply with the translated line only: no quotes, no notes, no speaker label, no alternatives.");
        sb.AppendLine("- Keep names of people, places, items and abilities as written unless the glossary says otherwise.");
        sb.AppendLine("- The text comes from OCR and may contain small recognition errors; translate what was clearly meant.");
        sb.AppendLine("- Use the earlier lines only to keep tone, gender and references consistent. Never translate them again.");
        sb.AppendLine("- Match the register of the speaker (casual, formal, rough) and keep profanity at the same strength.");
        sb.AppendLine("- Slang, greetings and goodbyes (\"Catch you round\", \"Have a good one\", \"I fuck with you guys\") carry their meaning, not their words: use what a native speaker would actually say.");
        if (r.TargetLanguage == "tr")
            sb.AppendLine(r.Informal
                ? "- Turkish: address people with the informal \"sen\" (plural \"siz\" only for groups); prefer everyday Turkish over literal word order. An exclamation like \"Wait!\" is an order (\"Dur!\"), not \"I am waiting\"."
                : "- Turkish: choose sen/siz from context and keep it consistent between the same speakers; prefer everyday Turkish over literal word order.");
        if (!string.IsNullOrWhiteSpace(r.ExtraInstruction))
        {
            sb.AppendLine("Additional instructions from the player:");
            sb.AppendLine(r.ExtraInstruction.Trim());
        }
        return sb.ToString();
    }

    public static string User(TranslationRequest r)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(r.GameName)) sb.Append("Game: ").AppendLine(r.GameName.Trim());
        if (r.Glossary.Count > 0)
        {
            sb.AppendLine("Glossary (use exactly):");
            foreach (var t in r.Glossary)
                sb.Append("- ").Append(t.Source).Append(" => ")
                  .AppendLine(string.IsNullOrWhiteSpace(t.Target) ? t.Source + " (keep as is)" : t.Target);
        }
        if (r.Context.Count > 0)
        {
            sb.AppendLine("Earlier lines (already translated):");
            foreach (var c in r.Context)
            {
                var who = c.Speaker is null ? "" : c.Speaker + ": ";
                sb.Append("- ").Append(who).Append(c.Source).Append(" => ").AppendLine(c.Target);
            }
        }
        sb.Append("Translate this line");
        if (r.Speaker is not null) sb.Append(" (spoken by ").Append(r.Speaker).Append(')');
        sb.AppendLine(":");
        sb.Append(r.Text);
        return sb.ToString();
    }

    /// <summary>Modelin yanıtını temizler: tırnak, "Çeviri:" öneki, konuşmacı etiketi, fazladan satırlar.</summary>
    public static string CleanReply(string reply, string? speaker)
    {
        var text = reply.Trim();
        // Bazı yerel modeller düşünce bloğu döndürür.
        var thinkEnd = text.LastIndexOf("</think>", StringComparison.OrdinalIgnoreCase);
        if (thinkEnd >= 0) text = text[(thinkEnd + 8)..].Trim();

        var firstBlank = text.IndexOf("\n\n", StringComparison.Ordinal);
        if (firstBlank > 0) text = text[..firstBlank];
        text = string.Join(' ', text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        foreach (var prefix in new[] { "Translation:", "Çeviri:", "Turkish:", "Türkçe:" })
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) text = text[prefix.Length..].TrimStart();
        if (speaker is not null && text.StartsWith(speaker + ":", StringComparison.OrdinalIgnoreCase))
            text = text[(speaker.Length + 1)..].TrimStart();

        if (text.Length >= 2 && IsQuote(text[0]) && IsQuote(text[^1])) text = text[1..^1].Trim();
        return text;
    }

    private static bool IsQuote(char c) => c is '"' or '“' or '”' or '«' or '»' or '\'';

    public static string LanguageName(string code) => code.ToLowerInvariant() switch
    {
        "en" => "English",
        "tr" => "Turkish",
        "ja" => "Japanese",
        "de" => "German",
        "fr" => "French",
        "es" => "Spanish",
        _ => code,
    };
}

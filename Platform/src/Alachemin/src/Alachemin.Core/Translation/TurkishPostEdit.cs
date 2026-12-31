using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Alachemin.Core.Translation;

/// <summary>
/// Çeviriden sonra Türkçe metne küçük biçim düzeltmeleri. Anlamı değiştirmez; yalnız yazım düzeni:
/// - fazla boşluklar, noktalama önündeki boşluk, noktalama sonrası eksik boşluk,
/// - cümle başı büyük harf (Türkçe kurallarıyla: i → İ, ı → I),
/// - kaynak soru/ünlem ile bitiyorsa ve çeviri noktayla bitiyorsa son işaret kaynağa uydurulur,
/// - tek başına kalan tırnak temizlenir.
/// </summary>
public static partial class TurkishPostEdit
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Gerçekten çift ünlüyle biten sözcükler (çiftleme düzeltmesi bunlara dokunmaz).</summary>
    private static readonly HashSet<string> KeepDoubled = ["tabii", "camii", "sanayii"];

    public static string Apply(string text, string source)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        var t = MultiSpace().Replace(text.Trim(), " ");
        t = SpaceBeforePunct().Replace(t, "$1");
        t = MissingSpaceAfterPunct().Replace(t, "$1 $2");
        t = FixQuestionForms(t, source);
        t = FixImperativeWait(t, source);
        t = DoubledEnding().Replace(t, m => KeepDoubled.Contains(m.Value.ToLowerInvariant())
            || source.Contains(m.Value, StringComparison.OrdinalIgnoreCase) /* özel ad: Renee, Tennessee */ ? m.Value : m.Groups[1].Value);
        t = BalanceQuotes(t);
        t = CapitalizeFirst(t);
        t = MatchEnding(t, source);
        return t;
    }

    /// <summary>
    /// Soru ekinin sık görülen iki makine çevirisi hatası:
    /// - şart kipi + soru eki: "Daha istersen mi?" → "Daha ister misin?" (ünlü uyumuyla misin/mısın/musun/müsün),
    /// - bitişik yazılan soru eki: "değilmi", "varmı", "yokmu", "tamammı" → ayrı yazılır.
    /// </summary>
    public static string FixQuestionForms(string t, string source = "")
    {
        // Kaynakta "if" varsa şart kipi doğrudur: "What if you die?" → "Ya ölürsen?".
        if (!SourceIf().IsMatch(source)) t = ConditionalQuestion().Replace(t, m =>
        {
            var stem = m.Groups[1].Value; // "ister", "yapar", "görür"
            var q = LastVowel(stem) switch
            {
                'a' or 'ı' or 'A' or 'I' => "mısın",
                'o' or 'u' or 'O' or 'U' => "musun",
                'ö' or 'ü' or 'Ö' or 'Ü' => "müsün",
                _ => "misin",
            };
            return stem + " " + q + m.Groups[3].Value;
        });
        return JoinedParticle().Replace(t, "$1 $2");
    }

    /// <summary>
    /// Emir kipindeki "Wait!" modelde "bekliyorum" oluyor (canlı testte "Oh, no, wait!" → "… bekliyorum").
    /// Kaynakta "wait" hemen noktalamayla bitiyorsa ve çeviride "bekliyorum" geçiyorsa "dur" yazılır.
    /// "I'm waiting." gibi gerçek bekleme cümlelerine dokunmaz (kaynakta "wait" + noktalama yok).
    /// </summary>
    public static string FixImperativeWait(string t, string source)
    {
        if (!ImperativeWait().IsMatch(source)) return t;
        return Bekliyorum().Replace(t, m => char.IsUpper(m.Value[0]) ? "Dur" : "dur");
    }

    [GeneratedRegex(@"\bwait\s*[!.,…]", RegexOptions.IgnoreCase)] private static partial Regex ImperativeWait();
    [GeneratedRegex(@"\b[Bb]ekliyorum\b")] private static partial Regex Bekliyorum();

    private static char LastVowel(string s)
    {
        for (var i = s.Length - 1; i >= 0; i--)
            if ("aeıioöuüAEIİOÖUÜ".Contains(s[i])) return s[i];
        return 'e';
    }

    /// <summary>"istersen mi", "yaparsan mı" (geniş zaman + şart -sen/-san + soru eki).</summary>
    [GeneratedRegex(@"\b(\p{L}+[aeıioöuü]r)(sen|san)(?:\s+m[iıuü])?(\?)")] private static partial Regex ConditionalQuestion();
    [GeneratedRegex(@"\bif\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex SourceIf();
    [GeneratedRegex(@"\b(değil|var|yok|tamam|olur)(mı|mi|mu|mü)\b", RegexOptions.IgnoreCase)] private static partial Regex JoinedParticle();

    private static string CapitalizeFirst(string t)
    {
        for (var i = 0; i < t.Length; i++)
        {
            var c = t[i];
            if (char.IsLetter(c))
            {
                if (!char.IsLower(c)) return t;
                return string.Concat(t.AsSpan(0, i), char.ToUpper(c, Tr).ToString(), t.AsSpan(i + 1));
            }
            if (char.IsDigit(c)) return t;
        }
        return t;
    }

    private static string MatchEnding(string t, string source)
    {
        var src = source.TrimEnd('"', '\'', '”', '’', ')', ' ');
        if (src.Length == 0 || t.Length == 0) return t;
        var want = src[^1];
        if (want is not ('?' or '!')) return t;
        if (t.EndsWith("...", StringComparison.Ordinal) || t.EndsWith('…')) return t;
        if (t[^1] == '.') return t[..^1] + want;
        return t;
    }

    private static string BalanceQuotes(string t)
    {
        if (t.Count(c => c == '"') % 2 == 0) return t;
        if (t.StartsWith('"')) return t[1..].TrimStart();
        if (t.EndsWith('"')) return t[..^1].TrimEnd();
        return t;
    }

    /// <summary>Modelin sözcük sonunda ünlü çiftlemesi: "yolundaa", "Arabaa" → "yolunda", "Araba" (Türkçede sözcük sonu çift ünlü yok denecek kadar az).</summary>
    [GeneratedRegex(@"(\p{L}{2,}([aeıioöuü]))\2\b")] private static partial Regex DoubledEnding();
    [GeneratedRegex(@"[ \t]{2,}")] private static partial Regex MultiSpace();
    [GeneratedRegex(@"\s+([,.;:!?…])")] private static partial Regex SpaceBeforePunct();
    /// <summary>"Dur,bekle" → "Dur, bekle". Sayılardaki 3,5 / 10.30 bozulmaz (iki yanı rakamsa dokunulmaz).</summary>
    [GeneratedRegex(@"(?<!\d)([,;!?])(\p{L})")] private static partial Regex MissingSpaceAfterPunct();
}

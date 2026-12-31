using System.Text;
using System.Text.RegularExpressions;

namespace Alachemin.Core.Dubbing;

/// <summary>
/// Metindeki rakamları Türkçe okunuşa çevirir (spec §10 "metin hazırlığı"): "25" → "yirmi beş",
/// "%50" → "yüzde elli", "3,5" → "üç virgül beş". 999 999'a kadar sayı olarak, daha uzun ya da 0'la başlayan
/// rakam dizileri (telefon, kod) tek tek okunur. Harfe bitişik rakamlar ("M16") olduğu gibi bırakılır.
/// </summary>
public static partial class TurkishNumbers
{
    private static readonly string[] Ones = ["", "bir", "iki", "üç", "dört", "beş", "altı", "yedi", "sekiz", "dokuz"];
    private static readonly string[] Tens = ["", "on", "yirmi", "otuz", "kırk", "elli", "altmış", "yetmiş", "seksen", "doksan"];

    /// <summary>0–999 999 arası sayının yazıyla okunuşu.</summary>
    public static string ToWords(int n)
    {
        if (n < 0 || n > 999_999) throw new ArgumentOutOfRangeException(nameof(n));
        if (n == 0) return "sıfır";
        var sb = new StringBuilder();
        var thousands = n / 1000;
        if (thousands > 0)
        {
            if (thousands != 1) sb.Append(Below1000(thousands)).Append(' '); // "bin"; "bir bin" denmez
            sb.Append("bin");
        }
        var rest = n % 1000;
        if (rest > 0)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(Below1000(rest));
        }
        return sb.ToString();
    }

    private static string Below1000(int n)
    {
        var parts = new List<string>(3);
        var h = n / 100;
        if (h > 0) parts.Add(h == 1 ? "yüz" : Ones[h] + " yüz");
        if (n % 100 / 10 > 0) parts.Add(Tens[n % 100 / 10]);
        if (n % 10 > 0) parts.Add(Ones[n % 10]);
        return string.Join(' ', parts);
    }

    private static string DigitByDigit(string digits) =>
        string.Join(' ', digits.Select(c => c == '0' ? "sıfır" : Ones[c - '0']));

    /// <summary>Uzun ya da 0'la başlayan (telefon, kod) diziler rakam rakam, diğerleri sayı olarak okunur.</summary>
    private static string DigitsToWords(string digits) =>
        digits.Length > 6 || (digits.Length > 1 && digits[0] == '0') ? DigitByDigit(digits) : ToWords(int.Parse(digits));

    // Önünde harf/rakam yoksa: [%]sayı[,kesir][%]. Binlik: 1.000 ya da 12.345.678 (nokta + tam 3 rakam).
    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?<pre>%)?(?<int>\d{1,3}(?:\.\d{3})+|\d+)(?:,(?<frac>\d+))?(?<post>%)?", RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    // "3.5" gibi noktalı ondalık (binlik gruplama olmayan): nokta + 1-2 ya da 4+ rakam.
    [GeneratedRegex(@"(?<![\p{L}\p{N}.])(?<pre>%)?(?<int>\d+)\.(?<frac>\d{1,2}|\d{4,})(?![\d.])(?<post>%)?", RegexOptions.CultureInvariant)]
    private static partial Regex DotDecimal();

    /// <summary>Metindeki bütün sayıları yazıyla değiştirir.</summary>
    public static string Convert(string text)
    {
        if (string.IsNullOrEmpty(text) || !text.Any(char.IsDigit)) return text;
        var s = DotDecimal().Replace(text, m => Render(m, text, m.Groups["int"].Value, m.Groups["frac"].Value));
        return Number().Replace(s, m => Render(m, s, m.Groups["int"].Value.Replace(".", ""),
            m.Groups["frac"].Success ? m.Groups["frac"].Value : ""));
    }

    private static string Render(Match m, string input, string integer, string fraction)
    {
        var words = DigitsToWords(integer);
        if (fraction.Length > 0)
        {
            var frac = fraction.Length <= 3 && fraction[0] != '0' ? ToWords(int.Parse(fraction)) : DigitByDigit(fraction);
            words += " virgül " + frac;
        }
        if (m.Groups["pre"].Success || m.Groups["post"].Success) words = "yüzde " + words;
        // Sayıya harf yapışıksa ("3D") okunuş ayrı sözcük olsun.
        var end = m.Index + m.Length;
        return end < input.Length && char.IsLetter(input[end]) ? words + " " : words;
    }
}

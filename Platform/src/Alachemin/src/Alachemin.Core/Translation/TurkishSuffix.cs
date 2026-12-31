using System.Globalization;
using System.Text.RegularExpressions;

namespace Alachemin.Core.Translation;

/// <summary>Kesmeyle ayrılmış hâl ekini yeni sözcüğe uydurur: Vault'a → Kasa'ya, Lotus'u → Nilüfer'i. Tanınmayan ek aynen kalır.</summary>
public static partial class TurkishSuffix
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");
    private const string Vowels = "aeıioöuü";

    public static string Fit(string suffix, string word)
    {
        var w = word.ToLower(Tr);
        var i = w.LastIndexOfAny(Vowels.ToCharArray());
        if (i < 0 || !char.IsLetter(w[^1])) return suffix;
        var a = "aıou".Contains(w[i]) ? "a" : "e";
        var ı = w[i] switch { 'a' or 'ı' => "ı", 'e' or 'i' => "i", 'o' or 'u' => "u", _ => "ü" };
        var open = i == w.Length - 1;
        var last = w[(w.LastIndexOf(' ') + 1)..];
        // Ad tamlaması ("Muhafız Kulesi") hâl ekini "n" ile alır: Kulesi'ne, Kulesi'nde.
        var compound = open && last.Length is >= 5 && last.Length < w.Length && last[^2] == 's' && "ıiuü".Contains(last[^1]);
        var n = compound ? "n" : "";
        var buffer = compound ? "n" : open ? "y" : "";

        var s = suffix.ToLower(Tr);
        string fitted;
        if (Plural().Match(s) is { Success: true } p)
            fitted = "l" + a + "r" + (p.Groups[1].Length > 0 ? Fit(p.Groups[1].Value, "l" + a + "r") : "");
        else if (Dative().IsMatch(s)) fitted = buffer + a;
        else if (Accusative().IsMatch(s)) fitted = buffer + ı;
        else if (Genitive().IsMatch(s)) fitted = (open ? "n" : "") + ı + "n";
        else if (Locative().Match(s) is { Success: true } l) fitted = n + ("fstkçşhp".Contains(w[^1]) ? "t" : "d") + a + l.Groups[1].Value;
        else if (With().IsMatch(s)) fitted = (open ? "y" : "") + "l" + a;
        else return suffix;
        return suffix.All(char.IsUpper) ? fitted.ToUpper(Tr) : fitted;
    }

    [GeneratedRegex("^l[ae]r(.*)$")] private static partial Regex Plural();
    [GeneratedRegex("^[yn]?[ae]$")] private static partial Regex Dative();
    [GeneratedRegex("^[yn]?[ıiuü]$")] private static partial Regex Accusative();
    [GeneratedRegex("^n?[ıiuü]n$")] private static partial Regex Genitive();
    [GeneratedRegex("^n?[dt][ae](n|ki)?$")] private static partial Regex Locative();
    [GeneratedRegex("^y?l[ae]$")] private static partial Regex With();
}

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Alachemin.Core.Pipeline;

/// <summary>Altyazı metni için küçük yardımcılar: karşılaştırma, konuşmacı ayırma, bozuk okuma tespiti.</summary>
public static partial class TextTools
{
    /// <summary>Karşılaştırma anahtarı: küçük harf, aksansız, yalnız harf/rakam, tek boşluk.</summary>
    public static string Fold(string text)
    {
        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        var space = false;
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) { sb.Append(ch); space = false; }
            else if (!space && sb.Length > 0) { sb.Append(' '); space = true; }
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>0..1 benzerlik (1 = aynı). Katlanmış metinler üzerinde Levenshtein.</summary>
    public static double Similarity(string a, string b)
    {
        var x = Fold(a);
        var y = Fold(b);
        if (x.Length == 0 && y.Length == 0) return 1;
        if (x.Length == 0 || y.Length == 0) return 0;
        var max = Math.Max(x.Length, y.Length);
        return 1.0 - (double)Distance(x, y) / max;
    }

    private static int Distance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    /// <summary>OCR satırlarını tek altyazı metnine birleştirir (satır sonları boşluk olur, fazla boşluk atılır).</summary>
    public static string JoinLines(IEnumerable<string> lines) =>
        Spaces().Replace(string.Join(' ', lines.Select(l => l.Trim()).Where(l => l.Length > 0)), " ").Trim();

    /// <summary>Oyun ipucu etiketleri ("Note:", "Objective:") konuşmacı değildir.</summary>
    private static readonly HashSet<string> NotSpeakers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Note", "Tip", "Hint", "Warning", "Objective", "Mission", "Goal", "Reward", "Location", "Time", "Hold", "Press", "Status", "New", "Bonus",
    };

    /// <summary>Görev ipuçlarının başındaki emir fiilleri; bunlarla başlayan "Ad:" etiketi konuşmacı sayılmaz.</summary>
    private static readonly HashSet<string> ObjectiveVerbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "Follow", "Go", "Get", "Find", "Reach", "Escape", "Lose", "Kill", "Take", "Enter", "Return", "Drive", "Meet",
        "Talk", "Head", "Use", "Pick", "Defend", "Protect", "Collect", "Steal", "Search", "Investigate", "Leave", "Hide",
        "Chase", "Destroy", "Eliminate", "Climb", "Open", "Board", "Park", "Deliver", "Evade", "Wait", "Grab", "Locate",
        "Exit", "Break", "Bring", "Catch", "Check", "Clear", "Defeat", "Help", "Survive", "Stop", "Speak", "Ride",
    };

    /// <summary>
    /// Altyazı olamayacak yazı: performans/istatistik paneli (NVIDIA, FPS sayacı), ayar menüsü, uzun teknik döküm.
    /// Kurallar: 2+ madde imi (•), 3+ birimli sayı (16.7 ms, 60 Hz, 1920x1080, %99), rakam oranı yüksek, ya da
    /// altyazı için fazla uzun (bir altyazı kartı nadiren 260 karakteri geçer).
    /// </summary>
    public static bool IsJunk(string text)
    {
        var t = text.Trim();
        if (t.Length > 260) return true;
        if (t.Count(c => c == '•') >= 2) return true;
        if (UnitNumber().Matches(t).Count >= 3) return true;
        var digits = t.Count(char.IsDigit);
        var letters = t.Count(char.IsLetter);
        return t.Length > 15 && digits > 0.3 * (digits + letters);
    }

    [GeneratedRegex(@"\d+(?:[.,]\d+)?\s?(?:ms|hz|fps|gb|mb|kb|%)(?![\p{L}])|\d{3,4}\s?[x×]\s?\d{3,4}|%\s?\d+", RegexOptions.IgnoreCase)]
    private static partial Regex UnitNumber();

    /// <summary>Görev ipucu: emir fiiliyle başlayan kısa satır ("Follow the Mutandis agent", "Go to the marker").</summary>
    public static bool IsObjective(string text)
    {
        var words = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length is > 0 and <= 10 && ObjectiveVerbs.Contains(words[0].Trim('.', ',', '!', ':'));
    }

    /// <summary>"KRATOS: Boy, listen." / "Andy: Bye." → (ad, metin). Etiket yoksa konuşmacı null.</summary>
    public static (string? Speaker, string Text) SplitSpeaker(string text)
    {
        var m = SpeakerLabel().Match(text);
        if (!m.Success) return (null, text);
        var name = m.Groups["name"].Value.Trim();
        if (NotSpeakers.Contains(name)) return (null, text);
        // Görev ipucu ("Follow the Mutandis agent", "Go to the marker"): emir kipiyle başlayan "ad" konuşmacı değildir.
        if (ObjectiveVerbs.Contains(name.Split(' ')[0])) return (null, text);
        // Sık görülen yanlış pozitif: "NOTE:", "TIP:" gibi oyun ipuçları yine konuşmacı sayılır; sorun değil,
        // ama saat/oran gibi rakamla başlayanlar etiket değildir (regex zaten harfle başlamayı şart koşar).
        return (name, m.Groups["rest"].Value.Trim());
    }

    /// <summary>
    /// OCR'ın sık yaptığı, anlamı bozan küçük okuma hataları: satır/cümle sonunda "!" yerine "l"
    /// ("bro l" → "bro!"; "brol." "manl"). Yalnız bilinen hitap sözcüklerinde uygulanır, başka sözcüğe dokunmaz.
    /// </summary>
    public static string RepairOcr(string text) => ExclamationAsL().Replace(text, "$1!");

    [GeneratedRegex(@"\b(bro|man|dude|guys|girl|now|go|run|hey|yo|shit|it|yeah|out)l(?=[.\s]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex ExclamationAsL();

    /// <summary>
    /// Ekranda iki kişinin repliği birden ("…with you? Lucia: Damn girl…"): çeviride ikinci adın önüne satır
    /// başı koyar, iki replik ayrı satırda görünür. Ad kaynakta cümle sonundan sonra "Ad:" olarak geçmelidir.
    /// </summary>
    /// <summary>
    /// Ekranda iki kişinin repliği birden ("Hey. Jason: What?"): metni konuşmacıya göre parçalar. İlk parçanın adı null
    /// (satırın kendi konuşmacısı), sonrakiler "Ad:" etiketinden. Her parça ayrı çevrilir; çeviri motoru etiketi
    /// düşürse de ikinci konuşmacı kaybolmaz. İpucu etiketleri ve görev fiilleri konuşmacı sayılmaz.
    /// </summary>
    public static IReadOnlyList<(string? Speaker, string Text)> SplitSpeakers(string text)
    {
        var parts = new List<(string? Speaker, string Text)>();
        string? speaker = null;
        var start = 0;
        foreach (Match m in InnerSpeaker().Matches(text))
        {
            var name = m.Groups["name"].Value;
            if (NotSpeakers.Contains(name) || ObjectiveVerbs.Contains(name.Split(' ')[0])) continue;
            var piece = text[start..m.Index].Trim();
            if (piece.Length > 0) parts.Add((speaker, piece));
            speaker = name;
            start = m.Index + m.Length;
        }
        var rest = text[start..].Trim();
        if (rest.Length > 0) parts.Add((speaker, rest));
        return parts.Count == 0 ? [(null, text)] : parts;
    }

    public static string BreakInnerSpeakers(string translated, string source)
    {
        foreach (Match m in InnerSpeaker().Matches(source))
        {
            var name = m.Groups["name"].Value;
            if (NotSpeakers.Contains(name)) continue;
            var i = translated.IndexOf(" " + name + ":", StringComparison.Ordinal);
            if (i > 0) translated = translated[..i] + "\n" + translated[(i + 1)..];
        }
        return translated;
    }

    [GeneratedRegex(@"(?<=[.!?…]\s+)(?<name>\p{Lu}[\p{L}'\-]{1,15}(?: \p{Lu}[\p{L}'\-]{1,15})?):\s")]
    private static partial Regex InnerSpeaker();

    /// <summary>
    /// Altyazı olamayacak okuma (HUD, menü düğmesi, telefon simgesi): çevrilmez, ekranı temizler.
    /// - 4'ten az harf ("00", "oo", "Va"),
    /// - tek sözcük ve cümle işareti yok ("Contacts", "PHOT(", "WhatUp )"); "Run!" gibi ünlemler kalır,
    /// - kısa satırda iki ya da daha çok tek harfli kırıntı: kumanda tuşu ipucu ("O call O Open WhatUp").
    /// </summary>
    public static bool IsNoise(string text)
    {
        var t = text.Trim();
        if (IsJunk(t)) return true;
        var letterCount = t.Count(char.IsLetter);
        if (letterCount < 3 || (letterCount < 4 && !t.Contains('!') && !t.Contains('?'))) return true;
        var words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim('.', ',', '!', '?', '"', '\'', ':', ';', '(', ')', '…', '-', '•'))
            .Where(w => w.Any(char.IsLetter))
            .ToList();
        if (words.Count <= 1 && !t.Contains('!') && !t.Contains('?') && !t.EndsWith('.')) return true;
        // Kısa, tamamı büyük harf, noktalamasız: HUD/menü etiketi ("HAND MODS", "TERADA TIRES").
        if (words.Count <= 3 && t.Any(char.IsLetter) && !t.Any(char.IsLower) && t.IndexOfAny(['.', '!', '?', ',']) < 0) return true;
        var glyphs = words.Count(w => w.Length == 1 && w is not ("I" or "a" or "A"));
        return glyphs >= 2 && words.Count <= 7;
    }

    /// <summary>Cümle sonu noktalamasıyla bitiyor mu (altyazı tamamlanmış görünüyor mu)?</summary>
    public static bool EndsLikeSentence(string text)
    {
        var t = text.TrimEnd('"', '\'', '”', '’', ')', ' ');
        return t.Length > 0 && ".!?…".Contains(t[^1]);
    }

    /// <summary>
    /// Okuma bozuk görünüyor mu? (OCR'ın yarı görünür ya da hareketli yazıdan ürettiği çöp.)
    /// Ölçütler: harf oranı düşük, sesli harfsiz uzun sözcük, sözcük içinde rakam-harf karışımı.
    /// </summary>
    public static bool LooksGarbled(string text)
    {
        var chars = text.Where(c => !char.IsWhiteSpace(c)).ToArray();
        if (chars.Length < 4) return false;
        var letters = chars.Count(char.IsLetter);
        if (letters < chars.Length * 0.6) return true;

        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var bad = 0;
        foreach (var raw in words)
        {
            var w = raw.Trim('.', ',', '!', '?', '"', '\'', ':', ';', '(', ')', '…', '-');
            if (w.Length == 0) continue;
            var hasDigit = w.Any(char.IsDigit);
            var hasLetter = w.Any(char.IsLetter);
            if (hasDigit && hasLetter && !OrdinalOrUnit().IsMatch(w)) bad++;
            else if (w.Length >= 5 && hasLetter && !w.Any(c => "aeiouyAEIOUY".Contains(c))) bad++;
        }
        return words.Length >= 2 ? bad * 3 >= words.Length : bad > 0;
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    /// <summary>
    /// "KRATOS: …", "Andy: …", "Old Man: …", "Andrés: …". Ad 1–3 sözcük, her biri büyük harfle başlar.
    /// Başta OCR'ın konuşma işaretinden ürettiği kırıntı ("oo", "II", "•") atlanır.
    /// </summary>
    [GeneratedRegex(@"^(?:[^\p{L}\s]{1,3}\s*|(?:oo|o|II|ll|Il|lI)\s+|\d{1,4}\s+\p{Ll}{0,4}\s*)?(?<name>\p{Lu}[\p{L}0-9.'\-]{0,15}(?: \p{Lu}[\p{L}0-9.'\-]{0,15}){0,2})\s*:\s*(?<rest>\S.*)$")]
    private static partial Regex SpeakerLabel();

    /// <summary>1st, 2nd, 10m, 5km, 100HP, PS5, R2 gibi meşru rakam-harf karışımları.</summary>
    [GeneratedRegex(@"^(\d+(st|nd|rd|th|m|km|kg|hp|s|x|k|%)|[A-Z]{1,3}\d{1,2})$", RegexOptions.IgnoreCase)]
    private static partial Regex OrdinalOrUnit();
}

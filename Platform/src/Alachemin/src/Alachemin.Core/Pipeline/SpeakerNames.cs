namespace Alachemin.Core.Pipeline;

/// <summary>
/// Oturumda görülen konuşmacı adları. OCR adı bozduğunda ("Wcia", "VLucia", "Staff Memper") en yakın bilinen
/// ada oturtur; böylece ekranda yanlış ad çıkmaz ve konuşmacı taşıma/cümle birleştirme aynı kişiyi tanır.
/// Bir ad, iki kez görülünce "bilinen" olur (tek seferlik bozuk okuma sözlüğe girmesin).
/// </summary>
public sealed class SpeakerNames
{
    private readonly Dictionary<string, int> _seen = new(StringComparer.OrdinalIgnoreCase);

    public void Reset() => _seen.Clear();

    public IEnumerable<string> Known => _seen.Where(kv => kv.Value >= 2).Select(kv => kv.Key);

    /// <summary>Adı bilinen bir ada oturtur (gerekirse) ve sayar.</summary>
    public string? Snap(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return name;
        name = name.Trim();
        if (!_seen.ContainsKey(name) || _seen[name] < 2)
        {
            var best = Known
                .Select(k => (k, d: Distance(k.ToLowerInvariant(), name.ToLowerInvariant())))
                .Where(x => x.d > 0 && x.d <= MaxEdits(x.k))
                .OrderBy(x => x.d)
                .FirstOrDefault();
            if (best.k is not null) name = best.k;
        }
        _seen[name] = _seen.GetValueOrDefault(name) + 1;
        return name;
    }

    /// <summary>Kısa adda 1, 5+ harfte 2, 10+ harfte 3 harf hatası kabul edilir.</summary>
    private static int MaxEdits(string known) => known.Length >= 10 ? 3 : known.Length >= 5 ? 2 : known.Length >= 4 ? 1 : 0;

    private static int Distance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    /// <summary>
    /// Satır yalnız bir addan mı ibaret ("Jason•.", "Lucia")? Bilinen ad ya da satırın konuşmacısıyla aynıysa
    /// altyazı değildir (OCR, ad etiketini ayrı okumuş).
    /// </summary>
    public bool IsNameOnly(string text, string? speaker)
    {
        var w = new string(text.Where(c => char.IsLetter(c) || c == ' ').ToArray()).Trim();
        if (w.Length == 0) return false;
        return (speaker is not null && w.Equals(speaker, StringComparison.OrdinalIgnoreCase))
               || Known.Any(k => k.Equals(w, StringComparison.OrdinalIgnoreCase));
    }
}

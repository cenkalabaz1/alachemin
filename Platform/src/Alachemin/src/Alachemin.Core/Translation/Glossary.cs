using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Alachemin.Core.Settings;

namespace Alachemin.Core.Translation;

/// <summary>
/// Oyun başına terim listesi. Hedef boşsa terim çevrilmeden aynen korunur (karakter, yer, yetenek adları).
/// Eşleşme kelime sınırlı ve büyük/küçük harf duyarsızdır; uzun terim önce denenir ("Black Lotus" "Lotus"tan önce).
/// </summary>
public sealed class Glossary
{
    public const int MaxTerms = 500;
    public const int MaxTermLength = 80;

    private readonly List<GlossaryTerm> _terms;
    private readonly Regex? _matcher;

    public Glossary(IEnumerable<GlossaryTerm> terms)
    {
        _terms = terms
            .Select(t => new GlossaryTerm(Clip(t.Source), Clip(t.Target)))
            .Where(t => t.Source.Length > 0)
            .GroupBy(t => t.Source, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Last())
            .Take(MaxTerms)
            .ToList();
        if (_terms.Count == 0) return;
        var alternatives = _terms.Select(t => t.Source).OrderByDescending(s => s.Length).Select(Regex.Escape);
        _matcher = new Regex($@"(?<![\p{{L}}\p{{N}}])(?:{string.Join('|', alternatives)})(?![\p{{L}}\p{{N}}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
    }

    public static Glossary Empty { get; } = new([]);

    public IReadOnlyList<GlossaryTerm> Terms => _terms;

    private static string Clip(string s)
    {
        s = (s ?? "").Trim();
        return s.Length > MaxTermLength ? s[..MaxTermLength] : s;
    }

    private GlossaryTerm Lookup(string matched) =>
        _terms.First(t => string.Equals(t.Source, matched, StringComparison.OrdinalIgnoreCase));

    /// <summary>Metinde geçen terimler (istemde yalnız bunlar gönderilir).</summary>
    public IReadOnlyList<GlossaryTerm> Find(string text)
    {
        if (_matcher is null) return [];
        try
        {
            return _matcher.Matches(text).Select(m => Lookup(m.Value)).Distinct().ToList();
        }
        catch (RegexMatchTimeoutException) { return []; }
    }

    /// <summary>
    /// Terimleri <c>&lt;x id="n"&gt;…&lt;/x&gt;</c> ile sarar (DeepL'de <c>tag_handling=xml</c>, <c>ignore_tags=x</c>).
    /// Diğer &lt; &gt; &amp; karakterleri kaçışlanır.
    /// </summary>
    public (string Text, IReadOnlyList<GlossaryTerm> Slots) Protect(string text)
    {
        var slots = new List<GlossaryTerm>();
        var sb = new StringBuilder();
        var last = 0;
        if (_matcher is not null)
        {
            foreach (Match m in _matcher.Matches(text))
            {
                sb.Append(Escape(text[last..m.Index]));
                slots.Add(Lookup(m.Value));
                var keep = string.IsNullOrEmpty(slots[^1].Target) ? m.Value : slots[^1].Target;
                sb.Append("<x id=\"").Append(slots.Count - 1).Append("\">").Append(Escape(keep)).Append("</x>");
                last = m.Index + m.Length;
            }
        }
        sb.Append(Escape(text[last..]));
        return (sb.ToString(), slots);
    }

    /// <summary><see cref="Protect"/> ile sarılmış çeviriyi düz metne döndürür; yer tutucular hedef terimle değişir.</summary>
    public static string Restore(string translated, IReadOnlyList<GlossaryTerm> slots)
    {
        var text = PlaceholderTag().Replace(translated, m =>
        {
            var id = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            if (id < 0 || id >= slots.Count) return m.Groups[2].Value;
            var t = slots[id];
            return string.IsNullOrEmpty(t.Target) ? m.Groups[2].Value : t.Target;
        });
        return System.Net.WebUtility.HtmlDecode(text);
    }

    /// <summary>
    /// Dil modeli sözlüğe uymadıysa düzeltir: hedef terim çıktıda yok ama kaynak terim aynen geçiyorsa değiştirir.
    /// </summary>
    public static string Enforce(string translated, IReadOnlyList<GlossaryTerm> used)
    {
        foreach (var t in used)
        {
            if (string.IsNullOrEmpty(t.Target)) continue;
            if (translated.Contains(t.Target, StringComparison.OrdinalIgnoreCase)) continue;
            // Kesmeyle gelen ek yeni terime uydurulur (Vault'a → Kasa'ya).
            var pattern = $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(t.Source)}(?![\p{{L}}\p{{N}}])(?:(['’])(\p{{L}}+))?";
            try
            {
                translated = Regex.Replace(translated, pattern,
                    m => m.Groups[1].Success ? t.Target + m.Groups[1].Value + TurkishSuffix.Fit(m.Groups[2].Value, t.Target) : t.Target,
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50)); // Türkçe Windows'ta I/i eşleşsin
            }
            catch (RegexMatchTimeoutException) { /* işlemci oyunla doluyken çeviri terim yüzünden düşmesin */ }
        }
        return translated;
    }

    private static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static readonly Regex PlaceholderTagRegex = new(@"<x id=""(\d+)"">(.*?)</x>", RegexOptions.Singleline);
    private static Regex PlaceholderTag() => PlaceholderTagRegex;

    // --- Dosya ---

    private sealed record FileModel(int Version, string Game, List<GlossaryTerm> Terms);

    /// <summary>Oyun adından dosya adı: küçük harf, aksansız, yalnız a-z0-9 ve tire.</summary>
    public static string SlugOf(string game)
    {
        var folded = Pipeline.TextTools.Fold(game).Replace('ı', 'i');
        var slug = Regex.Replace(folded, "[^a-z0-9]+", "-").Trim('-');
        return slug.Length == 0 ? "genel" : slug.Length > 60 ? slug[..60] : slug;
    }

    public static Glossary Load(string path)
    {
        if (!File.Exists(path)) return Empty;
        try
        {
            var model = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(path), AppSettings.JsonOptions);
            return new Glossary(model?.Terms ?? []);
        }
        catch (JsonException)
        {
            File.Copy(path, path + ".bad", overwrite: true);
            return Empty;
        }
    }

    /// <summary>Sözlük dosyasını oyun adıyla birlikte okur (Ayarlar → Sözlükler toplu görünümü). Okunamazsa null.</summary>
    public static (string Game, Glossary Glossary)? LoadWithGame(string path)
    {
        try
        {
            var model = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(path), AppSettings.JsonOptions);
            return model is null ? null : (model.Game ?? "", new Glossary(model.Terms ?? []));
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public void Save(string path, string game)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFile.Write(path, JsonSerializer.Serialize(new FileModel(1, game, _terms), AppSettings.JsonOptions));
    }
}

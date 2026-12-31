using System.Text.RegularExpressions;
using Alachemin.Core.Pipeline;

namespace Alachemin.Core.Packs;

/// <summary>
/// Oynanan oyunu kendiliğinden tanır (Kütüphane "otomatik tanı"). İki yol:
/// 1) Pencere başlığı / süreç adı hazır sözlüğün oyununa ya da takma adına denk gelir ("GTA6.exe", "Grand Theft Auto VI").
/// 2) Yayın penceresinden (Veyra, Remote Play) gelen oyunda başlık bilgi vermez: okunan altyazılarda o oyunun özel adları
///    (sözlükte çevrilmeden kalan terimler: karakter/yer adları) geçer. Son <see cref="Window"/> satırda en az
///    <see cref="DistinctNeeded"/> farklı ad görülünce oyun tanınır. Tek bir yaygın ad ("Jason") yetmez.
/// </summary>
public sealed class GameDetector
{
    public const int Window = 60;
    public const int DistinctNeeded = 3;
    private const int MinNameLength = 4;

    private readonly IReadOnlyList<(BuiltInGlossary Pack, Regex Names)> _packs;
    private readonly Queue<(BuiltInGlossary? Pack, string[] Hits)> _recent = new();

    public GameDetector(IReadOnlyList<BuiltInGlossary> packs)
    {
        _packs = packs
            .Select(p => (p, Names: p.Terms.Where(t => t.Target.Length == 0 && t.Source.Length >= MinNameLength).Select(t => t.Source).ToList()))
            .Where(x => x.Names.Count >= DistinctNeeded)
            .Select(x => (x.p, new Regex(@"(?<![\p{L}\p{N}])(?:" + string.Join('|', x.Names.OrderByDescending(n => n.Length).Select(Regex.Escape)) + @")(?![\p{L}\p{N}])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50))))
            .ToList();
    }

    /// <summary>Pencere başlığından / süreç adından hazır sözlüğü olan oyun; yoksa null.</summary>
    public BuiltInGlossary? FromWindow(string? title, string? process)
    {
        foreach (var candidate in new[] { GameGuess.Suggest(title, process), title, StripExe(process) })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            var hit = _packs.Select(p => p.Pack).FirstOrDefault(p => p.Matches(candidate));
            if (hit is not null) return hit;
        }
        return null;
    }

    /// <summary>Okunan bir altyazı satırını işler; oyun bu satırla tanındıysa o sözlük döner (sonra sayaç sıfırlanır).</summary>
    public BuiltInGlossary? Observe(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var any = false;
        foreach (var (pack, names) in _packs)
        {
            string[] hits;
            try { hits = names.Matches(text).Select(m => m.Value.ToLowerInvariant()).Distinct().ToArray(); }
            catch (RegexMatchTimeoutException) { continue; }
            if (hits.Length == 0) continue;
            _recent.Enqueue((pack, hits));
            any = true;
        }
        // Adsız satır da pencereyi doldurur: birbirinden çok uzak geçen adlar birleşmez.
        if (!any) _recent.Enqueue((null, []));
        while (_recent.Count > Window) _recent.Dequeue();

        foreach (var group in _recent.Where(r => r.Pack is not null).GroupBy(r => r.Pack!.Id))
        {
            if (group.SelectMany(g => g.Hits).Distinct().Count() < DistinctNeeded) continue;
            var pack = group.First().Pack!;
            Reset();
            return pack;
        }
        return null;
    }

    public void Reset() => _recent.Clear();

    private static string? StripExe(string? process) =>
        process is null ? null : process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? process[..^4] : process;
}

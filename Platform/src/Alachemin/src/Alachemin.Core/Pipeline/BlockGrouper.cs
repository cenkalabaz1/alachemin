using Alachemin.Core.Geometry;
using Alachemin.Core.Reading;

namespace Alachemin.Core.Pipeline;

/// <summary>Birbirine yakın OCR satırlarından oluşan metin bloğu. Kutu, görüntüye oranlıdır (0..1).</summary>
public sealed record ScreenBlock(string Text, NormRect Box, double LineHeight);

/// <summary>
/// Tam ekran çevirisi için OCR satırlarını bloklara toplar (spec §5 ScreenTranslation). Kural: iki satır aynı blokta olur
/// eğer (1) birbirine dikey olarak yakınsa (boşluk ≤ <see cref="GapFactor"/> × küçük satır yüksekliği), yatayda üst üste
/// biniyorsa ve yazı boyları benzerse (≤ <see cref="SizeRatio"/> kat), ya da (2) aynı satırdaysa ve yatay boşluk bir
/// satır yüksekliğinden küçükse. Bağlantı zincirleme sayılır (A–B, B–C ise A, B, C tek blok).
/// </summary>
public static class BlockGrouper
{
    public const double GapFactor = 0.8;
    public const double SizeRatio = 1.6;
    public const double RowGapFactor = 1.0;

    /// <param name="lines">Satır kutuları görüntüye oranlıdır.</param>
    /// <param name="aspect">Görüntünün genişlik/yükseklik oranı (oranlı yatay boşluğu satır yüksekliği birimine çevirmek için).</param>
    public static List<ScreenBlock> Group(IReadOnlyList<OcrLine> lines, double aspect = 16.0 / 9)
    {
        var real = lines.Where(l => l.Width > 0 && l.Height > 0 && l.Text.Trim().Length > 0).ToList();
        var parent = Enumerable.Range(0, real.Count).ToArray();
        int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }

        for (var i = 0; i < real.Count; i++)
            for (var j = i + 1; j < real.Count; j++)
                if (Linked(real[i], real[j], aspect)) parent[Find(i)] = Find(j);

        var blocks = new List<ScreenBlock>();
        foreach (var group in Enumerable.Range(0, real.Count).GroupBy(Find))
        {
            var members = group.Select(i => real[i]).ToList();
            var left = members.Min(l => l.X);
            var top = members.Min(l => l.Y);
            var right = members.Max(l => l.X + l.Width);
            var bottom = members.Max(l => l.Y + l.Height);
            var heights = members.Select(l => l.Height).Order().ToArray();
            blocks.Add(new ScreenBlock(TextTools.JoinLines(InReadingOrder(members)), new NormRect(left, top, right, bottom), heights[heights.Length / 2]));
        }
        return blocks.OrderBy(b => b.Box.Top).ThenBy(b => b.Box.Left).ToList();
    }

    private static bool Linked(OcrLine a, OcrLine b, double aspect)
    {
        var minH = Math.Min(a.Height, b.Height);
        var ratio = Math.Max(a.Height, b.Height) / minH;
        if (ratio > SizeRatio) return false;
        var vGap = Math.Max(b.Y - (a.Y + a.Height), a.Y - (b.Y + b.Height)); // eksi = dikey örtüşme
        var xOverlap = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
        if (vGap < -minH * 0.5)
        {
            // Aynı satırda yan yana: yatay boşluk küçükse tek blok.
            var hGap = -xOverlap * aspect / minH;
            return hGap <= RowGapFactor;
        }
        return vGap <= minH * GapFactor && xOverlap > 0;
    }

    /// <summary>
    /// Satırlar üstten alta; aynı sıradakiler soldan sağa. Renkli vurgulu sözcükler ("Follow the [Mutandis agent]")
    /// OCR'dan ayrı kutu olarak ve çoğu zaman önce gelir; dikey ortaları yakın kutular aynı sıra sayılır.
    /// </summary>
    public static IEnumerable<string> InReadingOrder(IReadOnlyList<OcrLine> members)
    {
        var rows = new List<List<OcrLine>>();
        foreach (var l in members.Where(l => l.Height > 0).OrderBy(l => l.Y + l.Height / 2))
        {
            var row = rows.LastOrDefault();
            var c = l.Y + l.Height / 2;
            var rc = row?.Average(r => r.Y + r.Height / 2) ?? 0;
            if (row is not null && Math.Abs(c - rc) <= Math.Min(l.Height, row.Min(r => r.Height)) * 0.5) row.Add(l);
            else rows.Add([l]);
        }
        // Kutusu ölçülmemiş satırlar (yükseklik 0) geldiği sırayla sona eklenir.
        return rows.SelectMany(r => r.OrderBy(l => l.X)).Concat(members.Where(l => l.Height <= 0)).Select(l => l.Text);
    }
}

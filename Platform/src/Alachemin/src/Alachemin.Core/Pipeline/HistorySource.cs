namespace Alachemin.Core.Pipeline;

/// <summary>
/// Geçmiş satırının kaynağı (süzgeç için): "kalıp" (hazır kalıp tablosu), "önbellek" (süresi 0, motora gidilmedi) ya da
/// çeviriyi yapan motorun adı. Eski kayıtlarda önbellek bayrağı yok; motor adı "kalıp" değilken süre 0 ise önbellek sayılır.
/// </summary>
public static class HistorySource
{
    public const string Idiom = "kalıp";
    public const string Cache = "önbellek";

    public static string Of(HistoryEntry e)
    {
        if (string.Equals(e.Engine, Idiom, StringComparison.OrdinalIgnoreCase)) return Idiom;
        if (e.Milliseconds == 0) return Cache;
        return string.IsNullOrWhiteSpace(e.Engine) ? "bilinmiyor" : e.Engine!;
    }

    /// <summary>Geçmişte bulunan kaynaklar (sıralı, tekrarsız).</summary>
    public static IReadOnlyList<string> Distinct(IEnumerable<HistoryEntry> entries) =>
        entries.Select(Of).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();

    /// <summary>Kaynağa göre süzer; boş/null kaynak = hepsi.</summary>
    public static IEnumerable<HistoryEntry> Filter(IEnumerable<HistoryEntry> entries, string? source) =>
        string.IsNullOrEmpty(source) ? entries : entries.Where(e => string.Equals(Of(e), source, StringComparison.OrdinalIgnoreCase));
}

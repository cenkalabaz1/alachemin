using System.Text.Json.Serialization;
using Alachemin.Core.Geometry;

namespace Alachemin.Core.Pipeline;

/// <summary>Ek alanın okunma biçimi.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ExtraRegionMode>))]
public enum ExtraRegionMode
{
    /// <summary>Ana alan gibi sürekli okunur (daha seyrek); çeviri alanın üstünde küçük kutuda durur.</summary>
    Continuous,
    /// <summary>Yalnız kısayola basılınca bir kez okunur ve çevrilir.</summary>
    Hotkey,
}

/// <summary>Ana altyazı alanının yanında, oyun profiline bağlı adlı okuma alanı ("Görev", "Telefon"…).</summary>
public sealed record ExtraRegion(string Name, NormRect Area, ExtraRegionMode Mode = ExtraRegionMode.Hotkey);

/// <summary>Ek alan listesinin doğrulanması (spec §5, arayüz envanteri §2.6 "ek alanlar").</summary>
public static class ExtraRegions
{
    public const int Max = 3;
    public const int MaxNameLength = 24;

    /// <summary>Alanın varsayılan yeri (kullanıcı hemen önizlemede yeniden çizer): sağ üst köşe.</summary>
    public static NormRect DefaultArea { get; } = new(0.60, 0.05, 0.95, 0.25);

    /// <summary>
    /// Listeyi düzeltir: en çok <see cref="Max"/> alan; boş ad "Ek alan N" olur, ad kırpılır ve tekrarlayan ad
    /// sayıyla ayrılır; alan 0–1 sınırına ve en az boyuta getirilir; bilinmeyen kip "kısayolla" olur.
    /// </summary>
    public static List<ExtraRegion> Sanitize(IEnumerable<ExtraRegion?>? regions)
    {
        var result = new List<ExtraRegion>();
        foreach (var r in regions ?? [])
        {
            if (r is null) continue;
            if (result.Count >= Max) break;
            var name = (r.Name ?? "").Trim();
            if (name.Length > MaxNameLength) name = name[..MaxNameLength].TrimEnd();
            if (name.Length == 0) name = $"Ek alan {result.Count + 1}";
            var unique = name;
            for (var n = 2; result.Any(x => string.Equals(x.Name, unique, StringComparison.OrdinalIgnoreCase)); n++)
            {
                var suffix = " " + n;
                unique = (name.Length + suffix.Length > MaxNameLength ? name[..(MaxNameLength - suffix.Length)] : name) + suffix;
            }
            result.Add(new ExtraRegion(unique, r.Area.Normalized(), Enum.IsDefined(r.Mode) ? r.Mode : ExtraRegionMode.Hotkey));
        }
        return result;
    }

    /// <summary>Yeni alan eklenebilir mi? Türkçe hata ya da null.</summary>
    public static string? CheckAdd(IReadOnlyCollection<ExtraRegion> current) =>
        current.Count >= Max ? $"En çok {Max} ek alan olabilir." : null;
}

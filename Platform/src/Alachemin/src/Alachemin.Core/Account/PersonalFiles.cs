using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Alachemin.Core.Settings;

namespace Alachemin.Core.Account;

/// <summary>
/// Hesaba ayarların yanında giden dosyalar: oyun sözlükleri ve dışarıdan eklenen kütüphaneler ({dosya adı: içerik}).
/// Okunamayan ya da adı kurala uymayan dosya ne gönderilir ne silinir.
/// </summary>
public static partial class PersonalFiles
{
    public const string Glossaries = "glossaries", Libraries = "libraries";
    private const int MaxBytes = 1024 * 1024;

    public static JsonObject Read(string folder)
    {
        var result = new JsonObject();
        if (!Directory.Exists(folder)) return result;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.Ordinal))
        {
            var slug = Path.GetFileNameWithoutExtension(file);
            if (!SafeSlug().IsMatch(slug)) continue;
            try { if (new FileInfo(file).Length <= MaxBytes && JsonNode.Parse(File.ReadAllText(file)) is JsonObject o) result[slug] = o; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return result;
    }

    /// <summary>
    /// Hesaptaki dosyaları klasöre yazar. <paramref name="removeMissing"/>: bilgisayardakiler son eşitlemeden beri değişmedi, hesapta
    /// olmayan başka bilgisayarda silinmiştir, burada da silinir. Değilse buradaki fazla dosya kalır. Hesapta bu bölüm hiç yoksa
    /// (eski sürüm yazmış) klasöre dokunulmaz. Dönüş: klasörde hesapta olmayan dosya kaldı mı.
    /// </summary>
    public static bool Write(string folder, JsonObject? account, bool removeMissing)
    {
        var local = Read(folder);
        if (account is null) return local.Count > 0;
        foreach (var (slug, content) in account)
        {
            if (!SafeSlug().IsMatch(slug) || content is not JsonObject || JsonNode.DeepEquals(content, local[slug])) continue;
            Directory.CreateDirectory(folder);
            AtomicFile.Write(Path.Combine(folder, slug + ".json"), content.ToJsonString(AppSettings.JsonOptions));
        }
        var extra = local.Select(p => p.Key).Where(k => !account.ContainsKey(k)).ToList();
        if (!removeMissing) return extra.Count > 0;
        foreach (var slug in extra) File.Delete(Path.Combine(folder, slug + ".json"));
        return false;
    }

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{0,79}\z")] private static partial Regex SafeSlug();
}

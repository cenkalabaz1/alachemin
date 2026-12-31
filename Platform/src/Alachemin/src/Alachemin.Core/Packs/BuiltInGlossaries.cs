using System.Text.Json;
using System.Text.RegularExpressions;
using Alachemin.Core.Settings;
using Alachemin.Core.Translation;

namespace Alachemin.Core.Packs;

/// <summary>
/// Kütüphanedeki oyun sözlüğü. <paramref name="Origin"/>: "Uygulama" (gömülü), "Dosya" ya da indirildiği adres.
/// Dışarıdan gelen kütüphane yalnız veri taşır (ad + terimler); ayar, anahtar ya da kod asla gelmez.
/// </summary>
public sealed record BuiltInGlossary(string Id, string Name, string Game, IReadOnlyList<string> Aliases, string Version, string Description,
    IReadOnlyList<GlossaryTerm> Terms, string Origin = "Uygulama")
{
    public bool IsUser => Origin != "Uygulama";

    /// <summary>Oyun adı bu sözlüğün oyunu mu? Büyük/küçük harf, boşluk ve noktalama önemsizdir ("gta vi" = "GTA VI").</summary>
    public bool Matches(string? game)
    {
        var slug = Glossary.SlugOf(game ?? "");
        return slug != "genel" && (Glossary.SlugOf(Game) == slug || Aliases.Any(a => Glossary.SlugOf(a) == slug));
    }
}

public sealed class LibraryFormatException(string message) : Exception(message);

/// <summary>
/// Kütüphane: gömülü sözlükler (<c>Packs/BuiltIn/*.json</c>) + kullanıcının dışarıdan eklediği kütüphaneler
/// (<see cref="UserFolder"/>). Aynı kimlikte kullanıcı kütüphanesi gömülü olanın yerine geçer (yeni sürüm).
/// </summary>
public static class BuiltInGlossaries
{
    public const int MaxBytes = 1024 * 1024;
    private static readonly object Gate = new();
    private static IReadOnlyList<BuiltInGlossary>? _embedded;
    private static IReadOnlyList<BuiltInGlossary>? _all;

    /// <summary>Dışarıdan eklenen kütüphanelerin klasörü (uygulama açılışta verir; boşsa yalnız gömülüler).</summary>
    public static string? UserFolder { get; set; }

    public static IReadOnlyList<BuiltInGlossary> All
    {
        get { lock (Gate) return _all ??= LoadAll(); }
    }

    public static BuiltInGlossary? Find(string id) => All.FirstOrDefault(g => g.Id == id);

    public static BuiltInGlossary? ForGame(string? game) => All.FirstOrDefault(g => g.Matches(game));

    /// <summary>Klasör değişti (ekleme/kaldırma): bir sonraki okumada yeniden yüklenir.</summary>
    public static void Refresh() { lock (Gate) _all = null; }

    /// <summary>Hazır sözlüğü kullanıcının sözlüğüne katar: kullanıcının terimi hep kazanır, yalnız eksikler eklenir.</summary>
    public static Glossary Merge(Glossary user, BuiltInGlossary pack)
    {
        var have = new HashSet<string>(user.Terms.Select(t => t.Source), StringComparer.OrdinalIgnoreCase);
        return new Glossary(pack.Terms.Where(t => !have.Contains(t.Source)).Concat(user.Terms));
    }

    public static int InstalledCount(Glossary user, BuiltInGlossary pack)
    {
        var have = new HashSet<string>(user.Terms.Select(t => t.Source), StringComparer.OrdinalIgnoreCase);
        return pack.Terms.Count(t => have.Contains(t.Source));
    }

    private sealed record FileModel(string? Id, string? Name, string? Game, List<string>? Aliases, JsonElement? Version, string? Description, List<GlossaryTerm>? Terms);

    /// <summary>
    /// Dışarıdan gelen kütüphane metnini doğrular. İki biçim kabul edilir: kütüphane biçimi
    /// ({id, name, game, aliases, version, terms}) ve uygulamanın sözlük dışa aktarımı ({version, game, terms}).
    /// </summary>
    public static BuiltInGlossary Parse(string json, string origin)
    {
        if (json.Length > MaxBytes) throw new LibraryFormatException("Kütüphane dosyası çok büyük (en çok 1 MB).");
        FileModel? m;
        try { m = JsonSerializer.Deserialize<FileModel>(json, AppSettings.JsonOptions); }
        catch (JsonException e) { throw new LibraryFormatException("Kütüphane okunamadı: geçerli JSON değil (" + e.Message.Split('.')[0] + ")."); }
        if (m is null) throw new LibraryFormatException("Kütüphane boş.");
        var game = Clean(m.Game, 80);
        if (game.Length == 0) throw new LibraryFormatException("Kütüphanede oyun adı (game) yok.");
        var terms = new Glossary((m.Terms ?? []).Where(t => t is not null)).Terms;
        if (terms.Count == 0) throw new LibraryFormatException("Kütüphanede terim yok.");
        var id = Slug(Clean(m.Id, 60) is { Length: > 0 } i ? i : game);
        return new BuiltInGlossary(id, Clean(m.Name, 80) is { Length: > 0 } n ? n : game + " sözlüğü", game,
            (m.Aliases ?? []).Select(a => Clean(a, 80)).Where(a => a.Length > 0).Take(20).ToList(),
            Clean(m.Version is { } ver ? (ver.ValueKind == JsonValueKind.String ? ver.GetString() : ver.ToString()) : null, 30) is { Length: > 0 } v ? v : "1", Clean(m.Description, 300), terms, origin);
    }

    /// <summary>Kütüphaneyi kullanıcı klasörüne yazar (aynı kimlik varsa üzerine).</summary>
    public static void SaveUser(BuiltInGlossary lib)
    {
        var folder = UserFolder ?? throw new InvalidOperationException("Kütüphane klasörü ayarlanmadı.");
        Directory.CreateDirectory(folder);
        var model = new { Id = lib.Id, Name = lib.Name, Game = lib.Game, Aliases = lib.Aliases.ToList(), Version = lib.Version, Description = lib.Description, Terms = lib.Terms.ToList() };
        var json = JsonSerializer.Serialize(new { model.Id, model.Name, model.Game, model.Aliases, model.Version, model.Description, origin = lib.Origin, model.Terms }, AppSettings.JsonOptions);
        var path = Path.Combine(folder, lib.Id + ".json");
        AtomicFile.Write(path, json);
        Refresh();
    }

    /// <summary>Kullanıcı kütüphanesini kaldırır (gömülü olanlar kaldırılamaz).</summary>
    public static bool RemoveUser(string id)
    {
        if (UserFolder is null) return false;
        var path = Path.Combine(UserFolder, Slug(id) + ".json");
        if (!File.Exists(path)) return false;
        File.Delete(path);
        Refresh();
        return true;
    }

    private static IReadOnlyList<BuiltInGlossary> LoadAll()
    {
        var list = (_embedded ??= LoadEmbedded()).ToDictionary(g => g.Id);
        if (UserFolder is { } folder && Directory.Exists(folder))
            foreach (var file in Directory.EnumerateFiles(folder, "*.json").Order())
            {
                try
                {
                    var text = File.ReadAllText(file);
                    using var doc = JsonDocument.Parse(text);
                    var origin = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("origin", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString()! : "Dosya";
                    var lib = Parse(text, origin == "Uygulama" ? "Dosya" : origin);
                    list[lib.Id] = lib;
                }
                catch (Exception e) when (e is LibraryFormatException or JsonException or IOException or UnauthorizedAccessException) { /* bozuk dosya atlanır */ }
            }
        return list.Values.OrderBy(g => g.IsUser).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static IReadOnlyList<BuiltInGlossary> LoadEmbedded()
    {
        var asm = typeof(BuiltInGlossaries).Assembly;
        var list = new List<BuiltInGlossary>();
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.Contains(".Packs.BuiltIn.") && n.EndsWith(".json", StringComparison.Ordinal)).Order())
        {
            using var stream = asm.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            list.Add(Parse(reader.ReadToEnd(), "Uygulama"));
        }
        return list;
    }

    private static string Clean(string? s, int max)
    {
        var t = (s ?? "").Trim();
        t = new string(t.Where(c => !char.IsControl(c)).ToArray());
        return t.Length > max ? t[..max] : t;
    }

    private static string Slug(string s) => Regex.Replace(Glossary.SlugOf(s), "[^a-z0-9-]", "");
}

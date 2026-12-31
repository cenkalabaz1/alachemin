using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Alachemin.Core.Settings;

public sealed class BackupException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Yedeğin içeriği: ayarlar (tüm oyun profilleri dahil), oyun sözlükleri ve eklenen kütüphaneler.</summary>
public sealed record BackupContents(string AppVersion, DateTime Created, AppSettings Settings,
    IReadOnlyDictionary<string, string> Glossaries, IReadOnlyDictionary<string, string> Libraries);

/// <summary>
/// Tam yedek (.alyedek): zip içinde manifest.json + settings.json + glossaries/*.json + libraries/*.json.
/// API anahtarları (DPAPI, yalnız bu hesapta çözülür), modeller ve çeviri geçmişi yedeğe GİRMEZ.
/// Okurken: yalnız beklenen adlar, her dosya en çok 1 MB, en çok 400 dosya, JSON doğrulanır.
/// </summary>
public static partial class Backup
{
    public const string Extension = ".alyedek";
    private const long MaxEntryBytes = 1024 * 1024;
    private const int MaxEntries = 400;
    private const long MaxTotalBytes = 64L * 1024 * 1024;

    private sealed record Manifest(string Kind, string AppVersion, DateTime Created);

    public static void Write(Stream output, string appVersion, AppSettings settings,
        IReadOnlyDictionary<string, string> glossaries, IReadOnlyDictionary<string, string> libraries)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        Add(zip, "manifest.json", JsonSerializer.Serialize(new Manifest("alachemin-backup", appVersion, DateTime.UtcNow), AppSettings.JsonOptions));
        Add(zip, "settings.json", JsonSerializer.Serialize(settings, AppSettings.JsonOptions));
        foreach (var (slug, json) in glossaries) Add(zip, $"glossaries/{slug}.json", json);
        foreach (var (slug, json) in libraries) Add(zip, $"libraries/{slug}.json", json);
    }

    public static BackupContents Read(Stream input)
    {
        ZipArchive zip;
        try { zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true); }
        catch (InvalidDataException e) { throw new BackupException("Dosya bir Alachemin yedeği değil (zip okunamadı).", e); }
        using (zip)
        {
            if (zip.Entries.Count > MaxEntries) throw new BackupException("Yedekte çok fazla dosya var.");
            string? manifest = null, settings = null;
            var glossaries = new Dictionary<string, string>();
            var libraries = new Dictionary<string, string>();
            long total = 0;
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith('/')) continue; // klasör girdisi
                if (entry.Length > MaxEntryBytes) throw new BackupException($"{entry.FullName} çok büyük.");
                var name = entry.FullName.Replace('\\', '/');
                var text = ReadLimited(entry);
                if ((total += text.Length) > MaxTotalBytes) throw new BackupException("Yedek açılınca çok büyük oluyor.");
                if (name == "manifest.json") manifest = text;
                else if (name == "settings.json") settings = text;
                else if (DataFile().Match(name) is { Success: true } m)
                {
                    try { using var _ = JsonDocument.Parse(text); }
                    catch (JsonException e) { throw new BackupException($"{name} bozuk (JSON okunamadı).", e); }
                    (m.Groups[1].Value == "glossaries" ? glossaries : libraries)[m.Groups[2].Value] = text;
                }
                else throw new BackupException($"Yedekte izin verilmeyen dosya: {name}");
            }
            if (manifest is null || settings is null) throw new BackupException("Yedekte manifest.json ya da settings.json eksik.");
            try
            {
                var man = JsonSerializer.Deserialize<Manifest>(manifest, AppSettings.JsonOptions);
                if (man?.Kind != "alachemin-backup") throw new BackupException("Dosya bir Alachemin yedeği değil.");
                var s = JsonSerializer.Deserialize<AppSettings>(settings, AppSettings.JsonOptions) ?? throw new BackupException("settings.json boş.");
                return new BackupContents(man.AppVersion, man.Created, s.Sanitized(), glossaries, libraries);
            }
            catch (JsonException e) { throw new BackupException("Yedek ayarları bozuk (JSON okunamadı).", e); }
        }
    }

    /// <summary>Dosya adı yedeğe uygun mu (küçük harf, rakam, tire)?</summary>
    public static bool IsSafeSlug(string slug) => SafeSlug().IsMatch(slug);

    private static void Add(ZipArchive zip, string name, string text)
    {
        using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new System.Text.UTF8Encoding(false));
        w.Write(text);
    }

    private static string ReadLimited(ZipArchiveEntry entry)
    {
        try { return ReadEntry(entry); }
        catch (InvalidDataException e) { throw new BackupException($"{entry.FullName} okunamadı; yedek dosyası bozuk.", e); }
    }

    private static string ReadEntry(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        int n;
        while ((n = s.Read(buffer)) > 0)
        {
            ms.Write(buffer, 0, n);
            if (ms.Length > MaxEntryBytes) throw new BackupException($"{entry.FullName} çok büyük.");
        }
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    [GeneratedRegex("^(glossaries|libraries)/([a-z0-9][a-z0-9-]{0,79})\\.json$")]
    private static partial Regex DataFile();

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,79}$")]
    private static partial Regex SafeSlug();
}

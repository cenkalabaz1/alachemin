using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Alachemin.Core.Geometry;
using Alachemin.Core.Settings;
using Alachemin.Core.Translation;

namespace Alachemin.Core.Packs;

/// <summary>Paket kimliği ve açıklaması.</summary>
public sealed record PackManifest(int Format, string Id, string Name, string Game, string Version, string Author, DateTime Created);

/// <summary>Paketten gelebilecek ayarlar — yalnız bunlar. Anahtar, adres, sunucu ayarı paketten ASLA gelmez.</summary>
/// <remarks><paramref name="Look"/>: oyunun görünüm profili (yazı, çerçeve, yerleşim, alan); eski paketlerde yok.</remarks>
public sealed record PackSettings(NormRect? SubtitleArea, string? ExtraInstruction, GameProfile? Look = null);

public enum PackSignature
{
    /// <summary>İmza geçerli.</summary>
    Valid,
    /// <summary>İmza yok.</summary>
    Missing,
    /// <summary>İmza var ama içerik değişmiş ya da imza bozuk.</summary>
    Invalid,
}

public sealed record PackContents(
    PackManifest Manifest,
    IReadOnlyList<GlossaryTerm> Glossary,
    PackSettings Settings,
    PackSignature Signature,
    string? PublisherFingerprint);

public sealed class PackException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Oyun paketi (.alpack): zip içinde manifest.json + glossary.json + settings.json + signature.json.
/// İmza ECDSA P-256 / SHA-256; imzalanan veri her dosyanın adı ve SHA-256 özetinin sıralı listesidir.
/// Okurken: yalnız beklenen dosya adları, her dosya en çok 1 MB, yol kaçışı yok, bozuk JSON → anlaşılır hata.
/// </summary>
public static class GamePack
{
    public const string Extension = ".alpack";
    public const int FormatVersion = 1;
    private const long MaxEntryBytes = 1024 * 1024;
    private static readonly string[] ContentFiles = ["glossary.json", "manifest.json", "settings.json"];
    private const string SignatureFile = "signature.json";

    private sealed record SignatureModel(string Algorithm, string PublicKey, string Signature);

    private static JsonSerializerOptions Json => AppSettings.JsonOptions;

    /// <summary>Yayıncı parmak izi: açık anahtarın (SPKI) SHA-256'sının ilk 16 baytı, 4'lü gruplar.</summary>
    public static string Fingerprint(byte[] publicKeySpki)
    {
        var hex = Convert.ToHexString(SHA256.HashData(publicKeySpki), 0, 16);
        return string.Join('-', Enumerable.Range(0, 8).Select(i => hex.Substring(i * 4, 4)));
    }

    public static void Write(Stream output, PackManifest manifest, IReadOnlyList<GlossaryTerm> glossary, PackSettings settings, ECDsa? signer)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["manifest.json"] = JsonSerializer.SerializeToUtf8Bytes(manifest with { Format = FormatVersion }, Json),
            ["glossary.json"] = JsonSerializer.SerializeToUtf8Bytes(glossary, Json),
            ["settings.json"] = JsonSerializer.SerializeToUtf8Bytes(settings with { Look = Shareable(settings.Look) }, Json),
        };
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        foreach (var (name, data) in files) Add(zip, name, data);
        if (signer is not null)
        {
            var signature = signer.SignData(SignedBytes(files), HashAlgorithmName.SHA256);
            var model = new SignatureModel("ECDSA-P256-SHA256", Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo()), Convert.ToBase64String(signature));
            Add(zip, SignatureFile, JsonSerializer.SerializeToUtf8Bytes(model, Json));
        }
    }

    private static void Add(ZipArchive zip, string name, byte[] data)
    {
        using var s = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        s.Write(data);
    }

    private static byte[] SignedBytes(IReadOnlyDictionary<string, byte[]> files)
    {
        var sb = new StringBuilder("alachemin-pack-v1\n");
        foreach (var name in files.Keys.Order(StringComparer.Ordinal))
            sb.Append(name).Append('\n').Append(Convert.ToHexString(SHA256.HashData(files[name]))).Append('\n');
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    public static PackContents Read(Stream input)
    {
        ZipArchive zip;
        try { zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true); }
        catch (InvalidDataException e) { throw new PackException("Dosya bir Alachemin paketi değil (zip okunamadı).", e); }

        using (zip)
        {
            if (zip.Entries.Count > 8) throw new PackException("Pakette beklenmeyen dosyalar var.");
            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            byte[]? signature = null;
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName;
                if (name != SignatureFile && !ContentFiles.Contains(name))
                    throw new PackException($"Pakette izin verilmeyen dosya: {name}");
                if (entry.Length > MaxEntryBytes) throw new PackException($"{name} çok büyük.");
                var data = ReadLimited(entry);
                if (name == SignatureFile) signature = data; else files[name] = data;
            }
            foreach (var required in ContentFiles)
                if (!files.ContainsKey(required)) throw new PackException($"Pakette {required} eksik.");

            PackManifest manifest;
            List<GlossaryTerm> glossary;
            PackSettings settings;
            try
            {
                manifest = JsonSerializer.Deserialize<PackManifest>(files["manifest.json"], Json) ?? throw new PackException("manifest.json boş.");
                glossary = JsonSerializer.Deserialize<List<GlossaryTerm>>(files["glossary.json"], Json) ?? [];
                settings = JsonSerializer.Deserialize<PackSettings>(files["settings.json"], Json) ?? new PackSettings(null, null);
            }
            catch (JsonException e) { throw new PackException("Paket içeriği bozuk (JSON okunamadı).", e); }

            if (manifest.Format > FormatVersion) throw new PackException("Bu paket daha yeni bir Alachemin sürümüyle yapılmış; uygulamayı güncelle.");
            // Oyun adı uygulanınca ayarlara yazılır; adsız paket ayarları bozmasın.
            if (string.IsNullOrWhiteSpace(manifest.Game)) throw new PackException("Pakette oyun adı yok.");
            settings = Clean(settings);
            glossary = new Glossary(glossary.Where(t => t is not null)).Terms.ToList();

            var (status, fingerprint) = Verify(files, signature);
            return new PackContents(manifest, glossary, settings, status, fingerprint);
        }
    }

    private static byte[] ReadLimited(ZipArchiveEntry entry)
    {
        try { return ReadEntry(entry); }
        catch (InvalidDataException e) { throw new PackException($"{entry.FullName} okunamadı; paket dosyası bozuk.", e); }
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        int n;
        while ((n = s.Read(buffer)) > 0)
        {
            ms.Write(buffer, 0, n);
            if (ms.Length > MaxEntryBytes) throw new PackException($"{entry.FullName} çok büyük.");
        }
        return ms.ToArray();
    }

    /// <summary>Paketten gelen ayarları sınırla: alan düzeltilir, talimat kısaltılır.</summary>
    private static PackSettings Clean(PackSettings s) => new(
        s.SubtitleArea?.Normalized(),
        s.ExtraInstruction is null ? null
            : s.ExtraInstruction.Length > AppSettings.MaxExtraInstruction ? s.ExtraInstruction[..AppSettings.MaxExtraInstruction] : s.ExtraInstruction,
        Shareable(s.Look?.Sanitized()));

    /// <summary>Başkasına giden görünüm: kişinin pencere başlığı (sekme adı, e-posta olabilir), programı ve ekranı pakete girmez, paketten de alınmaz.</summary>
    private static GameProfile? Shareable(GameProfile? look) =>
        look is null ? null : look with { LastUsedUtc = null, SourceWindowTitle = null, SourceWindowProcess = null, OverlayScreen = null };

    private static (PackSignature, string?) Verify(Dictionary<string, byte[]> files, byte[]? signatureJson)
    {
        if (signatureJson is null) return (PackSignature.Missing, null);
        try
        {
            var model = JsonSerializer.Deserialize<SignatureModel>(signatureJson, Json);
            if (model is null || model.Algorithm != "ECDSA-P256-SHA256") return (PackSignature.Invalid, null);
            var spki = Convert.FromBase64String(model.PublicKey);
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(spki, out _);
            if (key.KeySize != 256) return (PackSignature.Invalid, null);
            var ok = key.VerifyData(SignedBytes(files), Convert.FromBase64String(model.Signature), HashAlgorithmName.SHA256);
            return ok ? (PackSignature.Valid, Fingerprint(spki)) : (PackSignature.Invalid, Fingerprint(spki));
        }
        catch (Exception e) when (e is JsonException or FormatException or CryptographicException)
        {
            return (PackSignature.Invalid, null);
        }
    }

    /// <summary>Yeni imza anahtarı (P-256). Özel anahtar PKCS#8 olarak DPAPI'de saklanmalı.</summary>
    public static ECDsa NewSigner() => ECDsa.Create(ECCurve.NamedCurves.nistP256);
}

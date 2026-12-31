using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Alachemin.Core.Update;

/// <summary>
/// PC paketinin imzalı bilgisi (pc.json): ECDSA P-256, SHA-256, DER. Program indirmeden önce, hesap sunucusu yüklenirken denetler;
/// imza aracı imzalar. Programda ve hesap sunucusunda bu dosyanın birebir aynı kopyası durur. Başlık uygulamaya özeldir: başka programın paketi burada geçmez.
/// </summary>
public sealed partial record UpdatePackage(Version Version, string File, long Size, string Sha256, string Date, string[] Notes)
{
    public const string InfoName = "pc.json";
    public const int MaxInfoBytes = 64 * 1024;
    public const long MaxBytes = 600L << 20;
    private const string P256 = "1.2.840.10045.3.1.7";
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string FileName(string version) => $"Alachemin-Kur-{version}.exe";

    /// <summary>İmzalanan metin.</summary>
    public string Text() => string.Join('\n', "Alachemin-PC-1", Version.ToString(3), File, Size.ToString(CultureInfo.InvariantCulture), Sha256, Date, JsonSerializer.Serialize(Notes, Plain));

    public static byte[] Sign(ECDsa key, string text) => key.SignData(Encoding.UTF8.GetBytes(text), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

    public string ToJson(byte[] signature) =>
        JsonSerializer.Serialize(new { surum = Version.ToString(3), dosya = File, boy = Size, sha256 = Sha256, tarih = Date, notlar = Notes, imza = Convert.ToBase64String(signature) }, Plain);

    /// <summary>Açık anahtar (SPKI, base64). Boşsa, okunamıyorsa ya da P-256 değilse null: güncelleme kapalı kalır.</summary>
    public static ECDsa? ReadKey(string? publicKey)
    {
        if (string.IsNullOrWhiteSpace(publicKey)) return null;
        var key = ECDsa.Create();
        try
        {
            var bytes = Convert.FromBase64String(publicKey);
            key.ImportSubjectPublicKeyInfo(bytes, out var read);
            var curve = key.ExportParameters(false).Curve.Oid;
            if (read == bytes.Length && (curve.Value == P256 || curve.FriendlyName is "nistP256" or "ECDSA_P256")) return key;
        }
        catch (Exception e) when (e is FormatException or CryptographicException) { }
        key.Dispose();
        return null;
    }

    /// <summary>Biçimi, adı ya da imzası tutmayan bilgi null döner.</summary>
    public static UpdatePackage? Read(ReadOnlyMemory<byte> json, ECDsa key)
    {
        if (json.Length > MaxInfoBytes) return null;
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var r = doc.RootElement;
            string S(string name) => r.GetProperty(name).GetString()!;
            if (ParseVersion(S("surum")) is not { } version) return null;
            var p = new UpdatePackage(version, S("dosya"), r.GetProperty("boy").GetInt64(), S("sha256"), S("tarih"), [.. r.GetProperty("notlar").EnumerateArray().Select(x => x.GetString()!)]);
            if (p.File != FileName(version.ToString(3)) || p.Size is <= 0 or > MaxBytes || !Hash().IsMatch(p.Sha256) || p.Notes.Length > 100
                || !DateOnly.TryParseExact(p.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return null;
            return key.VerifyData(Encoding.UTF8.GetBytes(p.Text()), Convert.FromBase64String(S("imza")), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence) ? p : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or ArgumentException or CryptographicException) { return null; }
    }

    /// <summary>Yalnız "1.0.1" biçimi; geçersizse null.</summary>
    public static Version? ParseVersion(string? text) => text is not null && VersionPattern().IsMatch(text) ? Version.Parse(text) : null;

    [GeneratedRegex(@"^(0|[1-9][0-9]{0,5})\.(0|[1-9][0-9]{0,5})\.(0|[1-9][0-9]{0,5})\z")]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"^[0-9a-f]{64}\z")]
    private static partial Regex Hash();
}

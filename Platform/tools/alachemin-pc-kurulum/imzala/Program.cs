// Alachemin paketlerinin imza ve tar aracı.
//   imzala anahtar <ozel.dpapi> <acik.pem>     yeni P-256 çifti; özel anahtar bu Windows hesabına bağlı şifreli (DPAPI) yazılır, var olanın üstüne yazmaz
//   imzala acik <acik.pem>                     açık anahtarı tek satır base64 verir (derlemeye gömülen biçim)
//   imzala pc <setup.exe> <surum> <tarih> <notlar.txt> <ozel.dpapi> <acik.pem> <paket.tar>
using System.Formats.Tar;
using System.Security.Cryptography;
using System.Text;
using Alachemin.Core.Update;

Console.OutputEncoding = new UTF8Encoding(false);
byte[] baglam = "Alachemin paket imzasi"u8.ToArray();
string Ozet(string yol) { using var f = File.OpenRead(yol); return Convert.ToHexStringLower(SHA256.HashData(f)); }
ECDsa Acik(string pem)
{
    using var k = ECDsa.Create(); k.ImportFromPem(File.ReadAllText(pem));
    return UpdatePackage.ReadKey(Convert.ToBase64String(k.ExportSubjectPublicKeyInfo())) ?? throw new CryptographicException("Açık anahtar P-256 değil.");
}
byte[] Imzala(string metin, string ozel, string acik)
{
    using var k = ECDsa.Create(); var duz = ProtectedData.Unprotect(File.ReadAllBytes(ozel), baglam, DataProtectionScope.CurrentUser);
    try { k.ImportPkcs8PrivateKey(duz, out _); } finally { CryptographicOperations.ZeroMemory(duz); }
    // Gömülü açık anahtar bu özel anahtarın eşi değilse paket hiçbir bilgisayarda kabul edilmez
    using var a = Acik(acik);
    if (!a.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(k.ExportSubjectPublicKeyInfo())) throw new CryptographicException("Açık ve özel anahtar birbirinin eşi değil.");
    return UpdatePackage.Sign(k, metin);
}
static void Yaz(TarWriter w, string ad, Stream veri) =>
    w.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, ad) { DataStream = veri, Mode = (UnixFileMode)Convert.ToInt32("644", 8), ModificationTime = DateTimeOffset.UtcNow });

try
{
    switch (args)
    {
        case ["anahtar", var ozel, var acik]:
        {
            foreach (var y in new[] { ozel, acik }) if (File.Exists(y)) throw new IOException("Zaten var, üstüne yazılmadı: " + y);
            using var k = ECDsa.Create(ECCurve.NamedCurves.nistP256); var duz = k.ExportPkcs8PrivateKey();
            try { using var f = new FileStream(ozel, FileMode.CreateNew); f.Write(ProtectedData.Protect(duz, baglam, DataProtectionScope.CurrentUser)); }
            finally { CryptographicOperations.ZeroMemory(duz); }
            File.WriteAllText(acik, k.ExportSubjectPublicKeyInfoPem() + "\n"); return 0;
        }
        case ["acik", var acik]: { using var k = Acik(acik); Console.WriteLine(Convert.ToBase64String(k.ExportSubjectPublicKeyInfo())); return 0; }
        case ["pc", var setup, var surum, var tarih, var notDosyasi, var ozel, var acik, var tar]:
        {
            var v = UpdatePackage.ParseVersion(surum) ?? throw new IOException("Sürüm 1.0.1 biçiminde olmalı.");
            if (Path.GetFileName(setup) != UpdatePackage.FileName(surum)) throw new IOException("Setup adı sürümle uyuşmuyor: " + setup);
            string[] notlar = [.. File.ReadAllLines(notDosyasi).Select(x => x.Trim()).Where(x => x.StartsWith("- ")).Select(x => x[2..].Trim())];
            if (notlar.Length == 0) throw new IOException("Sürüm notunda \"- \" ile başlayan satır yok: " + notDosyasi);
            var p = new UpdatePackage(v, UpdatePackage.FileName(surum), new FileInfo(setup).Length, Ozet(setup), tarih, notlar);
            var bilgi = Encoding.UTF8.GetBytes(p.ToJson(Imzala(p.Text(), ozel, acik)));
            using (var a = Acik(acik)) if (UpdatePackage.Read(bilgi, a) is null) throw new CryptographicException("Paket bilgisi kendi denetiminden geçmedi (tarih, boy ya da not sayısı).");
            using var h = File.Create(tar); using var w = new TarWriter(h, TarEntryFormat.Ustar);
            Yaz(w, UpdatePackage.InfoName, new MemoryStream(bilgi)); using var f = File.OpenRead(setup); Yaz(w, p.File, f); return 0;
        }
        default: Console.Error.WriteLine("Kullanım: Program.cs'in başında."); return 2;
    }
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException) { Console.Error.WriteLine(e.Message); return 1; }

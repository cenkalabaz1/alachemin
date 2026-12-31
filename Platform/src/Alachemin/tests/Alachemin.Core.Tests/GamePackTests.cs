using System.IO.Compression;
using System.Text;
using Alachemin.Core.Geometry;
using Alachemin.Core.Packs;
using Alachemin.Core.Translation;

namespace Alachemin.Core.Tests;

public class GamePackTests
{
    private static readonly PackManifest Manifest = new(1, "test.pack", "Deneme paketi", "Deneme Oyunu", "1.0", "biri", new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc));
    private static readonly GlossaryTerm[] Terms = [new("Kestrel", ""), new("bridge", "köprü")];

    private static MemoryStream Build(System.Security.Cryptography.ECDsa? signer, PackSettings? settings = null)
    {
        var ms = new MemoryStream();
        GamePack.Write(ms, Manifest, Terms, settings ?? new PackSettings(new NormRect(0.1, 0.7, 0.9, 0.95), "Resmi dil kullan."), signer);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void SignedPack_RoundTrips_AndVerifies()
    {
        using var key = GamePack.NewSigner();
        var p = GamePack.Read(Build(key));
        Assert.Equal(PackSignature.Valid, p.Signature);
        Assert.Equal(GamePack.Fingerprint(key.ExportSubjectPublicKeyInfo()), p.PublisherFingerprint);
        Assert.Equal("Deneme Oyunu", p.Manifest.Game);
        Assert.Equal(2, p.Glossary.Count);
        Assert.Equal(0.7, p.Settings.SubtitleArea!.Value.Top, 3);
        Assert.Equal("Resmi dil kullan.", p.Settings.ExtraInstruction);
    }

    [Fact]
    public void UnsignedPack_IsMissing()
    {
        Assert.Equal(PackSignature.Missing, GamePack.Read(Build(null)).Signature);
    }

    [Fact]
    public void TamperedPack_IsInvalid()
    {
        using var key = GamePack.NewSigner();
        var original = Build(key).ToArray();
        var tampered = new MemoryStream();
        tampered.Write(original);
        tampered.Position = 0;
        using (var zip = new ZipArchive(tampered, ZipArchiveMode.Update, leaveOpen: true))
        {
            zip.GetEntry("glossary.json")!.Delete();
            using var s = zip.CreateEntry("glossary.json").Open();
            s.Write("""[{"source":"bridge","target":"KÖTÜ"}]"""u8);
        }
        tampered.Position = 0;
        Assert.Equal(PackSignature.Invalid, GamePack.Read(tampered).Signature);
    }

    [Theory]
    [InlineData("../evil.json")]
    [InlineData("settings.exe")]
    public void UnexpectedFile_IsRejected(string name)
    {
        var ms = Build(null);
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        using (var s = zip.CreateEntry(name).Open()) s.Write("x"u8);
        ms.Position = 0;
        Assert.Throws<PackException>(() => GamePack.Read(ms));
    }

    [Fact]
    public void NotAZip_GivesReadableError()
    {
        var e = Assert.Throws<PackException>(() => GamePack.Read(new MemoryStream(Encoding.UTF8.GetBytes("hello"))));
        Assert.Contains("paketi değil", e.Message);
    }

    [Fact]
    public void Settings_AreSanitized()
    {
        var longText = new string('a', 5000);
        var p = GamePack.Read(Build(null, new PackSettings(new NormRect(0.9, 0.9, 0.1, 0.1), longText)));
        Assert.True(p.Settings.SubtitleArea!.Value.Right > p.Settings.SubtitleArea.Value.Left);
        Assert.Equal(1000, p.Settings.ExtraInstruction!.Length);
    }
}

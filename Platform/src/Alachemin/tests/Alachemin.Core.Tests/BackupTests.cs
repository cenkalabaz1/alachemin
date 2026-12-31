using System.IO.Compression;
using System.Text;
using Alachemin.Core.Packs;
using Alachemin.Core.Settings;
using Xunit;

namespace Alachemin.Core.Tests;

/// <summary>Tam yedek ve oyun paketindeki görünüm profili (01.12.2026).</summary>
public class BackupTests
{
    [Fact]
    public void Backup_round_trips_settings_profiles_and_files()
    {
        var s = new AppSettings { GameName = "GTA 6" }.WithProfileSaved("GTA 6").WithProfileSaved("");
        using var ms = new MemoryStream();
        Backup.Write(ms, "0.1.0", s, new Dictionary<string, string> { ["gta-6"] = "{\"terms\":[]}" }, new Dictionary<string, string> { ["lib"] = "{}" });
        ms.Position = 0;
        var b = Backup.Read(ms);
        Assert.Equal("0.1.0", b.AppVersion);
        Assert.Equal("GTA 6", b.Settings.GameName);
        Assert.Equal(2, b.Settings.Profiles.Count);
        Assert.Equal("{\"terms\":[]}", b.Glossaries["gta-6"]);
        Assert.True(b.Libraries.ContainsKey("lib"));
    }

    [Theory]
    [InlineData("../evil.json")]
    [InlineData("glossaries/../../x.json")]
    [InlineData("secure/key.bin")]
    [InlineData("glossaries/Büyük.json")]
    public void Backup_rejects_unexpected_files(string name)
    {
        using var ms = new MemoryStream();
        Backup.Write(ms, "0.1.0", new AppSettings(), new Dictionary<string, string>(), new Dictionary<string, string>());
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        using (var w = new StreamWriter(zip.CreateEntry(name).Open())) w.Write("{}");
        ms.Position = 0;
        Assert.Throws<BackupException>(() => Backup.Read(ms));
    }

    [Fact]
    public void Backup_rejects_non_backup_zip()
    {
        using var ms = new MemoryStream(Encoding.UTF8.GetBytes("zip değil"));
        Assert.Throws<BackupException>(() => Backup.Read(ms));
    }

    [Fact]
    public void Pack_carries_look_profile_and_old_packs_have_none()
    {
        var look = new AppSettings().WithProfileSaved("Oyun").Profiles["oyun"] with { OverlayScale = 140 };
        using var key = GamePack.NewSigner();
        using var ms = new MemoryStream();
        GamePack.Write(ms, new PackManifest(1, "oyun", "Oyun paketi", "Oyun", "1", "test", DateTime.UtcNow), [], new PackSettings(null, null, look), key);
        ms.Position = 0;
        var p = GamePack.Read(ms);
        Assert.Equal(PackSignature.Valid, p.Signature);
        Assert.Equal(140, p.Settings.Look!.OverlayScale);

        using var old = new MemoryStream();
        GamePack.Write(old, new PackManifest(1, "oyun", "Oyun paketi", "Oyun", "1", "test", DateTime.UtcNow), [], new PackSettings(null, null), key);
        old.Position = 0;
        Assert.Null(GamePack.Read(old).Settings.Look);
    }
}

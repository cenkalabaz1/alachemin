using System.IO.Compression;
using System.Net;
using System.Text.Json.Nodes;
using Alachemin.Core.Account;
using Alachemin.Core.Geometry;
using Alachemin.Core.Packs;
using Alachemin.Core.Settings;

namespace Alachemin.Core.Tests;

public sealed class HesapEk : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("alachemin-hesap-ek").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class Reply(HttpStatusCode status, string body, string? cookie = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var r = new HttpResponseMessage(status) { Content = new StringContent(body) };
            if (cookie is not null) r.Headers.Add("Set-Cookie", cookie);
            return Task.FromResult(r);
        }
    }

    private static GameProfile Profile(int? screen, string? title = null) =>
        new(new SubtitleStyle(), OverlayPlacement.Above, 100, NormRect.SubtitleBand, Name: "Oyun", SourceWindowTitle: title, SourceWindowProcess: title is null ? null : "msedge", OverlayScreen: screen);

    [Fact]
    public void Ayni_anda_kayitlar_birbirini_bozmaz()
    {
        var store = new JsonSettingsStore(Path.Combine(_dir, "settings.json"));
        Parallel.For(0, 40, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => store.Save(new AppSettings { GameName = "Oyun " + i }));
        Assert.StartsWith("Oyun ", store.Load().GameName);
        Assert.False(File.Exists(store.Path + ".tmp"));
    }

    [Fact]
    public void Baska_program_dosyayi_kisa_sure_tutarsa_kayit_yine_yapilir()
    {
        var store = new JsonSettingsStore(Path.Combine(_dir, "settings.json"));
        store.Save(new AppSettings { GameName = "Eski" });
        var held = new FileStream(store.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = new Thread(() => { Thread.Sleep(60); held.Dispose(); });  // havuz doluyken geç kalmasın
        release.Start();
        store.Save(new AppSettings { GameName = "Yeni" });
        release.Join();
        Assert.Equal("Yeni", store.Load().GameName);
    }

    [Fact]
    public void Bos_deger_yazili_ayar_dosyasi_acilir()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{"gameName":null,"extraInstruction":null,"llmModel":null,"uiTheme":"light"}""");
        var s = new JsonSettingsStore(path).Load();
        Assert.Equal(("", "", "", "light"), (s.GameName, s.ExtraInstruction, s.LlmModel, s.UiTheme));
        Assert.Equal("", PersonalSettings.Apply(new AppSettings(), new JsonObject { ["gameName"] = null }).GameName);
    }

    [Fact]
    public void Bilgisayara_ozgu_degerler_hesaba_gitmez_ve_yerelde_ezilmez()
    {
        var home = new AppSettings { Profiles = new() { ["oyun"] = Profile(2) }, DubbingOptions = new() { DeviceId = "ev-kulaklik", Volume = 70 } };
        var sent = PersonalSettings.Extract(home);
        Assert.DoesNotContain("ev-kulaklik", sent.ToJsonString());
        Assert.False(sent["profiles"]!["oyun"]!.AsObject().ContainsKey("overlayScreen"));

        // Eski sürümün kaydı bu değerleri taşıyabilir.
        sent["dubbingOptions"]!["deviceId"] = "ev-kulaklik";
        sent["profiles"]!["oyun"]!["overlayScreen"] = 2;
        var office = new AppSettings { Profiles = new() { ["oyun"] = Profile(1) }, DubbingOptions = new() { DeviceId = "ofis" } };
        var merged = PersonalSettings.Apply(office, sent);
        Assert.Equal(("ofis", 70, 1), (merged.DubbingOptions.DeviceId, merged.DubbingOptions.Volume, merged.Profiles["oyun"].OverlayScreen));
        Assert.Equal(SyncStep.Same, PersonalSettings.Next(sent, PersonalSettings.Extract(home), true, true, false));
    }

    [Fact]
    public void Iki_taraf_da_degistiyse_hicbiri_ezilmez()
    {
        var local = PersonalSettings.Extract(new AppSettings { UiTheme = "light" });
        var account = PersonalSettings.Extract(new AppSettings { UiAccent = "blue" });
        Assert.Equal(SyncStep.Ask, PersonalSettings.Next(account, local, accountChanged: true, localChanged: true, firstLogin: false));
        Assert.Equal(SyncStep.Push, PersonalSettings.Next(account, local, false, true, false));
        Assert.Equal(SyncStep.Pull, PersonalSettings.Next(account, local, true, false, false));
        Assert.Equal(SyncStep.Ask, PersonalSettings.Next(account, local, true, false, firstLogin: true));
        Assert.Equal(SyncStep.Push, PersonalSettings.Next(null, local, true, false, false));
    }

    [Theory]
    [InlineData("<html>Otel ağına giriş yap</html>")]
    [InlineData("[]")]
    public async Task Json_olmayan_yanit_oturumu_bitirmez(string body)
    {
        var client = new AccountClient(new HttpClient(new Reply(HttpStatusCode.OK, body)), AccountClient.DefaultServer) { Session = "oturum-1" };
        await Assert.ThrowsAsync<AccountException>(() => client.MeAsync());
        await Assert.ThrowsAsync<AccountException>(() => client.GetSettingsAsync());
        Assert.False(await client.PingAsync());
        Assert.Equal("oturum-1", client.Session);
    }

    [Fact]
    public async Task Oturum_anahtari_gunlukte_maskelenir()
    {
        var client = new AccountClient(new HttpClient(new Reply(HttpStatusCode.OK, "{}", "alachemin_oturum=Zq81xTTestOturumu; path=/")), AccountClient.DefaultServer);
        await client.LoginAsync("a", "b");
        Assert.DoesNotContain("Zq81xTTestOturumu", SecretMasker.Mask("istek: " + client.Session));
    }

    private static readonly PackManifest Manifest = new(1, "oyun", "Oyun paketi", "Oyun", "1", "x", DateTime.UnixEpoch);

    [Fact]
    public void Pakete_pencere_basligi_ve_ekran_girmez()
    {
        using var ms = new MemoryStream();
        GamePack.Write(ms, Manifest, [], new PackSettings(null, null, Profile(2, "Gelen Kutusu - kisi@ornek.com")), null);
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: true))
        using (var r = new StreamReader(zip.GetEntry("settings.json")!.Open()))
            Assert.DoesNotContain("ornek.com", r.ReadToEnd());
        ms.Position = 0;
        var look = GamePack.Read(ms).Settings.Look!;
        Assert.Null(look.SourceWindowTitle);
        Assert.Null(look.OverlayScreen);
    }

    private static MemoryStream Zip(params (string Name, string Text)[] files)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in files)
            {
                using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open());
                w.Write(text);
            }
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void Adsiz_ya_da_bozuk_paket_anlasilir_hata_verir()
    {
        Assert.Throws<PackException>(() => GamePack.Read(Zip(("manifest.json", """{"format":1}"""), ("glossary.json", "[null]"), ("settings.json", "{}"))));

        var data = Zip(("manifest.json", new string('a', 500))).ToArray();
        data.AsSpan(30 + "manifest.json".Length, 4).Fill(0xFF);   // sıkıştırılmış veri bozuldu
        Assert.Throws<PackException>(() => GamePack.Read(new MemoryStream(data)));
        Assert.Throws<BackupException>(() => Backup.Read(new MemoryStream(data)));
    }

    [Fact]
    public void Acilinca_devlesen_yedek_reddedilir()
    {
        var big = "\"" + new string('a', 1_000_000) + "\"";
        var e = Assert.Throws<BackupException>(() => Backup.Read(Zip([.. Enumerable.Range(0, 70).Select(i => ($"libraries/a{i}.json", big))])));
        Assert.Contains("çok büyük", e.Message);
    }
}

/// <summary>Ortak kütüphane klasörünü değiştirdiği için öteki testlerle aynı anda koşmaz.</summary>
[CollectionDefinition("Kutuphane klasoru", DisableParallelization = true)]
[Collection("Kutuphane klasoru")]
public sealed class HesapEkKutuphane : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("alachemin-hesap-ek").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Nesne_olmayan_kutuphane_dosyasi_kutuphaneyi_cokertmez()
    {
        var before = BuiltInGlossaries.UserFolder;
        try
        {
            File.WriteAllText(Path.Combine(_dir, "bozuk.json"), "[]");
            BuiltInGlossaries.UserFolder = _dir;
            BuiltInGlossaries.Refresh();
            Assert.NotEmpty(BuiltInGlossaries.All);
        }
        finally { BuiltInGlossaries.UserFolder = before; BuiltInGlossaries.Refresh(); }
    }
}

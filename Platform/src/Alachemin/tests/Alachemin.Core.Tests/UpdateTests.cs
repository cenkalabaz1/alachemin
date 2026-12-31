using System.Net;
using System.Security.Cryptography;
using System.Text;
using Alachemin.Core.Update;
using Xunit;

namespace Alachemin.Core.Tests;

/// <summary>İmzalı güncelleme: yalnız doğru anahtarla imzalı, bu programa ait ve daha yeni paket alınır.</summary>
public sealed class UpdateTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "alachemin-guncelle-" + Guid.NewGuid().ToString("N"));
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static readonly byte[] Setup = RandomNumberGenerator.GetBytes(300_000);

    public void Dispose() { _key.Dispose(); if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    private static string Public(ECDsa key) => Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    private static UpdatePackage Package(string version, byte[]? setup = null) =>
        new(Version.Parse(version), UpdatePackage.FileName(version), (setup ?? Setup).Length, Convert.ToHexStringLower(SHA256.HashData(setup ?? Setup)), "2026-12-24", ["Yeni okuma", "\"tırnak\" ve ş"]);
    private static string Signed(UpdatePackage p, ECDsa key) => p.ToJson(UpdatePackage.Sign(key, p.Text()));

    private sealed class Server : HttpMessageHandler
    {
        public string? Info; public byte[] File = Setup; public HttpStatusCode Status = HttpStatusCode.OK; public bool Down; public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Calls++;
            if (Down) throw new HttpRequestException("kapalı");
            if (Status != HttpStatusCode.OK) return Task.FromResult(new HttpResponseMessage(Status));
            return Task.FromResult(r.RequestUri!.AbsolutePath switch
            {
                "/latest/download/pc.json" when Info is not null => new HttpResponseMessage { Content = new StringContent(Info) },
                { } y when y.StartsWith("/download/v") && y.EndsWith(".exe") => new HttpResponseMessage { Content = new ByteArrayContent(File) },
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            });
        }
    }
    private Updater New(Server s, string? key = null, string current = "1.0.1") => new(new HttpClient(s), () => new Uri("https://ad.ornek.ts.net:49755/"), key ?? Public(_key), current, _folder);
    private string[] Files => Directory.Exists(_folder) ? [.. Directory.GetFiles(_folder).Select(f => Path.GetFileName(f)!)] : [];

    [Fact]
    public async Task Correctly_signed_newer_package_is_downloaded_and_started()
    {
        using var u = New(new Server { Info = Signed(Package("1.0.2"), _key) });
        var p = await u.CheckAsync();
        Assert.Equal(new Version(1, 0, 2), p!.Version);
        Assert.Equal("\"tırnak\" ve ş", p.Notes[1]);
        await u.DownloadAsync();
        Assert.Equal(["Alachemin-Kur-1.0.2.exe"], Files);
        string? started = null;
        u.Launch(f => { started = f; Assert.Throws<IOException>(() => File.AppendAllText(f, "x")); });   // başlarken değiştirilemez
        Assert.Equal(Setup, File.ReadAllBytes(started!));
    }

    [Theory]
    [InlineData("1.0.1")]   // aynı sürüm
    [InlineData("1.0.0")]   // doğru imzalı eski sürüm
    [InlineData("0.9.9")]
    public async Task Same_or_older_version_is_not_offered(string version)
    {
        using var u = New(new Server { Info = Signed(Package(version), _key) });
        Assert.Null(await u.CheckAsync());
        await Assert.ThrowsAsync<UpdateException>(() => u.DownloadAsync());
        Assert.Empty(Files);
    }

    public static TheoryData<string> BadInfo => ["imzasız", "başka anahtar", "başka başlık", "değişmiş not", "değişmiş sürüm", "yinelenen alan", "başka ad", "bozuk", "çok büyük"];

    [Theory, MemberData(nameof(BadInfo))]
    public async Task Bad_package_info_is_rejected(string kind)
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = Package("1.0.2");
        var good = Signed(p, _key);
        var info = kind switch
        {
            "imzasız" => p.ToJson([]),
            "başka anahtar" => Signed(p, other),
            "başka başlık" => p.ToJson(UpdatePackage.Sign(_key, p.Text().Replace("Alachemin-PC-1", "Baska-PC-1"))),
            "değişmiş not" => good.Replace("Yeni okuma", "Yeni 0kuma"),
            "değişmiş sürüm" => good.Replace("1.0.2", "1.0.3"),
            "yinelenen alan" => good.Replace("{\"surum\"", "{\"surum\":\"9.0.0\",\"surum\""),
            "başka ad" => Signed(p with { File = "BrickLab-Kur-1.0.2.exe" }, _key),
            "bozuk" => "{",
            _ => good + new string(' ', UpdatePackage.MaxInfoBytes),
        };
        Assert.NotEqual(good, info);
        using var u = New(new Server { Info = info });
        await Assert.ThrowsAsync<UpdateException>(() => u.CheckAsync());
        Assert.Null(u.Offered);
        await Assert.ThrowsAsync<UpdateException>(() => u.DownloadAsync());
        Assert.Empty(Files);
    }

    [Theory]
    [InlineData("bir bayt")]
    [InlineData("yarım")]
    [InlineData("uzun")]
    public async Task Bad_setup_is_deleted(string kind)
    {
        var bytes = (byte[])Setup.Clone();
        if (kind == "bir bayt") bytes[1234] ^= 1; else if (kind == "yarım") bytes = bytes[..^10]; else bytes = [.. bytes, 0];
        using var u = New(new Server { Info = Signed(Package("1.0.2"), _key), File = bytes });
        await u.CheckAsync();
        await Assert.ThrowsAsync<UpdateException>(() => u.DownloadAsync());
        Assert.Null(u.Ready);
        Assert.Empty(Files);
        Assert.Throws<UpdateException>(() => u.Launch(_ => Assert.Fail("başlamamalı")));
    }

    [Fact]
    public async Task Setup_changed_after_download_is_not_started()
    {
        using var u = New(new Server { Info = Signed(Package("1.0.2"), _key) });
        await u.CheckAsync();
        await u.DownloadAsync();
        File.AppendAllText(Path.Combine(_folder, "Alachemin-Kur-1.0.2.exe"), "x");
        Assert.Throws<UpdateException>(() => u.Launch(_ => Assert.Fail("başlamamalı")));
        Assert.Empty(Files);
    }

    [Theory]
    [InlineData("")]
    [InlineData("bozuk")]
    public async Task Without_key_updates_are_off_and_server_is_not_asked(string key)
    {
        var s = new Server { Info = Signed(Package("1.0.2"), _key) };
        using var u = New(s, key);
        Assert.False(u.Enabled);
        await Assert.ThrowsAsync<UpdateException>(() => u.CheckAsync());
        Assert.Equal(0, s.Calls);
    }

    [Fact]
    public void Only_p256_public_keys_are_read()
    {
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.Null(UpdatePackage.ReadKey(Public(p384)));
        Assert.NotNull(UpdatePackage.ReadKey(Public(_key)));
    }

    [Fact]
    public async Task Missing_package_or_server_does_not_break()
    {
        var s = new Server();
        using var u = New(s);
        Assert.Null(await u.CheckAsync());           // sunucuda paket yok
        s.Down = true;
        await Assert.ThrowsAsync<UpdateException>(() => u.CheckAsync());
        s.Down = false; s.Status = HttpStatusCode.Redirect;   // yönlendirme izlenmez
        await Assert.ThrowsAsync<UpdateException>(() => u.CheckAsync());
    }

    [Theory]
    [InlineData("1.0.1", true)]
    [InlineData("v1.0.1", false)]
    [InlineData("1.0", false)]
    [InlineData("1.0.1.1", false)]
    [InlineData("1.0.01", false)]
    [InlineData("1.0.1\n", false)]
    [InlineData(null, false)]
    public void Version_format_is_strict(string? text, bool ok) => Assert.Equal(ok, UpdatePackage.ParseVersion(text) is not null);

    [Fact]
    public void Transition_note_round_trips_and_shows_only_on_target_version()
    {
        var t = UpdateTransition.Parse(new UpdateTransition("0.1.0", "0.2.0", "Yeni okuma").ToJson());
        Assert.NotNull(t);
        Assert.Equal("0.1.0", t.From);
        Assert.Equal("Yeni okuma", t.Notes);
        Assert.True(t.ShouldShow("0.2.0"));
        Assert.False(t.ShouldShow("0.1.0"));
        Assert.False(t.ShouldShow("0.3.0"));
        Assert.Null(UpdateTransition.Parse("bozuk"));
        Assert.Null(UpdateTransition.Parse("""{"from":"0.1.0","to":"yeni"}"""));
        Assert.Null(UpdateTransition.Parse(""));
    }

    [Fact]
    public void Close_event_depends_on_the_program_folder()
    {
        Assert.Equal(InstallSignals.CloseEvent(@"C:\A\Alachemin"), InstallSignals.CloseEvent(@"c:\a\alachemin\"));
        Assert.NotEqual(InstallSignals.CloseEvent(@"C:\A\Alachemin"), InstallSignals.CloseEvent(@"C:\B\Alachemin"));
    }
}

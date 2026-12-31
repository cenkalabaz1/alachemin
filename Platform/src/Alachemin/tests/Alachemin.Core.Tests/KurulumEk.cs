using System.Net;
using System.Security.Cryptography;
using Alachemin.Core.Update;

namespace Alachemin.Core.Tests;

/// <summary>Güncelleme indirirken takılan ya da kopan bağlantı ve kilitli paket.</summary>
public sealed class KurulumEk : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "alachemin-ek-" + Guid.NewGuid().ToString("N"));
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256); // yalnız bu testin geçici anahtarı
    private static readonly byte[] Setup = RandomNumberGenerator.GetBytes(300_000);

    public void Dispose() { _key.Dispose(); if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    private sealed class Server(string info, Func<CancellationToken, Task<HttpResponseMessage>> file) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) =>
            r.RequestUri!.AbsolutePath == "/latest/download/pc.json" ? Task.FromResult(new HttpResponseMessage { Content = new StringContent(info) }) : file(ct);
    }

    /// <summary>Bir kısmını verir, sonra bağlantı sıfırlanır.</summary>
    private sealed class Resetting(byte[] data) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            Position > 100_000 ? throw new IOException("connection reset") : base.ReadAsync(buffer, ct);
    }

    private async Task<Updater> New(Func<CancellationToken, Task<HttpResponseMessage>> file)
    {
        var p = new UpdatePackage(new(1, 0, 2), UpdatePackage.FileName("1.0.2"), Setup.Length, Convert.ToHexStringLower(SHA256.HashData(Setup)), "2026-12-24", []);
        var u = new Updater(new HttpClient(new Server(p.ToJson(UpdatePackage.Sign(_key, p.Text())), file)), () => new Uri("https://ad.ornek.ts.net:49755/"),
            Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo()), "1.0.1", _folder) { Stall = TimeSpan.FromMilliseconds(300) };
        await u.CheckAsync();
        return u;
    }

    [Fact]
    public async Task Server_that_never_answers_does_not_hang_the_download()
    {
        using var u = await New(async ct => { await Task.Delay(Timeout.Infinite, ct); return new(); });
        var e = await Assert.ThrowsAsync<UpdateException>(() => u.DownloadAsync().WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Contains("yarıda kesildi", e.Message);
    }

    [Fact]
    public async Task Dropped_connection_is_not_reported_as_a_disk_error()
    {
        using var u = await New(_ => Task.FromResult(new HttpResponseMessage { Content = new StreamContent(new Resetting(Setup)) }));
        var e = await Assert.ThrowsAsync<UpdateException>(() => u.DownloadAsync());
        Assert.Contains("yarıda kesildi", e.Message);
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task Locked_package_is_kept_and_can_be_started_later()
    {
        using var u = await New(_ => Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(Setup) }));
        await u.DownloadAsync();
        using (File.Open(Path.Combine(_folder, "Alachemin-Kur-1.0.2.exe"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<UpdateException>(() => u.Launch(_ => Assert.Fail("başlamamalı")));
        var started = false;
        u.Launch(_ => started = true);
        Assert.True(started);
    }
}

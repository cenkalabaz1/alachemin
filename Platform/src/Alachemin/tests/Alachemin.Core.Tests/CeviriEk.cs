using System.Net;
using System.Security.Cryptography;
using Alachemin.Core.Models;
using Alachemin.Core.Settings;
using Alachemin.Core.Translation;

namespace Alachemin.Core.Tests;

/// <summary>Çeviri ve model indirme: gerçek kullanımda bulunan hataların testleri.</summary>
public class CeviriEk
{
    private sealed class Motor(string name, Func<TranslationRequest, CancellationToken, Task<string>> reply) : ITranslator
    {
        public string Name => name;
        public Task<string> TranslateAsync(TranslationRequest r, CancellationToken ct) => reply(r, ct);
    }

    private sealed class Sunucu(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => reply(r, ct);
    }

    private static HttpClient Yanit(HttpStatusCode code, string body) =>
        new(new Sunucu((_, _) => Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) })));

    // ---- oyun değişimi ----

    [Fact]
    public async Task OyunDegisinceSurenEskiIstek_YeniOyunaSizmaz()
    {
        var bekle = new TaskCompletionSource<string>();
        var calls = new List<TranslationRequest>();
        var motor = new Motor("deepl", (r, _) => { calls.Add(r); return calls.Count == 1 ? bekle.Task : Task.FromResult("yeni"); });
        var svc = new TranslationService(_ => motor) { PostEdit = false };
        svc.Configure(new AppSettings { GameName = "A" });
        var eski = svc.TranslateAsync(1, "Find the old gate", null, default);
        svc.Configure(new AppSettings { GameName = "B" });
        bekle.SetResult("eski");
        Assert.Equal("eski", (await eski).Text);

        var r = await svc.TranslateAsync(2, "Find the old gate", null, default);
        Assert.Equal("yeni", r.Text);
        Assert.Empty(calls[1].Context);
    }

    [Fact]
    public async Task ForgetAll_DiskiDeSiler_OyunDegisimiSilmez()
    {
        var folder = Path.Combine(Path.GetTempPath(), "alachemin-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var n = 0;
            var svc = new TranslationService(_ => new Motor("deepl", (_, _) => Task.FromResult("çeviri " + ++n))) { PostEdit = false, DiskCache = new(folder) };
            svc.Configure(new AppSettings { GameName = "A" });
            await svc.TranslateAsync(1, "Find the old gate", null, default);
            svc.ResetAll();
            Assert.True((await svc.TranslateAsync(2, "Find the old gate", null, default)).FromCache);
            svc.ForgetAll();
            Assert.Equal("çeviri 2", (await svc.TranslateAsync(3, "Find the old gate", null, default)).Text);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    // ---- sözlük ve Türkçe ekler ----

    [Theory]
    [InlineData("Vault'a git.", "Vault", "Kasa", "Kasa'ya git.")]
    [InlineData("Vault'un kapısı", "Vault", "Kasa", "Kasa'nın kapısı")]
    [InlineData("Vault'ta kal.", "Vault", "Kasa", "Kasa'da kal.")]
    [InlineData("Lotus’tan kaç.", "Lotus", "Nilüfer", "Nilüfer’den kaç.")]
    [InlineData("Watchtower'a git.", "Watchtower", "Muhafız Kulesi", "Muhafız Kulesi'ne git.")]
    [InlineData("Raider'ları durdur.", "Raider", "Yağmacı", "Yağmacı'ları durdur.")]
    [InlineData("Raider'lara dikkat.", "Raider", "Gezgin", "Gezgin'lere dikkat.")]
    [InlineData("Vault'la ilgili", "Vault", "Kasa", "Kasa'yla ilgili")]
    [InlineData("VAULT'A git.", "Vault", "Kasa", "Kasa'YA git.")]
    [InlineData("Vault's", "Vault", "Kasa", "Kasa's")]
    [InlineData("Vault açık.", "Vault", "$1 Kasa", "$1 Kasa açık.")]
    public void SozlukTerimi_EkiYeniSozcugeUyar(string text, string source, string target, string expected) =>
        Assert.Equal(expected, Glossary.Enforce(text, [new GlossaryTerm(source, target)]));

    [Fact]
    public void SozlukTerimi_TurkceWindowstaBuyukHarfliDeBulunur()
    {
        var old = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new("tr-TR");
            Assert.Equal("Görev bitti.", Glossary.Enforce("MISSION bitti.", [new GlossaryTerm("Mission", "Görev")]));
        }
        finally { Thread.CurrentThread.CurrentCulture = old; }
    }

    // ---- son düzeltme anlamı bozmasın ----

    [Theory]
    [InlineData("Ya ölürsen?", "What if you die?", "Ya ölürsen?")]
    [InlineData("Daha istersen?", "Want some more?", "Daha ister misin?")]
    [InlineData("Renee nerede?", "Where is Renee?", "Renee nerede?")]
    [InlineData("Her şey yolundaa.", "All good here.", "Her şey yolunda.")]
    public void SonDuzeltme(string text, string source, string expected) => Assert.Equal(expected, TurkishPostEdit.Apply(text, source));

    [Fact]
    public void KarsiligiSozu_GercekDiyalogdaCeviriyiAtmaz()
    {
        Assert.False(TranslationService.TranslatorCommentary("Bunun karşılığını ödeyeceksin.", "You will pay for this."));
        Assert.True(TranslationService.TranslatorCommentary("\"Bye\" sözünün karşılığı \"hoşça kal\"dır.", "Bye."));
    }

    // ---- dış hizmet hatası ----

    [Theory]
    [InlineData("{\"choices\":[]}")]
    [InlineData("[]")]
    [InlineData("{\"choices\":[{\"message\":{\"content\":5}}]}")]
    public async Task BeklenmedikYanit_YedekMotoraGecer(string body)
    {
        var svc = new TranslationService(_ => new OpenAiCompatibleTranslator(Yanit(HttpStatusCode.OK, body), "http://x/v1", "m", null))
        { Fallback = () => new Motor("offline:x", (_, _) => Task.FromResult("Yedek.")) };
        svc.Configure(new AppSettings());
        Assert.Equal("Yedek.", (await svc.TranslateAsync(1, "Open the big gate", null, default)).Text);
    }

    [Fact]
    public async Task GecersizAdres_AnlasilirHataVerir()
    {
        var svc = new TranslationService(_ => new OpenAiCompatibleTranslator(new HttpClient(), "localhost:11434/v1", "m", null));
        svc.Configure(new AppSettings());
        await Assert.ThrowsAsync<TranslationException>(() => svc.TranslateAsync(1, "Open the big gate", null, default));
    }

    [Fact]
    public async Task HataGovdesindeKesilenAnahtar_IletiyeDusmez()
    {
        var key = "sk-abcdefghijklmnopqrstuvwxyz";
        var t = new OpenAiCompatibleTranslator(Yanit(HttpStatusCode.Unauthorized, new string('x', 189) + " " + key), "http://x/v1", "m", key);
        var e = await Assert.ThrowsAsync<TranslationException>(() => t.TranslateAsync(new TranslationRequest { Text = "Hi" }, default));
        Assert.DoesNotContain("sk-a", e.Message);
    }

    [Fact]
    public void BekleyenMotor_AsilSebebiSoyler()
    {
        var guard = new EngineGuard();
        for (var i = 0; i < 2; i++) guard.Failure("deepl", new TranslationException("DeepL: kota doldu (HTTP 456)."));
        Assert.Contains("kota doldu", Assert.Throws<TranslationException>(() => guard.BeforeCall("deepl")).Message);
    }

    // ---- yerel motor ----

    [Fact]
    public async Task MotorKapanirken_SurenIsDurur_BellekSonraBirakilir()
    {
        var gate = new EngineGate();
        var calisiyor = false;
        var basladi = new TaskCompletionSource();
        var is1 = gate.RunAsync(async ct =>
        {
            calisiyor = true;
            basladi.SetResult();
            try { await Task.Delay(Timeout.Infinite, ct); return ""; }
            finally { calisiyor = false; }
        }, default);
        await basladi.Task;
        bool? birakirkenCalisiyordu = null;
        gate.Close(() => birakirkenCalisiyordu = calisiyor);
        Assert.False(birakirkenCalisiyordu);
        await Assert.ThrowsAsync<TranslationException>(() => is1);
        await Assert.ThrowsAsync<TranslationException>(() => gate.RunAsync(_ => Task.FromResult("x"), default));
    }

    [Fact]
    public async Task MotorYuklenirkenKapanirsa_YuklemeBitinceBirakilir()
    {
        var gate = new EngineGate();
        var yukleme = new TaskCompletionSource<string>(); // iptal dinlemeyen yükleme
        var is1 = gate.RunAsync(_ => yukleme.Task, default);
        var birakildi = new TaskCompletionSource();
        gate.Close(birakildi.SetResult);
        Assert.False(birakildi.Task.IsCompleted);
        yukleme.SetResult("tamam");
        await is1;
        await birakildi.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void EnIyiBelirtec_YasakliyiAtlar_BellekAyirmaz()
    {
        var scores = new float[60_000];
        scores[7] = 9; scores[42] = 5;
        var before = GC.GetAllocatedBytesForCurrentThread();
        var best = OfflineTranslator.Best(scores, 7);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        Assert.Equal(42, best);
    }

    // ---- model indirme ----

    private sealed class KopanAkis(byte[] data, bool asili) : MemoryStream(data)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var n = await base.ReadAsync(buffer, ct);
            if (n > 0) return n;
            if (asili) await Task.Delay(Timeout.Infinite, ct);
            throw new IOException("koptu");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndirmeKoparsa_KaldigiYerdenSurer(bool asili)
    {
        var data = RandomNumberGenerator.GetBytes(300_000);
        var spec = new ModelSpec("x", "x", "x", "https://x/", [new("m.bin", data.Length, HashKind.Sha256, Convert.ToHexString(SHA256.HashData(data)))]);
        var folder = Path.Combine(Path.GetTempPath(), "alachemin-test-" + Guid.NewGuid().ToString("N"));
        long? from = null;
        var http = new HttpClient(new Sunucu((r, _) =>
        {
            from = r.Headers.Range?.Ranges.Single().From;
            if (from is null) return Task.FromResult(new HttpResponseMessage { Content = new StreamContent(new KopanAkis(data[..200_000], asili)) });
            var rest = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(data[(int)from..]) };
            rest.Content.Headers.ContentRange = new(from.Value, data.Length - 1, data.Length);
            return Task.FromResult(rest);
        }));
        try
        {
            var d = new ModelDownloader(http, TimeSpan.FromMilliseconds(500));
            await Assert.ThrowsAnyAsync<IOException>(() => d.DownloadAsync(spec, folder, null, default));
            Assert.False(ModelDownloader.IsInstalled(folder, spec));
            Assert.Equal(200_000, ModelDownloader.BytesOnDisk(folder, spec));
            await d.DownloadAsync(spec, folder, null, default);
            Assert.Equal(200_000, from);
            Assert.True(ModelDownloader.IsInstalled(folder, spec));

            File.WriteAllBytes(Path.Combine(folder, "m.bin"), data[..10]); // sonradan bozulan dosya
            Assert.False(ModelDownloader.IsInstalled(folder, spec));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}

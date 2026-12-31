using Alachemin.Core.Settings;
using Alachemin.Core.Translation;

namespace Alachemin.Core.Tests;

/// <summary>WP-C: zaman aşımı/bekleme/429 bütçesi, yanıt makullüğü, kalıcı önbellek, anahtar maskeleme (spec §6.1, §6.4).</summary>
public class TranslationHardeningTests
{
    private sealed class Clock
    {
        public DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        public DateTimeOffset Read() => Now;
    }

    private sealed class ScriptedTranslator(string name, Func<TranslationRequest, string> reply) : ITranslator
    {
        public int Calls;
        public List<TranslationRequest> Requests { get; } = [];
        public string Name { get; } = name;
        public Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct)
        {
            Calls++;
            Requests.Add(request);
            return Task.FromResult(reply(request));
        }
    }

    private sealed class FailingTranslator(string name, Exception error) : ITranslator
    {
        public int Calls;
        public string Name { get; } = name;
        public Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct)
        {
            Calls++;
            throw error;
        }
    }

    private static TranslationService Service(ITranslator engine, ITranslator? fallback = null, EngineGuard? guard = null, string? game = null)
    {
        var svc = new TranslationService(_ => engine, guard) { PostEdit = false, Fallback = fallback is null ? null : () => fallback };
        svc.Configure(new AppSettings { GameName = game ?? "" });
        return svc;
    }

    private static string TempDir() => Path.Combine(Path.GetTempPath(), "alachemin-test-" + Guid.NewGuid().ToString("N"));

    // ---- T6: EngineGuard ----

    [Fact]
    public void Timeouts_FollowSpec()
    {
        Assert.Equal(TimeSpan.FromSeconds(4), EngineGuard.TimeoutFor("deepl"));
        Assert.Equal(TimeSpan.FromSeconds(5), EngineGuard.TimeoutFor("gemini:gemini-3.5-flash-lite"));
        Assert.Equal(TimeSpan.FromSeconds(5), EngineGuard.TimeoutFor("claude:claude-haiku-5-5"));
        Assert.True(EngineGuard.TimeoutFor("claude:claude-opus-5-5") > TimeSpan.FromSeconds(5));
        Assert.True(EngineGuard.TimeoutFor("llm:qwen2.5:7b") >= TimeSpan.FromSeconds(15));
        Assert.Null(EngineGuard.TimeoutFor("offline:opus-mt-en-tr"));
    }

    [Fact]
    public void Guard_BlocksAfterConsecutiveErrors_ThenReleases()
    {
        var clock = new Clock();
        var guard = new EngineGuard(clock.Read);
        guard.BeforeCall("deepl");
        guard.Failure("deepl", new TranslationException("x"));
        guard.BeforeCall("deepl");                       // tek hata: hâlâ açık
        guard.Failure("deepl", new TranslationException("x"));

        var ex = Assert.Throws<TranslationException>(() => guard.BeforeCall("deepl"));
        Assert.Contains("atlandı", ex.Message);
        guard.BeforeCall("claude:x");                    // başka motor etkilenmez

        clock.Now += TimeSpan.FromSeconds(16);           // DeepL beklemesi 15 sn
        guard.BeforeCall("deepl");
    }

    [Fact]
    public void Guard_SuccessResetsErrorCount()
    {
        var guard = new EngineGuard(new Clock().Read);
        guard.Failure("deepl", new TranslationException("x"));
        guard.Success("deepl");
        guard.Failure("deepl", new TranslationException("x"));
        guard.BeforeCall("deepl");                       // art arda sayılmadı
    }

    [Fact]
    public void Guard_CloudCooldownIsOneMinute_LocalIsFiveSeconds()
    {
        Assert.Equal(TimeSpan.FromMinutes(1), EngineGuard.CooldownFor("claude:claude-haiku-5-5"));
        Assert.Equal(TimeSpan.FromSeconds(5), EngineGuard.CooldownFor("llm:qwen"));
    }

    [Fact]
    public void Guard_RateLimit_RespectsRetryAfter()
    {
        var clock = new Clock();
        var guard = new EngineGuard(clock.Read);
        guard.BeforeCall("gemini:m");
        guard.Failure("gemini:m", new RateLimitException("429", TimeSpan.FromSeconds(30)));

        Assert.Throws<TranslationException>(() => guard.BeforeCall("gemini:m"));
        clock.Now += TimeSpan.FromSeconds(29);
        Assert.Throws<TranslationException>(() => guard.BeforeCall("gemini:m"));
        clock.Now += TimeSpan.FromSeconds(2);
        guard.BeforeCall("gemini:m");
    }

    [Fact]
    public void Guard_RateLimit_WithoutRetryAfter_BacksOffAndCaps()
    {
        var clock = new Clock();
        var guard = new EngineGuard(clock.Read);
        for (var i = 0; i < 10; i++)
        {
            clock.Now += TimeSpan.FromMinutes(5);
            guard.BeforeCall("llm:m");
            guard.Failure("llm:m", new RateLimitException("429"));
        }
        clock.Now += TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1);
        guard.BeforeCall("llm:m");                       // üst sınır 2 dk
    }

    [Fact]
    public void Guard_RateLimit_LearnsMinuteBudget()
    {
        var clock = new Clock();
        var guard = new EngineGuard(clock.Read);
        for (var i = 0; i < 4; i++) guard.BeforeCall("gemini:m");   // dakikada 4 istek
        guard.Failure("gemini:m", new RateLimitException("429", TimeSpan.FromSeconds(1)));
        clock.Now += TimeSpan.FromSeconds(2);
        // Bütçe 3'e indi: son dakikada 4 istek kayıtlı, yeni istek bütçeyi aşar.
        var ex = Assert.Throws<TranslationException>(() => guard.BeforeCall("gemini:m"));
        Assert.Contains("bütçe", ex.Message);
        clock.Now += TimeSpan.FromSeconds(61);
        guard.BeforeCall("gemini:m");
    }

    // ---- T7: ReplyCheck ----

    [Theory]
    [InlineData("Get out of here right now", "Get out of here right now", true)]
    [InlineData("Get out of here right now", "get out of here right now!", true)]
    [InlineData("Get out of here right now", "Hemen buradan defol", false)]
    [InlineData("Run away", "Run away", false)]                        // 3 sözcükten az
    [InlineData("Marcus Fenix Jr", "Marcus Fenix Jr", false)]          // ad satırı
    [InlineData("1234 5678 9012", "1234 5678 9012", false)]            // sayı satırı
    public void Echo_Detection(string source, string reply, bool echo) => Assert.Equal(echo, ReplyCheck.IsEcho(source, reply));

    [Fact]
    public void Empty_Detection()
    {
        Assert.True(ReplyCheck.IsEmpty(null));
        Assert.True(ReplyCheck.IsEmpty("  \n"));
        Assert.False(ReplyCheck.IsEmpty("x"));
    }

    [Fact]
    public async Task Service_EchoReply_FallsBackToOffline_AndIsNotCached()
    {
        var main = new ScriptedTranslator("deepl", r => r.Text);
        var offline = new ScriptedTranslator("offline:x", r => "TR:" + r.Text);
        var svc = Service(main, offline);

        var r1 = await svc.TranslateAsync(1, "Get out of here right now", null, default);
        Assert.Equal("TR:Get out of here right now", r1.Text);
        Assert.Equal("offline:x", r1.Engine);
        await svc.TranslateAsync(2, "Get out of here right now", null, default);
        Assert.Equal(2, main.Calls);                     // yedek sonucu önbelleğe girmedi
    }

    [Fact]
    public async Task Service_EmptyReply_FallsBack()
    {
        var main = new ScriptedTranslator("llm:m", _ => "   ");
        var offline = new ScriptedTranslator("offline:x", r => "TR:" + r.Text);
        var r = await Service(main, offline).TranslateAsync(1, "Hello there friend.", null, default);
        Assert.Equal("TR:Hello there friend.", r.Text);
    }

    [Fact]
    public async Task Service_EchoWithoutFallback_ShowsSource_NotCached()
    {
        var main = new ScriptedTranslator("deepl", r => r.Text);
        var svc = Service(main);
        var r = await svc.TranslateAsync(1, "Get out of here right now", null, default);
        Assert.Equal("Get out of here right now", r.Text);
        await svc.TranslateAsync(2, "Get out of here right now", null, default);
        Assert.Equal(2, main.Calls);
    }

    [Fact]
    public async Task Service_EmptyReplyWithoutFallback_Throws()
    {
        var svc = Service(new ScriptedTranslator("llm:m", _ => ""));
        await Assert.ThrowsAsync<TranslationException>(() => svc.TranslateAsync(1, "Hello there friend.", null, default));
    }

    [Fact]
    public async Task Service_NameLine_IsNotTreatedAsEcho()
    {
        var main = new ScriptedTranslator("deepl", r => r.Text);
        var offline = new ScriptedTranslator("offline:x", r => "TR:" + r.Text);
        var r = await Service(main, offline).TranslateAsync(1, "Marcus Fenix Jr", null, default);
        Assert.Equal("Marcus Fenix Jr", r.Text);
        Assert.Equal(0, offline.Calls);
    }

    [Fact]
    public async Task Service_IdiomHit_SkipsEngineAndEchoCheck()
    {
        var main = new ScriptedTranslator("deepl", r => r.Text);
        var svc = Service(main);
        var r = await svc.TranslateAsync(1, "Later!", null, default);
        Assert.Equal("kalıp", r.Engine);
        Assert.Equal(0, main.Calls);
    }

    [Fact]
    public async Task Service_EngineError_FallsBack_ButUnavailableEngineDoesNot()
    {
        var offline = new ScriptedTranslator("offline:x", r => "TR:" + r.Text);
        var failing = new FailingTranslator("deepl", new TranslationException("DeepL: sunucu hatası"));
        var r = await Service(failing, offline).TranslateAsync(1, "Hello there friend.", null, default);
        Assert.Equal("offline:x", r.Engine);

        var nokey = new UnavailableTranslator("deepl:nokey", "DeepL anahtarı girilmedi");
        var ex = await Assert.ThrowsAsync<TranslationException>(() => Service(nokey, offline).TranslateAsync(1, "Hello there friend.", null, default));
        Assert.Contains("anahtarı", ex.Message);
    }

    [Fact]
    public async Task Service_Cooldown_SkipsEngine_AfterConsecutiveErrors()
    {
        var clock = new Clock();
        var failing = new FailingTranslator("deepl", new TranslationException("DeepL: sunucu hatası"));
        var svc = Service(failing, guard: new EngineGuard(clock.Read));
        for (var i = 0; i < 2; i++)
            await Assert.ThrowsAsync<TranslationException>(() => svc.TranslateAsync(i, "Hello there friend.", null, default));
        var ex = await Assert.ThrowsAsync<TranslationException>(() => svc.TranslateAsync(9, "Hello there friend.", null, default));
        Assert.Contains("atlandı", ex.Message);
        Assert.Equal(2, failing.Calls);                  // üçüncüde motora gidilmedi
    }

    [Fact]
    public async Task Service_Timeout_BecomesTurkishError()
    {
        var slow = new SlowTranslator();
        var svc = Service(slow);
        var ex = await Assert.ThrowsAsync<TranslationException>(() => svc.TranslateAsync(1, "Hello there friend.", null, default));
        Assert.Contains("zaman aşımı", ex.Message);
    }

    private sealed class SlowTranslator : ITranslator
    {
        // Zaman aşımı iptali taklidi: çağıran iptal etmedi, motor iptal istisnası verir (gerçek bekleme yok).
        public string Name => "deepl";
        public async Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct)
        {
            await Task.Yield();
            throw new OperationCanceledException();
        }
    }

    // ---- T1: kalıcı önbellek ----

    [Fact]
    public async Task DiskCache_SurvivesNewService_AndSkipsEngine()
    {
        var dir = TempDir();
        try
        {
            var first = new ScriptedTranslator("deepl", r => "TR:" + r.Text);
            var a = Service(first, game: "Zelda");
            a.DiskCache = new TranslationDiskCache(dir);
            await a.TranslateAsync(1, "Hello there friend.", null, default);

            var second = new ScriptedTranslator("deepl", r => "YENİ:" + r.Text);
            var b = Service(second, game: "Zelda");
            b.DiskCache = new TranslationDiskCache(dir);
            var r = await b.TranslateAsync(1, "Hello there friend.", null, default);
            Assert.Equal("TR:Hello there friend.", r.Text);
            Assert.True(r.FromCache);
            Assert.Equal(0, second.Calls);

            // Başka oyun: disk önbelleği taşmaz.
            var third = new ScriptedTranslator("deepl", r => "OYUN2:" + r.Text);
            var c = Service(third, game: "Mario");
            c.DiskCache = new TranslationDiskCache(dir);
            Assert.Equal("OYUN2:Hello there friend.", (await c.TranslateAsync(1, "Hello there friend.", null, default)).Text);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void DiskCache_KeyDependsOnEngineGameAndGlossary()
    {
        var plain = new TranslationRequest { Text = "Hello there", GameName = "A" };
        var other = plain with { GameName = "B" };
        var withTerm = plain with { Glossary = [new GlossaryTerm("Hello", "Selam")] };
        var k = TranslationDiskCache.KeyOf("deepl", plain);
        Assert.NotEqual(k, TranslationDiskCache.KeyOf("deepl", other));
        Assert.NotEqual(k, TranslationDiskCache.KeyOf("deepl", withTerm));
        Assert.NotEqual(k, TranslationDiskCache.KeyOf("claude:x", plain));
        Assert.Equal(k, TranslationDiskCache.KeyOf("deepl", plain with { }));
    }

    [Fact]
    public void DiskCache_TrimsOldestOnLoad_AndIgnoresCorruptLines()
    {
        var dir = TempDir();
        try
        {
            var writer = new TranslationDiskCache(dir, 10);
            for (var i = 0; i < 25; i++) writer.Set("deepl", "k" + i, "v" + i);
            File.AppendAllText(Path.Combine(dir, "cache-deepl.jsonl"), "{bozuk satır\n");

            var reader = new TranslationDiskCache(dir, 10);
            Assert.False(reader.TryGet("deepl", "k0", out _));       // en eski atıldı
            Assert.False(reader.TryGet("deepl", "k14", out _));
            Assert.True(reader.TryGet("deepl", "k15", out var v));
            Assert.Equal("v15", v);
            Assert.True(reader.TryGet("deepl", "k24", out _));
            Assert.Equal(10, File.ReadAllLines(Path.Combine(dir, "cache-deepl.jsonl")).Length);   // dosya sıkıştırıldı
            Assert.False(reader.TryGet("claude:x", "k24", out _));    // motor başına ayrı dosya
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void DiskCache_LastWriteWins_AndClearRemovesFiles()
    {
        var dir = TempDir();
        try
        {
            var c = new TranslationDiskCache(dir);
            c.Set("e", "k", "eski");
            c.Set("e", "k", "yeni");
            Assert.True(new TranslationDiskCache(dir).TryGet("e", "k", out var v));
            Assert.Equal("yeni", v);
            c.Clear();
            Assert.False(new TranslationDiskCache(dir).TryGet("e", "k", out _));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    // ---- T4: ön çeviri ----

    [Fact]
    public async Task Prefetch_FillsCache_WithoutTouchingContext()
    {
        var fake = new ScriptedTranslator("deepl", r => "TR:" + r.Text);
        var svc = Service(fake);
        Assert.True(await svc.PrefetchAsync("Hello there friend.", null, default));
        Assert.False(await svc.PrefetchAsync("Hello there friend.", null, default));   // zaten önbellekte
        Assert.Equal(1, fake.Calls);

        var r = await svc.TranslateAsync(1, "Hello there friend.", null, default);
        Assert.True(r.FromCache);
        await svc.TranslateAsync(2, "Another line here.", null, default);
        Assert.Single(fake.Requests.Last().Context);   // bağlamda yalnız gerçekten gösterilen satır
    }

    [Fact]
    public async Task Prefetch_DoesNotCacheFallbackOrFailures()
    {
        var offline = new ScriptedTranslator("offline:x", r => "TR:" + r.Text);
        var failing = new FailingTranslator("deepl", new TranslationException("x"));
        var svc = Service(failing, offline);
        Assert.False(await svc.PrefetchAsync("Hello there friend.", null, default));
        Assert.Equal(0, offline.Calls);                  // ön çeviri yedek motoru yormaz
    }

    // ---- T8: maskeleme ----

    [Theory]
    [InlineData("istek https://x/api?k=abc123secret&z=1", "abc123secret")]
    [InlineData("GET /v1?key=AbCdEf123456&x=2", "AbCdEf123456")]
    [InlineData("Incorrect API key provided: sk-proj-AbCdEf1234567890", "AbCdEf1234567890")]
    [InlineData("Authorization: Bearer eyJhbGciOi.payload.sig", "eyJhbGciOi")]
    [InlineData("x-api-key: sk-ant-api03-xyzxyzxyzxyz", "xyzxyzxyzxyz")]
    [InlineData("x-goog-api-key=AIzaSyA1234567890abcdefghijk", "AIzaSyA1234567890abcdefghijk")]
    [InlineData("DeepL-Auth-Key 3f2a9c1e-1111-2222-3333-444455556666:fx", "3f2a9c1e")]
    [InlineData("{\"api_key\": \"supersecretvalue\"}", "supersecretvalue")]
    public void Mask_RemovesKeyLikeValues(string input, string secret)
    {
        var masked = SecretMasker.Mask(input);
        Assert.DoesNotContain(secret, masked);
        Assert.Contains("***", masked);
    }

    [Fact]
    public void Mask_LeavesOrdinaryTextAlone()
    {
        const string text = "Çeviri hatası: DeepL: sunucu hatası (HTTP 500).";
        Assert.Equal(text, SecretMasker.Mask(text));
        Assert.Equal("", SecretMasker.Mask(null));
    }

    [Fact]
    public void Mask_KnownSecretsAreRemovedAnywhere()
    {
        SecretMasker.AddKnown("tamamen-ozel-deger-42");
        Assert.DoesNotContain("tamamen-ozel-deger-42", SecretMasker.Mask("hata: tamamen-ozel-deger-42 geçersiz"));
    }
}


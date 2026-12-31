using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Alachemin.Core.Settings;
using Alachemin.Core.Translation;

namespace Alachemin.Core.Tests;

public class TranslationTests
{
    private sealed class FakeTranslator(string name = "fake") : ITranslator
    {
        public List<TranslationRequest> Requests { get; } = [];
        public string Name { get; } = name;
        public Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult("TR:" + request.Text);
        }
    }

    private sealed class FakeHandler(string reply, HttpStatusCode code = HttpStatusCode.OK) : HttpMessageHandler
    {
        public HttpRequestMessage? Last { get; private set; }
        public string? Body { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Last = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(code) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public void ContextWindow_KeepsLastThree_AndReplacesRevisedLine()
    {
        var w = new ContextWindow(3);
        for (var i = 1; i <= 4; i++) w.Add(i, new ContextPair($"s{i}", $"t{i}", null));
        Assert.Equal(["s2", "s3", "s4"], w.Snapshot().Select(p => p.Source));
        w.Add(4, new ContextPair("s4 longer", "t4b", null));
        Assert.Equal("s4 longer", w.Snapshot()[^1].Source);
        Assert.Equal(3, w.Snapshot().Count);
    }

    [Fact]
    public void Cache_EvictsLeastRecentlyUsed()
    {
        var c = new TranslationCache(2);
        c.Set("a", "1"); c.Set("b", "2");
        Assert.True(c.TryGet("a", out _));
        c.Set("c", "3");
        Assert.False(c.TryGet("b", out _));
        Assert.True(c.TryGet("a", out _));
    }

    [Theory]
    [InlineData("\"Köprü yıkıldı!\"", null, "Köprü yıkıldı!")]
    [InlineData("Çeviri: Hadi gidelim.", null, "Hadi gidelim.")]
    [InlineData("MARCUS: Eğil!", "MARCUS", "Eğil!")]
    [InlineData("<think>hmm</think>\nTamam.", null, "Tamam.")]
    [InlineData("Birinci satır\nikinci satır\n\nAçıklama: bla", null, "Birinci satır ikinci satır")]
    public void CleanReply(string reply, string? speaker, string expected) =>
        Assert.Equal(expected, PromptBuilder.CleanReply(reply, speaker));

    [Fact]
    public void Prompt_ContainsContextGlossaryAndGame()
    {
        var r = new TranslationRequest
        {
            Text = "Get down!",
            Speaker = "MARCUS",
            GameName = "Test Game",
            Context = [new ContextPair("Watch out.", "Dikkat et.", "ANYA")],
            Glossary = [new GlossaryTerm("Lancer", "")],
        };
        var user = PromptBuilder.User(r);
        Assert.Contains("Game: Test Game", user);
        Assert.Contains("ANYA: Watch out. => Dikkat et.", user);
        Assert.Contains("Lancer => Lancer (keep as is)", user);
        Assert.EndsWith("Get down!", user);
        Assert.Contains("Turkish", PromptBuilder.System(r));
    }

    [Fact]
    public async Task Service_UsesCache_AndPassesContext()
    {
        var fake = new FakeTranslator();
        var svc = new TranslationService(_ => fake);
        svc.Configure(new AppSettings());

        var a = await svc.TranslateAsync(1, "Hello there.", null, default);
        Assert.False(a.FromCache);
        var b = await svc.TranslateAsync(2, "General Kenobi!", null, default);
        Assert.Single(fake.Requests[1].Context);
        var again = await svc.TranslateAsync(3, "hello there", null, default);
        Assert.True(again.FromCache);
        Assert.Equal(2, fake.Requests.Count);
        Assert.Equal("TR:General Kenobi!", b.Text);
    }

    [Fact]
    public async Task Service_ResetsEverything_WhenGameChanges()
    {
        var fake = new FakeTranslator();
        var svc = new TranslationService(_ => fake);
        svc.Configure(new AppSettings { GameName = "A" });
        await svc.TranslateAsync(1, "Hello.", null, default);
        svc.Configure(new AppSettings { GameName = "B" });
        await svc.TranslateAsync(2, "Hello.", null, default);
        Assert.Equal(2, fake.Requests.Count);       // önbellek temizlendi
        Assert.Empty(fake.Requests[1].Context);     // bağlam temizlendi
        Assert.Equal("B", fake.Requests[1].GameName);
    }

    [Fact]
    public async Task DeepL_FreeKey_UsesFreeHost_AndSendsContext()
    {
        var h = new FakeHandler("""{"translations":[{"text":"Merhaba."}]}""");
        var t = new DeepLTranslator(new HttpClient(h), "abc:fx");
        var result = await t.TranslateAsync(new TranslationRequest
        {
            Text = "Hello.",
            Context = [new ContextPair("Hi.", "Selam.", null)],
        }, default);
        Assert.Equal("Merhaba.", result);
        Assert.Equal("api-free.deepl.com", h.Last!.RequestUri!.Host);
        Assert.Equal("DeepL-Auth-Key", h.Last.Headers.Authorization!.Scheme);
        var body = JsonNode.Parse(h.Body!)!;
        Assert.Equal("TR", body["target_lang"]!.GetValue<string>());
        Assert.Equal("Hi.", body["context"]!.GetValue<string>());
    }

    [Fact]
    public async Task OpenAiCompatible_PostsChat_WithoutKeyForLocal()
    {
        var h = new FakeHandler("""{"choices":[{"message":{"content":"\"Eğil!\""}}]}""");
        var t = new OpenAiCompatibleTranslator(new HttpClient(h), "http://127.0.0.1:11434/v1/", "qwen", null);
        Assert.Equal("Eğil!", await t.TranslateAsync(new TranslationRequest { Text = "Get down!" }, default));
        Assert.Equal("http://127.0.0.1:11434/v1/chat/completions", h.Last!.RequestUri!.ToString());
        Assert.Null(h.Last.Headers.Authorization);
        Assert.Equal(0, JsonNode.Parse(h.Body!)!["temperature"]!.GetValue<int>());
    }

    [Fact]
    public async Task Gemini_ReadsParts_AndSendsKeyHeader()
    {
        var h = new FakeHandler("""{"candidates":[{"content":{"parts":[{"text":"Tamam."}]}}]}""");
        var t = new GeminiTranslator(new HttpClient(h), "gemini-2.5-flash", "k");
        Assert.Equal("Tamam.", await t.TranslateAsync(new TranslationRequest { Text = "Okay." }, default));
        Assert.True(h.Last!.Headers.Contains("x-goog-api-key"));
        Assert.DoesNotContain("k", h.Last.RequestUri!.Query);
    }

    [Fact]
    public async Task HttpError_BecomesReadableMessage()
    {
        var h = new FakeHandler("""{"message":"bad key"}""", HttpStatusCode.Forbidden);
        var t = new DeepLTranslator(new HttpClient(h), "x");
        var e = await Assert.ThrowsAsync<TranslationException>(() => t.TranslateAsync(new TranslationRequest { Text = "a" }, default));
        Assert.Contains("anahtar geçersiz", e.Message);
    }

    [Fact]
    public void Factory_MissingKey_GivesUnavailableEngine()
    {
        var engine = TranslatorFactory.Create(new AppSettings { Translator = TranslatorKind.Claude }, new MemorySecrets(), new HttpClient());
        var u = Assert.IsType<UnavailableTranslator>(engine);
        Assert.Contains("Claude anahtarı", u.Reason);
    }

    private sealed class MemorySecrets : ISecretStore
    {
        private readonly Dictionary<string, string> _d = new();
        public string? Get(string name) => _d.GetValueOrDefault(name);
        public void Set(string name, string? value) { if (value is null) _d.Remove(name); else _d[name] = value; }
        public bool Has(string name) => _d.ContainsKey(name);
    }
}

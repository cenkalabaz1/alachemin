using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Alachemin.Core.Settings;
using Alachemin.Core.Translation;

namespace Alachemin.Core.Tests;

public class GlossaryTests
{
    private static readonly Glossary G = new([
        new GlossaryTerm("Lotus", "Nilüfer"),
        new GlossaryTerm("Black Lotus", "Kara Nilüfer"),
        new GlossaryTerm("Kestrel", ""),
    ]);

    [Fact]
    public void Find_LongestFirst_WordBoundaries_CaseInsensitive()
    {
        var found = G.Find("The black lotus took Kestrel's ship. Lotusland is far.");
        Assert.Equal(["Black Lotus", "Kestrel"], found.Select(t => t.Source));
    }

    [Fact]
    public void Protect_Restore_RoundTrip()
    {
        var (text, slots) = G.Protect("Kestrel found the Lotus & left.");
        Assert.Equal("<x id=\"0\">Kestrel</x> found the <x id=\"1\">Nilüfer</x> &amp; left.", text);
        var back = Glossary.Restore("<x id=\"0\">Kestrel</x> <x id=\"1\">Nilüfer</x>'ü buldu &amp; gitti.", slots);
        Assert.Equal("Kestrel Nilüfer'ü buldu & gitti.", back);
    }

    [Fact]
    public void Enforce_ReplacesUntranslatedSourceTerm()
    {
        var used = G.Find("Find the Lotus.");
        Assert.Equal("Nilüfer'i bul.", Glossary.Enforce("Lotus'u bul.", used));
        Assert.Equal("Nilüfer'i bul.", Glossary.Enforce("Nilüfer'i bul.", used)); // zaten uyuyorsa dokunma
    }

    [Fact]
    public void Slug_IsFileSafe()
    {
        Assert.Equal("ghost-of-the-isle-ii", Glossary.SlugOf("Ghost of the Isle: II"));
        Assert.Equal("genel", Glossary.SlugOf("  ::  "));
        Assert.Equal("kilic-ve-ates", Glossary.SlugOf("Kılıç ve Ateş"));
    }

    [Fact]
    public void SaveLoad_RoundTrip_AndCorruptFileIgnored()
    {
        var dir = Path.Combine(Path.GetTempPath(), "alachemin-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(dir, "g.json");
            G.Save(path, "Oyun");
            Assert.Equal(3, Glossary.Load(path).Terms.Count);
            File.WriteAllText(path, "{bozuk");
            Assert.Empty(Glossary.Load(path).Terms);
            Assert.True(File.Exists(path + ".bad"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("  köprü   yıkıldı , koş !", "The bridge is out, run!", "Köprü yıkıldı, koş!")]
    [InlineData("iyi misin.", "Are you okay?", "İyi misin?")]
    [InlineData("dur,bekle!", "Wait!", "Dur, bekle!")]
    [InlineData("Saat 10.30, değil mi...", "It's 10.30, right?", "Saat 10.30, değil mi...")]
    [InlineData("\"Gidelim", "Let's go", "Gidelim")]
    [InlineData("3,5 metre.", "3.5 meters.", "3,5 metre.")]
    public void TurkishPostEdit_Rules(string input, string source, string expected) =>
        Assert.Equal(expected, TurkishPostEdit.Apply(input, source));

    private sealed class CaptureHandler(string reply) : HttpMessageHandler
    {
        public string? Body { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Body = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task DeepL_ProtectsTerms_WithXmlTags()
    {
        var h = new CaptureHandler("""{"translations":[{"text":"<x id=\"0\">Kestrel</x> geldi."}]}""");
        var t = new DeepLTranslator(new HttpClient(h), "k:fx");
        var result = await t.TranslateAsync(new TranslationRequest { Text = "Kestrel arrived.", Glossary = [new GlossaryTerm("Kestrel", "")] }, default);
        Assert.Equal("Kestrel geldi.", result);
        var body = JsonNode.Parse(h.Body!)!;
        Assert.Equal("xml", body["tag_handling"]!.GetValue<string>());
        Assert.Contains("<x id=\"0\">Kestrel</x>", body["text"]![0]!.GetValue<string>());
    }

    [Fact]
    public async Task Service_SendsOnlyMatchingTerms_AndPostEdits()
    {
        TranslationRequest? seen = null;
        var engine = new LambdaTranslator(r => { seen = r; return "lotus'u bul."; });
        var svc = new TranslationService(_ => engine);
        svc.Configure(new AppSettings());
        svc.SetGlossary(G);
        var r = await svc.TranslateAsync(1, "Find the Lotus.", null, default);
        Assert.Equal(["Lotus"], seen!.Glossary.Select(g => g.Source));
        Assert.Equal("Nilüfer'i bul.", r.Text);
    }

    private sealed class LambdaTranslator(Func<TranslationRequest, string> f) : ITranslator
    {
        public string Name => "lambda";
        public Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct) => Task.FromResult(f(request));
    }
}

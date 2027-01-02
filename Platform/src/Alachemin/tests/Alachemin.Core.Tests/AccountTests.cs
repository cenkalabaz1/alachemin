using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Alachemin.Core.Account;
using Alachemin.Core.Settings;
using Xunit;

namespace Alachemin.Core.Tests;

/// <summary>Hesap: yalnız kişiselleştirme gider; motor/model ayarları hesaba yazılmaz ve hesaptan ezilmez (06.12.2026).</summary>
public class AccountTests
{
    [Fact]
    public void Own_server_comes_only_from_the_tailscale_card()
    {
        Assert.Equal("https://alachemin.ag1.ts.net/", AccountClient.OwnServer([("Intel Wi-Fi", "kotu.ts.net"), ("Tailscale Tunnel", "Ag1.ts.net")])?.ToString());
        foreach (var k in new[] { ("Intel Wi-Fi", "kotu.ts.net"), ("Tailscale Tunnel", ""), ("Tailscale Tunnel", "ev.local") }) Assert.Null(AccountClient.OwnServer([k]));
    }

    [Fact]
    public void Extract_keeps_only_personalisation()
    {
        var s = new AppSettings
        {
            UiTheme = "light", GameName = "GTA 6", Translator = TranslatorKind.Claude, ClaudeModel = "x", LlmBaseUrl = "http://h:1/v1",
            ExtraInstruction = "gizli talimat", ServerPort = 50000, UpdateCheckOnStart = false, AccountServer = "http://127.0.0.1:5105",
        }.WithProfileSaved("GTA 6");
        var p = PersonalSettings.Extract(s);

        Assert.Equal("light", (string)p["uiTheme"]!);
        Assert.Equal("GTA 6", (string)p["gameName"]!);
        Assert.NotNull(p["profiles"]);
        Assert.NotNull(p["style"]);
        foreach (var engine in new[] { "translator", "offlineModel", "llmBaseUrl", "llmModel", "claudeModel", "geminiModel", "speed",
                                       "offlineThreads", "extraInstruction", "informalAddress", "serverLan", "serverPort",
                                       "updateCheckOnStart", "streamWindow", "accountServer", "outputs", "overlayScreen", "schemaVersion" })
            Assert.False(p.ContainsKey(engine), engine + " hesaba gitmemeli");
        Assert.All(p.Select(kv => kv.Key), k => Assert.Contains(k, PersonalSettings.Keys));
    }

    [Fact]
    public void Apply_overrides_personalisation_but_not_engine()
    {
        var local = new AppSettings { UiTheme = "dark", Translator = TranslatorKind.DeepL, LlmModel = "yerel", OverlayScale = 100 };
        var remote = new JsonObject
        {
            ["uiTheme"] = "light", ["overlayScale"] = 150,
            ["translator"] = "Claude", ["llmModel"] = "hesaptan",   // listede değil: yok sayılır
            ["shortcuts"] = new JsonObject { ["toggle"] = "Ctrl+Alt+Y" },
        };
        var merged = PersonalSettings.Apply(local, remote);

        Assert.Equal("light", merged.UiTheme);
        Assert.Equal(150, merged.OverlayScale);
        Assert.Equal(TranslatorKind.DeepL, merged.Translator);
        Assert.Equal("yerel", merged.LlmModel);
    }

    [Fact]
    public void Apply_ignores_broken_fields_and_sanitizes()
    {
        var local = new AppSettings { UiTheme = "light", OverlayScale = 120 };
        var remote = new JsonObject { ["placement"] = new JsonArray(1, 2), ["overlayScale"] = 9999, ["uiTheme"] = "pembe" };
        var merged = PersonalSettings.Apply(local, remote);

        Assert.Equal(local.Placement, merged.Placement);   // okunamayan alan: yerel kalır
        Assert.Equal(200, merged.OverlayScale);            // sınıra çekilir
        Assert.Equal("dark", merged.UiTheme);              // geçersiz tema varsayılana döner
    }

    [Fact]
    public void Round_trip_is_stable()
    {
        var s = new AppSettings { UiAccent = "mint", GameName = "Elden Ring" }.WithProfileSaved("Elden Ring");
        var once = PersonalSettings.Extract(s);
        var twice = PersonalSettings.Extract(PersonalSettings.Apply(new AppSettings(), once));
        Assert.True(PersonalSettings.SameAs(once, twice));
    }

    [Theory]
    [InlineData(null, "http://127.0.0.1:49755/")]
    [InlineData("http://127.0.0.1:5105", "http://127.0.0.1:5105/")]   // önceki sürümle kaydedilmiş adres
    [InlineData("http://192.168.1.5:5105", "http://192.168.1.5:5105/")]
    [InlineData("https://hesap.example/", "https://hesap.example/")]
    [InlineData("ftp://x", null)]
    [InlineData("http://x/yol", null)]
    public void Server_address_is_validated(string? text, string? expected) =>
        Assert.Equal(expected, AccountClient.ParseServer(text)?.ToString());

    [Theory]
    [InlineData("", "http://127.0.0.1:49755/")]
    [InlineData("http://localhost:49755/", "http://127.0.0.1:49755/")]
    [InlineData("https://ev.ornek-ag.ts.net", "https://ev.ornek-ag.ts.net/")]
    [InlineData(" https://ev.ornek-ag.ts.net:49755/ ", "https://ev.ornek-ag.ts.net:49755/")]
    [InlineData("https://ev.ornek-ag.ts.net:65535", "https://ev.ornek-ag.ts.net:65535/")]
    [InlineData("https://ev.ornek-ag.ts.net:0", null)]
    [InlineData("https://ev.ornek-ag.ts.net:65536", null)]
    [InlineData("http://ev.ornek-ag.ts.net:49755", null)]
    [InlineData("http://192.168.1.5:49755", null)]
    [InlineData("http://localhost:49740", null)]
    [InlineData("https://ev.ornek-ag.ts.net.kotu.com", null)]
    [InlineData("https://ali@ev.ornek-ag.ts.net", null)]
    [InlineData("https://ev.ornek-ag.ts.net/yol", null)]
    [InlineData("https://.ts.net", null)]
    public void New_server_address_is_strict(string text, string? expected) =>
        Assert.Equal(expected, AccountClient.ParseNewServer(text)?.ToString());

    [Fact]
    public async Task Ping_accepts_only_the_account_server_and_never_throws()
    {
        Assert.False(await new AccountClient(new HttpClient(new FakeHandler()), AccountClient.DefaultServer).PingAsync());   // yanıt var ama başka program
        Assert.False(await new AccountClient(new HttpClient(new FakeHandler { NextStatus = HttpStatusCode.BadGateway }), AccountClient.DefaultServer).PingAsync());
        Assert.True(await new AccountClient(new HttpClient(new FakeHandler { App = "alachemin-hesap" }), AccountClient.DefaultServer).PingAsync());
    }

    [Fact]
    public async Task Client_keeps_session_cookie_and_sends_guard_header()
    {
        var handler = new FakeHandler();
        var client = new AccountClient(new HttpClient(handler), AccountClient.DefaultServer);

        await client.LoginAsync("ali", "parola-parola");
        Assert.Equal("abc%2Bdef", client.Session);
        Assert.True((bool)handler.LastBody!["remember"]!);

        await client.PutSettingsAsync(new JsonObject { ["uiTheme"] = "light" }, "PC");
        Assert.Equal("1", handler.LastGuard);
        Assert.Equal("alachemin_oturum=abc%2Bdef", handler.LastCookie);

        handler.NextStatus = HttpStatusCode.Unauthorized;
        var e = await Assert.ThrowsAsync<AccountException>(() => client.GetSettingsAsync());
        Assert.True(e.SessionEnded);
        Assert.Null(client.Session);
        Assert.Equal("Oturum gerekli.", e.Message);
    }

    [Fact]
    public async Task Login_reports_when_two_step_code_is_needed()
    {
        var handler = new FakeHandler { NextStatus = HttpStatusCode.BadRequest, Error = "{\"error\":\"Kod gerekli.\",\"kod\":true}" };
        var client = new AccountClient(new HttpClient(handler), AccountClient.DefaultServer);
        Assert.True((await Assert.ThrowsAsync<AccountException>(() => client.LoginAsync("ali", "parola-parola"))).NeedsCode);
        handler.Error = "{\"error\":\"Hatalı.\"}";
        Assert.False((await Assert.ThrowsAsync<AccountException>(() => client.LoginAsync("ali", "parola-parola", "123456"))).NeedsCode);
        Assert.Equal("123456", (string?)handler.LastBody!["code"]);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public HttpStatusCode NextStatus = HttpStatusCode.OK;
        public JsonNode? LastBody;
        public string App = "baska", Error = "{\"error\":\"Oturum gerekli.\"}";
        public string? LastGuard, LastCookie;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            LastGuard = req.Headers.TryGetValues("X-Alachem", out var g) ? g.Single() : null;
            LastCookie = req.Headers.TryGetValues("Cookie", out var c) ? c.Single() : null;
            LastBody = req.Content is null ? null : JsonNode.Parse(await req.Content.ReadAsStringAsync(ct));
            if (NextStatus != HttpStatusCode.OK)
                return new HttpResponseMessage(NextStatus) { Content = new StringContent(Error, Encoding.UTF8, "application/json") };
            var res = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"ok\":true,\"changed\":true,\"app\":\"" + App + "\"}", Encoding.UTF8, "application/json") };
            if (req.RequestUri!.AbsolutePath == "/api/hesap/giris")
                res.Headers.Add("Set-Cookie", "alachemin_oturum=abc%2Bdef; max-age=2592000; path=/; samesite=strict; httponly");
            return res;
        }
    }
}

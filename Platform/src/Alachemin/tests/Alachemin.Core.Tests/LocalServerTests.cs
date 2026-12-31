using System.Net;
using System.Text;
using Alachemin.Core.Output;
using Alachemin.Core.Pipeline;

namespace Alachemin.Core.Tests;

public class LocalServerTests : IAsyncLifetime
{
    private const string Key = "test-key-123";
    private LocalServer _server = null!;
    private HttpClient _http = null!;

    public Task InitializeAsync()
    {
        var files = new Dictionary<string, StaticFile>
        {
            ["/obs"] = new("text/html; charset=utf-8", Encoding.UTF8.GetBytes("<html>obs</html>")),
        };
        _server = new LocalServer(Key, 0, files);
        _server.Start();
        _http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_server.Port}/"), Timeout = TimeSpan.FromSeconds(5) };
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _server.DisposeAsync();
    }

    [Fact]
    public async Task State_WithoutKey_Is401()
    {
        var r = await _http.GetAsync("state");
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.GetAsync("state?k=wrong")).StatusCode);
    }

    [Fact]
    public async Task State_WithKey_ReturnsJson()
    {
        _server.Publish(new SubtitleState(5, SubtitleStatus.Ready, "Hi.", null, "Selam.", null, "fake", 3, false));
        var body = await _http.GetStringAsync($"state?k={Key}");
        Assert.Contains("\"target\":\"Selam.\"", body);
        Assert.Contains("\"status\":\"Ready\"", body);
    }

    [Fact]
    public async Task BearerHeader_IsAccepted()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "state");
        req.Headers.Authorization = new("Bearer", Key);
        Assert.Equal(HttpStatusCode.OK, (await _http.SendAsync(req)).StatusCode);
    }

    [Fact]
    public async Task StaticPage_NoKeyNeeded_HasCsp()
    {
        var r = await _http.GetAsync("obs");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("default-src 'self'", r.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("nope")).StatusCode);
    }

    [Fact]
    public async Task ForeignHost_IsRejected()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"state?k={Key}");
        req.Headers.Host = "evil.example";
        Assert.Equal((HttpStatusCode)421, (await _http.SendAsync(req)).StatusCode);
    }

    [Fact]
    public async Task Post_IsRejected()
    {
        var r = await _http.PostAsync($"state?k={Key}", new StringContent("x"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, r.StatusCode);
    }

    [Fact]
    public async Task Events_SendCurrentStateThenUpdates()
    {
        _server.Publish(new SubtitleState(1, SubtitleStatus.Ready, "A.", null, "İlk.", null, "fake", 1, false));
        using var response = await _http.GetAsync($"events?k={Key}", HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType!.MediaType);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());

        async Task<string> NextData()
        {
            while (true)
            {
                var line = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
                if (line is null) throw new EndOfStreamException();
                if (line.StartsWith("data: ")) return line[6..];
            }
        }

        Assert.Contains("İlk.", await NextData());
        for (var i = 0; i < 50 && _server.ClientCount == 0; i++) await Task.Delay(20);
        _server.Publish(new SubtitleState(2, SubtitleStatus.Ready, "B.", "MARCUS", "İkinci.", null, "fake", 1, false));
        var second = await NextData();
        Assert.Contains("İkinci.", second);
        Assert.Contains("MARCUS", second);
    }

    [Fact]
    public void NewAccessKey_IsUrlSafeAndRandom()
    {
        var a = LocalServer.NewAccessKey();
        Assert.Equal(43, a.Length);
        Assert.DoesNotContain('+', a);
        Assert.DoesNotContain('/', a);
        Assert.NotEqual(a, LocalServer.NewAccessKey());
    }
}

public class LocalServerLanTests
{
    private static Dictionary<string, StaticFile> Files() => new() { ["/tv"] = new("text/html", "tv"u8.ToArray()) };

    [Fact]
    public async Task TvKey_AndIpHost_Accepted_DomainRejected()
    {
        await using var server = new LocalServer(["long-obs-key", "TVKEY23456"], 0, Files(), loopbackOnly: false, bindAddress: IPAddress.Loopback);
        server.Start();
        using var http = new HttpClient();
        var url = $"http://127.0.0.1:{server.Port}/state?k=TVKEY23456";
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(url)).StatusCode);

        using var byIp = new HttpRequestMessage(HttpMethod.Get, url);
        byIp.Headers.Host = $"192.168.1.20:{server.Port}";
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(byIp)).StatusCode);

        using var byName = new HttpRequestMessage(HttpMethod.Get, url);
        byName.Headers.Host = "attacker.example";
        Assert.Equal((HttpStatusCode)421, (await http.SendAsync(byName)).StatusCode);
    }

    [Fact]
    public async Task LoopbackOnly_RejectsIpHost()
    {
        await using var server = new LocalServer("k", 0, Files());
        server.Start();
        using var http = new HttpClient();
        using var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{server.Port}/state?k=k");
        req.Headers.Host = "192.168.1.20";
        Assert.Equal((HttpStatusCode)421, (await http.SendAsync(req)).StatusCode);
    }

    [Fact]
    public async Task TooManyWrongKeys_Gives429()
    {
        await using var server = new LocalServer("right", 0, Files());
        server.Start();
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}/") };
        for (var i = 0; i < 20; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync($"state?k=wrong{i}")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await http.GetAsync("state?k=wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await http.GetAsync("state?k=right")).StatusCode); // kilit sürerken doğru anahtar da bekler
    }

    [Fact]
    public void TvKey_Format()
    {
        var k = LocalServer.NewTvKey();
        Assert.Equal(10, k.Length);
        Assert.DoesNotContain(k, c => "01OIL".Contains(c));
    }
}

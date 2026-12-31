using System.Text.Json;
using Alachemin.Core.Geometry;
using Alachemin.Core.Settings;

namespace Alachemin.Core.Tests;

public class NormRectTests
{
    [Fact]
    public void Normalized_FlipsAndClamps()
    {
        var r = new NormRect(1.2, 0.9, -0.1, 0.1).Normalized();
        Assert.Equal(new NormRect(0, 0.1, 1, 0.9), r);
    }

    [Fact]
    public void Normalized_GrowsTinyAreaToMinimum()
    {
        var r = new NormRect(0.5, 0.5, 0.51, 0.5).Normalized();
        Assert.True(r.Width >= NormRect.MinSpan - 1e-9);
        Assert.True(r.Height >= NormRect.MinSpan - 1e-9);
        Assert.InRange(r.Left, 0, 1);
    }

    [Fact]
    public void ToPixels_StaysInsideFrame()
    {
        var p = NormRect.Full.ToPixels(1920, 1080);
        Assert.Equal(new PixelRect(0, 0, 1920, 1080), p);
        var band = NormRect.SubtitleBand.ToPixels(1280, 720);
        Assert.True(band.X + band.Width <= 1280 && band.Y + band.Height <= 720);
    }
}

public class SettingsTests
{
    [Fact]
    public void Store_RoundTrips_And_Sanitizes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "alachemin-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JsonSettingsStore(Path.Combine(dir, "settings.json"));
            var s = new AppSettings
            {
                Translator = TranslatorKind.DeepL,
                ExtraInstruction = new string('x', 1500),
                Outputs = OutputTargets.Overlay | OutputTargets.Tv,
            };
            store.Save(s);
            var loaded = store.Load();
            Assert.Equal(TranslatorKind.DeepL, loaded.Translator);
            Assert.Equal(AppSettings.MaxExtraInstruction, loaded.ExtraInstruction.Length);
            Assert.Equal(OutputTargets.Overlay | OutputTargets.Tv, loaded.Outputs);
            Assert.Contains("\"DeepL\"", File.ReadAllText(store.Path)); // enum metin olarak yazılır
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Store_CorruptFile_FallsBackToDefaults_AndKeepsCopy()
    {
        var dir = Path.Combine(Path.GetTempPath(), "alachemin-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, "{ bozuk");
            var loaded = new JsonSettingsStore(path).Load();
            Assert.Equal(new AppSettings().Translator, loaded.Translator);
            Assert.True(File.Exists(path + ".bad"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void SecretNames_OnlyUserKeysEditable()
    {
        Assert.True(SecretNames.IsUserEditable(SecretNames.DeepLKey));
        Assert.False(SecretNames.IsUserEditable(SecretNames.ServerAccessKey));
    }

    [Fact]
    public void Settings_SerializeWithoutSecrets()
    {
        var json = JsonSerializer.Serialize(new AppSettings(), AppSettings.JsonOptions);
        Assert.DoesNotContain("key", json, StringComparison.OrdinalIgnoreCase);
    }
}

public class UiEditsTests
{
    [Fact]
    public void Stale_copy_from_the_screen_changes_only_form_fields()
    {
        // TV yayını kapatıldı; ekranda hâlâ açık olduğu eski kopya var ve kullanıcı oyun adını kaydediyor.
        var now = new AppSettings { Outputs = OutputTargets.Overlay, ServerLan = false, GameName = "Eski", LlmModel = "kalsin" };
        var stale = JsonSerializer.SerializeToNode(new AppSettings { Outputs = OutputTargets.Overlay | OutputTargets.Tv, ServerLan = true, Dubbing = true }, AppSettings.JsonOptions)!.AsObject();
        stale["gameName"] = "Yeni";
        stale.Remove("llmModel");

        var saved = now.WithUiEdits(stale);

        Assert.Equal("Yeni", saved.GameName);
        Assert.Equal("kalsin", saved.LlmModel); // gelmeyen alan değişmez
        Assert.Equal(OutputTargets.Overlay, saved.Outputs);
        Assert.False(saved.ServerLan);
        Assert.False(saved.Dubbing);
    }

    [Fact]
    public void Every_form_field_is_accepted()
    {
        var edits = new System.Text.Json.Nodes.JsonObject
        {
            ["llmBaseUrl"] = "http://127.0.0.1:1234/v1", ["llmModel"] = "m", ["extraInstruction"] = "t", ["gameName"] = "g",
            ["claudeModel"] = "c", ["geminiModel"] = "x", ["autoGame"] = false,
        };
        var s = new AppSettings { AutoGame = true }.WithUiEdits(edits);
        Assert.Equal(("http://127.0.0.1:1234/v1", "m", "t", "g", "c", "x", false), (s.LlmBaseUrl, s.LlmModel, s.ExtraInstruction, s.GameName, s.ClaudeModel, s.GeminiModel, s.AutoGame));
    }

    [Fact]
    public void Error_messages_are_turkish_and_hide_system_text()
    {
        Assert.Equal("Önce pencere seç.", Alachemin.Core.Support.UiError.Message(new InvalidOperationException("Önce pencere seç.")));
        Exception[] system = [new UnauthorizedAccessException("Access to the path 'x' is denied."), new IOException("disk full"), new HttpRequestException("refused"),
            new TaskCanceledException("A task was canceled."), new JsonException("bad token"), new NullReferenceException("Object reference"), new ObjectDisposedException("x")];
        foreach (var e in system)
        {
            var text = Alachemin.Core.Support.UiError.Message(e);
            Assert.NotEmpty(text);
            Assert.DoesNotContain(e.Message, text);
        }
    }

    [Fact]
    public async Task Closed_account_server_answers_quietly()
    {
        // Boş bir kapı: dinleyen yok, bağlantı reddedilir. Işık gri kalır, hata fırlamaz.
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var http = new HttpClient();
        Assert.False(await new Alachemin.Core.Account.AccountClient(http, new Uri($"http://127.0.0.1:{port}")).PingAsync());
    }
}

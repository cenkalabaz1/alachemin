using System.Net.Sockets;
using Alachemin.Core.Output;
using Alachemin.Core.Pipeline;
using Alachemin.Core.Settings;

namespace Alachemin.App;

/// <summary>OBS tarayıcı kaynağı için yerel sunucunun yaşam döngüsü ve erişim anahtarı.</summary>
public sealed class ObsOutput(AppServices services) : IAsyncDisposable
{
    private LocalServer? _server;
    private Action<SubtitleState>? _publish;
    private SubtitleState _last = SubtitleState.Empty;

    public bool Running => _server is not null;
    public string? LastError { get; private set; }

    /// <summary>Erişim anahtarı (yoksa üretilir ve DPAPI'de saklanır). Arayüze yalnız OBS adresinin içinde gider.</summary>
    private string AccessKey()
    {
        var key = services.Secrets.Get(SecretNames.ServerAccessKey);
        if (!string.IsNullOrEmpty(key)) return key;
        key = LocalServer.NewAccessKey();
        services.Secrets.Set(SecretNames.ServerAccessKey, key);
        return key;
    }

    /// <summary>TV anahtarı (yoksa üretilir).</summary>
    private string TvKey()
    {
        var key = services.Secrets.Get(SecretNames.ServerTvKey);
        if (!string.IsNullOrEmpty(key)) return key;
        key = LocalServer.NewTvKey();
        services.Secrets.Set(SecretNames.ServerTvKey, key);
        return key;
    }

    /// <summary>Bu bilgisayarın yerel ağ adresleri (özel IPv4 aralıkları, çalışan bağdaştırıcılar).</summary>
    public static IReadOnlyList<string> LanAddresses() =>
        System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up
                        && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && IsPrivate(a))
            .Select(a => a.ToString())
            .Distinct()
            .ToArray();

    private static bool IsPrivate(System.Net.IPAddress a)
    {
        var b = a.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }

    public IReadOnlyList<string> TvUrls => LanAddresses()
        .Select(ip => $"http://{ip}:{services.Settings.ServerPort}/tv?k={TvKey()}").ToArray();

    public string Url => $"http://127.0.0.1:{services.Settings.ServerPort}/obs?k={AccessKey()}";

    public void Start()
    {
        if (_server is not null) return;
        var files = LoadFiles();
        var lan = services.Settings.ServerLan;
        // TV anahtarı yalnız yerel ağ açıkken geçerlidir.
        var keys = lan ? new[] { AccessKey(), TvKey() } : new[] { AccessKey() };
        var server = new LocalServer(keys, services.Settings.ServerPort, files, loopbackOnly: !lan);
        try
        {
            server.Start();
        }
        catch (SocketException e)
        {
            LastError = $"{services.Settings.ServerPort} portu kullanılamıyor ({e.SocketErrorCode}). Başka bir port seç.";
            Log.Warn("OBS sunucusu açılamadı: " + e.Message);
            throw new InvalidOperationException(LastError);
        }
        LastError = null;
        _server = server;
        _last = services.SessionRunning ? services.Session.Current : SubtitleState.Empty;
        _publish = s => { _last = s; server.Publish(Colored(s)); };
        server.PublishStyle(StylePayload());
        services.DisplaySubtitle += _publish;
        server.Publish(Colored(_last));
        Log.Info($"Yerel sunucu açıldı: {(lan ? "yerel ağ" : "127.0.0.1")}:{server.Port}");
    }

    /// <summary>Konuşmacı rengi açıksa durumun konuşmacısına sabit rengi ekler (OBS/TV sayfası bunu kullanır).</summary>
    private SubtitleState Colored(SubtitleState s) =>
        services.Settings.Style.SpeakerColors && !string.IsNullOrWhiteSpace(s.Speaker)
            ? s with { SpeakerColor = SpeakerPalette.ColorFor(s.Speaker) }
            : s;

    private object StylePayload() => new { style = services.Settings.Style, scale = services.Settings.OverlayScale };

    /// <summary>Görünüm ayarı değişti: bağlı OBS/TV sayfalarına yeni görünüm ve mevcut altyazı yeniden gider.</summary>
    public void StyleChanged()
    {
        if (_server is not { } server) return;
        server.PublishStyle(StylePayload());
        server.Publish(Colored(_last));
    }

    public async Task StopAsync()
    {
        if (_server is null) return;
        if (_publish is not null) services.DisplaySubtitle -= _publish;
        var server = _server;
        _server = null;
        await server.DisposeAsync().ConfigureAwait(false);
        Log.Info("OBS sunucusu kapandı");
    }

    /// <summary>Anahtarı yeniler: eski adresle bağlı OBS kaynakları kopar, yeni adres kopyalanmalı.</summary>
    public async Task RotateKeyAsync()
    {
        services.Secrets.Set(SecretNames.ServerAccessKey, LocalServer.NewAccessKey());
        if (Running) { await StopAsync(); Start(); }
    }

    /// <summary>TV anahtarını yeniler (eski TV adresleri çalışmaz).</summary>
    public async Task RotateTvKeyAsync()
    {
        services.Secrets.Set(SecretNames.ServerTvKey, LocalServer.NewTvKey());
        if (Running) { await StopAsync(); Start(); }
    }

    /// <summary>Sunucu ayarı değişti (yerel ağ/port): açıksa yeniden kurulur.</summary>
    public async Task RestartAsync()
    {
        await StopAsync();
        if (services.Settings.Outputs.HasFlag(OutputTargets.Obs) || services.Settings.Outputs.HasFlag(OutputTargets.Tv)) Start();
    }

    public object TvInfo() => new
    {
        on = services.Settings.Outputs.HasFlag(OutputTargets.Tv) && services.Settings.ServerLan,
        running = Running && services.Settings.ServerLan,
        urls = services.Settings.ServerLan ? TvUrls : [],
        key = services.Settings.ServerLan ? TvKey() : null,
        clients = _server?.ClientCount ?? 0,
        error = LastError,
    };

    public object Info() => new
    {
        on = services.Settings.Outputs.HasFlag(OutputTargets.Obs),
        running = Running,
        port = services.Settings.ServerPort,
        url = Url,
        clients = _server?.ClientCount ?? 0,
        error = LastError,
    };

    private static Dictionary<string, StaticFile> LoadFiles()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "ui", "obs");
        StaticFile Read(string name, string type) => new(type, File.ReadAllBytes(Path.Combine(dir, name)));
        return new Dictionary<string, StaticFile>
        {
            ["/obs"] = Read("obs.html", "text/html; charset=utf-8"),
            ["/obs.css"] = Read("obs.css", "text/css; charset=utf-8"),
            ["/obs.js"] = Read("obs.js", "text/javascript; charset=utf-8"),
            ["/tv"] = Read("tv.html", "text/html; charset=utf-8"),
            ["/tv.css"] = Read("tv.css", "text/css; charset=utf-8"),
        };
    }

    public ValueTask DisposeAsync() => new(StopAsync());
}

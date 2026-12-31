using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Alachemin.Core.Pipeline;
using Alachemin.Core.Settings;

namespace Alachemin.Core.Output;

/// <summary>Sunucunun anahtarsız verdiği durağan dosya (sayfa, betik, stil). Veri içermez.</summary>
public sealed record StaticFile(string ContentType, byte[] Body);

/// <summary>
/// OBS tarayıcı kaynağı (ve ileride TV uygulaması) için küçük HTTP sunucusu. HTTP.sys yerine doğrudan TCP:
/// yönetici izni ya da URL ACL gerekmez.
/// Güvenlik:
/// - Veri uçları (<c>/events</c>, <c>/state</c>) erişim anahtarı ister (<c>?k=</c> ya da <c>Authorization: Bearer</c>),
///   karşılaştırma sabit zamanlıdır. Durağan dosyalar veri taşımaz.
/// - Yalnız GET. İstek satırı/başlıklar sınırlı (8 KB), yavaş istemci 10 sn'de kesilir.
/// - Yalnız yerel dinlerken Host başlığı 127.0.0.1/localhost olmalı (DNS rebinding'e karşı).
/// </summary>
public sealed class LocalServer : IAsyncDisposable
{
    private const int MaxHeaderBytes = 8192;
    private static readonly TimeSpan HeaderTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PingEvery = TimeSpan.FromSeconds(15);

    private readonly byte[][] _keys;
    private readonly Dictionary<IPAddress, (int Count, DateTime Since)> _failures = new();
    private const int MaxFailuresPerMinute = 20;
    private readonly IReadOnlyDictionary<string, StaticFile> _files;
    private readonly bool _loopbackOnly;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<SseClient> _clients = [];
    private readonly Lock _lock = new();
    private SubtitleState _state = SubtitleState.Empty;
    private string? _styleEvent; // son görünüm olayı (yeni bağlanan ekrana ilk gönderilir)
    private Task? _accept;

    public LocalServer(string accessKey, int port, IReadOnlyDictionary<string, StaticFile> files, bool loopbackOnly = true)
        : this([accessKey], port, files, loopbackOnly) { }

    /// <param name="accessKeys">Geçerli anahtarlar (örn. OBS anahtarı + TV anahtarı). Hiçbiri boş olamaz.</param>
    /// <param name="bindAddress">Dinlenecek adres; verilmezse yerelde 127.0.0.1, yerel ağda tüm arayüzler (testler 127.0.0.1 verir).</param>
    public LocalServer(IEnumerable<string> accessKeys, int port, IReadOnlyDictionary<string, StaticFile> files, bool loopbackOnly = true,
        IPAddress? bindAddress = null)
    {
        _keys = accessKeys.Select(k => string.IsNullOrEmpty(k)
            ? throw new ArgumentException("Erişim anahtarı boş olamaz.", nameof(accessKeys))
            : Encoding.UTF8.GetBytes(k)).ToArray();
        if (_keys.Length == 0) throw new ArgumentException("En az bir erişim anahtarı gerekli.", nameof(accessKeys));
        _files = files;
        _loopbackOnly = loopbackOnly;
        _listener = new TcpListener(bindAddress ?? (loopbackOnly ? IPAddress.Loopback : IPAddress.Any), port);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public int ClientCount { get { lock (_lock) return _clients.Count; } }

    /// <summary>Yeni rastgele erişim anahtarı (32 bayt, URL'de güvenli).</summary>
    public static string NewAccessKey() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>TV anahtarı: 10 karakter, karışmayan harf/rakamlar (0/O, 1/I/L yok). ~49 bit; hatalı deneme sınırıyla birlikte yeterli.</summary>
    public static string NewTvKey()
    {
        const string alphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";
        return string.Create(10, 0, (span, _) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        });
    }

    public void Start()
    {
        _listener.Start();
        // Havuzda çalışır: arayüz ipliğinde başlatılınca döngünün devamı o ipliğe bağlanıyor, çıkışta beklerken kilitleniyordu.
        _accept = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    /// <summary>Yeni altyazı durumunu bağlı tüm ekranlara iletir.</summary>
    public void Publish(SubtitleState state)
    {
        var payload = Encoding.UTF8.GetBytes($"event: subtitle\ndata: {Json(state)}\n\n");
        SseClient[] clients;
        // Durum ve alıcı listesi birlikte değişir: tam o anda bağlanan ekran satırı kaçırmaz.
        lock (_lock) { _state = state; clients = [.. _clients]; foreach (var c in clients) c.Send(payload); }
        foreach (var c in clients) c.CloseIfStalled();
    }

    /// <summary>Altyazı görünümünü (JSON ile serileştirilir) bağlı tüm ekranlara iletir; yeni bağlananlara da ilk iletilir.</summary>
    public void PublishStyle(object style)
    {
        var evt = $"event: style\ndata: {JsonSerializer.Serialize(style, WireJson)}\n\n";
        var payload = Encoding.UTF8.GetBytes(evt);
        SseClient[] clients;
        lock (_lock) { _styleEvent = evt; clients = [.. _clients]; foreach (var c in clients) c.Send(payload); }
        foreach (var c in clients) c.CloseIfStalled();
    }

    /// <summary>Tek satır JSON; Türkçe harfler kaçışsız, &lt; &gt; &amp; yine kaçışlı.</summary>
    private static readonly JsonSerializerOptions WireJson = new(AppSettings.JsonOptions)
    {
        WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All),
    };

    private static string Json(SubtitleState s) => JsonSerializer.Serialize(s, WireJson);

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(ct); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { continue; }
            _ = HandleAsync(client, ct);
        }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken ct)
    {
        client.NoDelay = true;
        var stream = client.GetStream();
        var keepOpen = false;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(HeaderTimeout);
            var request = await ReadRequestAsync(stream, timeout.Token);
            if (request is null) { await WriteAsync(stream, 400, "text/plain", "Bad request"u8.ToArray(), ct); return; }
            keepOpen = await RouteAsync(client, stream, request, ct);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // İstemci gitti ya da zaman aşımı: sessizce kapat.
        }
        finally
        {
            if (!keepOpen) client.Dispose();
        }
    }

    private sealed record Request(string Method, string Path, Dictionary<string, string> Query, Dictionary<string, string> Headers);

    private static async Task<Request?> ReadRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[MaxHeaderBytes];
        var read = 0;
        while (true)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), ct);
            if (n == 0) return null;
            read += n;
            var end = buffer.AsSpan(0, read).IndexOf("\r\n\r\n"u8);
            if (end >= 0) return Parse(Encoding.ASCII.GetString(buffer, 0, end));
            if (read == buffer.Length) return null; // başlık çok büyük
        }
    }

    private static Request? Parse(string head)
    {
        var lines = head.Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length != 3 || !first[2].StartsWith("HTTP/1.", StringComparison.Ordinal)) return null;
        var target = first[1];
        var q = target.IndexOf('?');
        var path = q < 0 ? target : target[..q];
        var query = new Dictionary<string, string>(StringComparer.Ordinal);
        if (q >= 0)
            foreach (var pair in target[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = pair.IndexOf('=');
                var k = Uri.UnescapeDataString(eq < 0 ? pair : pair[..eq]);
                query[k] = eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
            }
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        return new Request(first[0], path, query, headers);
    }

    /// <summary>
    /// DNS rebinding koruması: yerelde yalnız 127.0.0.1/localhost/[::1]; yerel ağda ayrıca IP adresi yazımı
    /// (TV tarayıcısı IP ile gelir). Alan adıyla gelen istek reddedilir.
    /// </summary>
    private bool HostAllowed(Request r)
    {
        if (!r.Headers.TryGetValue("Host", out var host)) return false;
        var name = host.StartsWith('[') ? host[..(host.IndexOf(']') + 1)] : host.Split(':')[0];
        if (name is "127.0.0.1" or "localhost" or "[::1]") return true;
        return !_loopbackOnly && IPAddress.TryParse(name.Trim('[', ']'), out _);
    }

    /// <summary>Aynı adresten dakikada 20'den fazla hatalı anahtar → 429 (kısa TV anahtarını tahmine karşı).</summary>
    private bool TooManyFailures(IPAddress? ip)
    {
        if (ip is null) return false;
        lock (_lock)
            return _failures.TryGetValue(ip, out var f) && DateTime.UtcNow - f.Since < TimeSpan.FromMinutes(1) && f.Count >= MaxFailuresPerMinute;
    }

    private void RecordFailure(IPAddress? ip)
    {
        if (ip is null) return;
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            _failures[ip] = _failures.TryGetValue(ip, out var f) && now - f.Since < TimeSpan.FromMinutes(1) ? (f.Count + 1, f.Since) : (1, now);
            if (_failures.Count > 1000) _failures.Clear();
        }
    }

    private bool Authorized(Request r)
    {
        string? given = r.Query.GetValueOrDefault("k");
        if (given is null && r.Headers.TryGetValue("Authorization", out var auth) && auth.StartsWith("Bearer ", StringComparison.Ordinal))
            given = auth[7..].Trim();
        if (given is null) return false;
        var bytes = Encoding.UTF8.GetBytes(given);
        var ok = false;
        foreach (var key in _keys) ok |= CryptographicOperations.FixedTimeEquals(bytes, key);
        return ok;
    }

    /// <returns>Bağlantı açık kalacaksa (SSE) true.</returns>
    private async Task<bool> RouteAsync(TcpClient client, NetworkStream stream, Request r, CancellationToken ct)
    {
        if (r.Method != "GET") { await WriteAsync(stream, 405, "text/plain", "Method not allowed"u8.ToArray(), ct); return false; }
        if (!HostAllowed(r)) { await WriteAsync(stream, 421, "text/plain", "Misdirected request"u8.ToArray(), ct); return false; }

        if (r.Path is "/events" or "/state")
        {
            var ip = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
            if (TooManyFailures(ip)) { await WriteAsync(stream, 429, "text/plain", "Çok fazla hatalı deneme; bir dakika bekle."u8.ToArray(), ct); return false; }
            if (!Authorized(r))
            {
                RecordFailure(ip);
                await WriteAsync(stream, 401, "text/plain", "Erişim anahtarı gerekli."u8.ToArray(), ct);
                return false;
            }
            if (r.Path == "/state")
            {
                await WriteAsync(stream, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(Json(_state)), ct);
                return false;
            }
            StartSse(client, stream, ct);
            return true;
        }

        var path = r.Path == "/" ? "/obs" : r.Path;
        if (_files.TryGetValue(path, out var file))
        {
            await WriteAsync(stream, 200, file.ContentType, file.Body, ct);
            return false;
        }
        await WriteAsync(stream, 404, "text/plain", "Not found"u8.ToArray(), ct);
        return false;
    }

    private void StartSse(TcpClient client, NetworkStream stream, CancellationToken ct)
    {
        var sse = new SseClient(client, stream, Remove);
        sse.Send(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream; charset=utf-8\r\nCache-Control: no-store\r\n" +
                                         "Connection: keep-alive\r\nX-Content-Type-Options: nosniff\r\n\r\n"));
        lock (_lock)
        {
            if (_styleEvent is { } styleEvt) sse.Send(Encoding.UTF8.GetBytes(styleEvt));
            // İlk olay: şu anki durum (sayfa yeniden yüklenince boş kalmasın).
            sse.Send(Encoding.UTF8.GetBytes($"retry: 2000\nevent: subtitle\ndata: {Json(_state)}\n\n"));
            _clients.Add(sse);
        }
        _ = sse.RunAsync(PingEvery, ct);
    }

    private void Remove(SseClient c)
    {
        lock (_lock) _clients.Remove(c);
    }

    private static async Task WriteAsync(NetworkStream stream, int code, string type, byte[] body, CancellationToken ct)
    {
        var reason = code switch { 200 => "OK", 400 => "Bad Request", 401 => "Unauthorized", 404 => "Not Found", 405 => "Method Not Allowed", 429 => "Too Many Requests", 421 => "Misdirected Request", _ => "Error" };
        var head = $"HTTP/1.1 {code} {reason}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\n" +
                   "X-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n" +
                   "Content-Security-Policy: default-src 'self'; style-src 'self'; script-src 'self'; connect-src 'self'\r\n" +
                   "Connection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
        await stream.WriteAsync(body, ct);
    }

    /// <summary>Bir ekranın akışı: olaylar sırayla tek döngüde yazılır. Okumayan (uyuyan, ağı kopan) ekran birikme yapmadan kapatılır.</summary>
    private sealed class SseClient(TcpClient client, NetworkStream stream, Action<SseClient> remove)
    {
        private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(10);
        private readonly Channel<byte[]> _queue = Channel.CreateBounded<byte[]>(64);
        private int _closed;
        private volatile bool _stalled;

        /// <summary>Beklemeden sıraya koyar.</summary>
        public void Send(byte[] payload) { if (!_queue.Writer.TryWrite(payload)) _stalled = true; }

        /// <summary>Sırası dolan ekranı kapatır; sayfa yeniden bağlanınca güncel durumu alır.</summary>
        public void CloseIfStalled() { if (_stalled) Close(); }

        public async Task RunAsync(TimeSpan every, CancellationToken ct)
        {
            try
            {
                var more = _queue.Reader.WaitToReadAsync(ct).AsTask();
                while (true)
                {
                    try { if (!await more.WaitAsync(every, ct)) break; }
                    catch (TimeoutException)
                    {
                        // Yorum satırı değil gerçek olay: sayfa sessizce kopmuş bağlantıyı bununla anlar (obs.js).
                        await WriteAsync("event: ping\ndata: 1\n\n"u8.ToArray(), ct);
                        continue;
                    }
                    while (_queue.Reader.TryRead(out var payload)) await WriteAsync(payload, ct);
                    more = _queue.Reader.WaitToReadAsync(ct).AsTask();
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException or OperationCanceledException or TimeoutException) { }
            Close();
        }

        private Task WriteAsync(byte[] payload, CancellationToken ct) => stream.WriteAsync(payload, ct).AsTask().WaitAsync(WriteTimeout, ct);

        public void Close()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0) return;
            _queue.Writer.TryComplete();
            remove(this);
            client.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();
        if (_accept is not null) { try { await _accept.ConfigureAwait(false); } catch (OperationCanceledException) { } }
        SseClient[] clients;
        lock (_lock) clients = [.. _clients];
        foreach (var c in clients) c.Close();
        _cts.Dispose();
    }
}

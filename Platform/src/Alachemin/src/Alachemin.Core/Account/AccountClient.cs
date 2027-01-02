using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Alachemin.Core.Account;

/// <summary>Hesap sunucusunun verdiği okunur hata (Türkçe ileti).</summary>
public sealed class AccountException(string message, HttpStatusCode? status = null) : InvalidOperationException(message)
{
    public HttpStatusCode? Status { get; } = status;
    /// <summary>Parola doğru, iki adımlı giriş kodu bekleniyor.</summary>
    public bool NeedsCode { get; init; }
    public bool SessionEnded => Status is HttpStatusCode.Unauthorized;
}

public sealed record AccountUser(long Id, string Username, string Name, bool Admin);

/// <summary>Hesaptaki kişiselleştirme: <see cref="Data"/> null ise hesapta henüz kayıt yok.</summary>
public sealed record AccountSettings(JsonObject? Data, string? Hash, string? Device, DateTimeOffset? Updated);

/// <summary>
/// Alachemin hesap sunucusu istemcisi (varsayılan http://localhost:49755). Oturum anahtarı çerezden okunur ve
/// çağıranın sır deposunda (DPAPI) saklanır; bu sınıf onu yalnız bellekte tutar. Her yazma isteği X-Alachem başlığı taşır.
/// </summary>
public sealed class AccountClient(HttpClient http, Uri server)
{
    public const string CookieName = "alachemin_oturum";
    public const string LegalVersion = "2027-01-02";
    public static readonly Uri DefaultServer = new("http://127.0.0.1:49755/");

    /// <summary>Kendi sunucumuz: bağlı Tailscale ağındaki "alachemin" servisi. Ağın adı koda yazılmaz, Tailscale kartından okunur; başka kartın söylediği ada güvenilmez. Yoksa null.</summary>
    public static Uri? OwnServer() => OwnServer(System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
        .Where(k => k.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up).Select(k => (k.Description, k.GetIPProperties().DnsSuffix)));
    public static Uri? OwnServer(IEnumerable<(string Card, string Suffix)> cards) =>
        cards.FirstOrDefault(c => c.Card.StartsWith("Tailscale", StringComparison.OrdinalIgnoreCase) && c.Suffix.EndsWith(".ts.net", StringComparison.OrdinalIgnoreCase)).Suffix is { } s
            ? ParseNewServer("https://alachemin." + s.ToLowerInvariant()) : null;

    public Uri Server { get; } = server;
    /// <summary>Oturum anahtarı (null = girişsiz).</summary>
    public string? Session
    {
        get;
        set { field = value; Settings.SecretMasker.AddKnown(value); }   // günlüğe düşerse maskelenir
    }

    /// <summary>Kullanıcının yazdığı yeni adres: http://localhost:49755 ya da https://ad.ağ.ts.net[:kapı]. Başkası null.</summary>
    public static Uri? ParseNewServer(string? text)
    {
        var t = (text ?? "").Trim().TrimEnd('/');
        if (t is "" or "http://localhost:49755" or "http://127.0.0.1:49755") return DefaultServer;
        return System.Text.RegularExpressions.Regex.IsMatch(t, @"^https://[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+\.ts\.net(:[1-9][0-9]{0,4})?\z")
            && Uri.TryCreate(t + "/", UriKind.Absolute, out var u) && u.Port <= 65535 ? u : null;
    }

    /// <summary>Kayıtlı adresi okur: http/https, yol yok. Önceki sürümle kaydedilmiş adres geçerli kalsın diye <see cref="ParseNewServer"/> kadar sıkı değildir.</summary>
    public static Uri? ParseServer(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return DefaultServer;
        return Uri.TryCreate(text.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") && u.AbsolutePath == "/"
            ? u : null;
    }

    /// <summary>Adreste gerçekten Alachemin hesap sunucusu yanıt veriyor mu.</summary>
    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        try { return (string?)(await SendAsync(HttpMethod.Get, "", null, ct) as JsonObject)?["app"] == "alachemin-hesap"; }
        catch (Exception e) when (e is AccountException or InvalidOperationException) { return false; }
    }

    /// <summary>Girişli kullanıcı; oturum yoksa ya da bittiyse null.</summary>
    public async Task<AccountUser?> MeAsync(CancellationToken ct = default)
    {
        var j = await SendAsync(HttpMethod.Get, "api/hesap/durum", null, ct);
        return j["me"] is JsonObject me
            ? new AccountUser((long)me["id"]!, (string?)me["username"] ?? "", (string?)me["name"] ?? "", (bool?)me["admin"] == true)
            : null;
    }

    /// <summary>Giriş; başarılıysa <see cref="Session"/> dolar. Sunucuda oturum hep 30 günlüktür; "hatırla" seçilmediyse çağıran
    /// anahtarı diske yazmaz ve uygulama kapanınca oturumu kapatır.</summary>
    public async Task LoginAsync(string username, string password, string? code = null, CancellationToken ct = default)
    {
        Session = null;
        await SendAsync(HttpMethod.Post, "api/hesap/giris", new { username, password, remember = true, code }, ct);
        if (Session is null) throw new AccountException("Sunucu oturum açmadı.");
    }

    /// <summary>Kayıt. Dönüş: "etkin" (hemen girişli) ya da "bekliyor" (onay bekler, girişsiz).</summary>
    public async Task<string> RegisterAsync(string username, string name, string password, string? email, bool consent, CancellationToken ct = default)
    {
        Session = null;
        var j = await SendAsync(HttpMethod.Post, "api/hesap/kayit",
            new { username, name, password, email = string.IsNullOrWhiteSpace(email) ? null : email.Trim(), consent = consent ? LegalVersion : null }, ct);
        var status = (string?)j["status"] ?? "";
        // Kayıtla açılan oturum kısa ömürlü bir çerezdir; masaüstü için hatırlanan (30 gün) oturum açılır.
        if (status == "etkin") await LoginAsync(username, password, null, ct);
        return status;
    }

    /// <summary>Şifremi unuttum: istek yöneticiye gider. Hesap olmasa da yanıt aynıdır.</summary>
    public Task RequestResetAsync(string username, CancellationToken ct = default) => ResetCallAsync("unuttum", new { username }, ct);

    /// <summary>Yöneticinin verdiği kodla yeni şifre koyar; oturum açmaz.</summary>
    public Task ResetPasswordAsync(string username, string code, string password, CancellationToken ct = default) => ResetCallAsync("yenile", new { username, code, password }, ct);

    private async Task ResetCallAsync(string action, object body, CancellationToken ct)
    {
        try { await SendAsync(HttpMethod.Post, "api/sifre/" + action, body, ct); }
        catch (AccountException e) when (e.Status is HttpStatusCode.NotFound) { throw new AccountException("Sunucunun güncellenmesi gerekiyor.", e.Status); }   // önceki sunucu sürümünde bu uç yok
    }

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        try { if (Session is not null) await SendAsync(HttpMethod.Post, "api/hesap/cikis", new { }, ct); }
        finally { Session = null; }
    }

    public Task ChangePasswordAsync(string current, string next, CancellationToken ct = default) => SendAsync(HttpMethod.Post, "api/hesap/parola", new { current, @new = next }, ct);
    /// <summary>Hesabın açık olduğu cihazlar: { list: [{ id, son_kullanim, ip, tarayici, bu }] }.</summary>
    public Task<JsonNode> SessionsAsync(CancellationToken ct = default) => AccountCallAsync(HttpMethod.Get, "api/hesap/oturumlar", null, ct);
    /// <summary>Bir oturumu, id boşsa bu bilgisayar dışındaki hepsini kapatır.</summary>
    public Task CloseSessionAsync(string id, CancellationToken ct = default) => AccountCallAsync(HttpMethod.Post, "api/hesap/oturumlar/kapat", new { id }, ct);
    /// <summary>İki adımlı giriş. Boş işlem durumu sorar: { kalan } (kapalıysa null); "baslat" → { secret, qr }, "ac" → { codes }, "kapat".</summary>
    public Task<JsonNode> TwoStepAsync(string action, string password, string code, CancellationToken ct = default) => action is "baslat" or "ac" or "kapat"
        ? AccountCallAsync(HttpMethod.Post, "api/hesap/iki-adim/" + action, new { password, code }, ct) : AccountCallAsync(HttpMethod.Get, "api/hesap/iki-adim", null, ct);
    /// <summary>Sunucudaki bütün kaydım.</summary>
    public Task<JsonNode> ExportAsync(CancellationToken ct = default) => AccountCallAsync(HttpMethod.Get, "api/hesap/verilerim", null, ct);
    private async Task<JsonNode> AccountCallAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        try { return await SendAsync(method, path, body, ct); }
        catch (AccountException e) when (e.Status is HttpStatusCode.NotFound) { throw new AccountException("Sunucunun güncellenmesi gerekiyor.", e.Status); }   // önceki sunucu sürümünde bu uçlar yok
    }

    /// <summary>Hesabı ve sunucudaki bütün verisini siler (parola onayıyla).</summary>
    public async Task CloseAccountAsync(string password, CancellationToken ct = default)
    {
        await SendAsync(HttpMethod.Post, "api/ayarlar/hesabi-kapat", new { password }, ct);
        Session = null;
    }

    public async Task<AccountSettings> GetSettingsAsync(CancellationToken ct = default)
    {
        var j = await SendAsync(HttpMethod.Get, "api/ayarlar", null, ct);
        DateTimeOffset? updated = DateTimeOffset.TryParse((string?)j["updated"], out var u) ? u : null;
        return new(j["data"] as JsonObject, (string?)j["hash"], (string?)j["device"], updated);
    }

    /// <summary>Kaydeder; dönüş: sunucudaki kayıt değişti mi.</summary>
    public async Task<bool> PutSettingsAsync(JsonObject data, string device, CancellationToken ct = default)
    {
        var j = await SendAsync(HttpMethod.Post, "api/ayarlar", new JsonObject { ["data"] = data.DeepClone(), ["device"] = device }, ct);
        return (bool?)j["changed"] == true;
    }

    public Task DeleteSettingsAsync(CancellationToken ct = default) => SendAsync(HttpMethod.Post, "api/ayarlar/sil", new { }, ct);

    /// <summary>Sunucudaki ortak kütüphane: { list: [{ id, name, game, version, terms, updated }] }.</summary>
    public Task<JsonNode> LibrariesAsync(CancellationToken ct = default) => AccountCallAsync(HttpMethod.Get, "api/kutuphane", null, ct);
    public Task<JsonNode> LibraryAsync(string id, CancellationToken ct = default) => AccountCallAsync(HttpMethod.Get, "api/kutuphane/" + Uri.EscapeDataString(id), null, ct);
    public Task PutLibraryAsync(JsonNode library, CancellationToken ct = default) => AccountCallAsync(HttpMethod.Post, "api/kutuphane", library, ct);
    public Task DeleteLibraryAsync(string id, CancellationToken ct = default) => AccountCallAsync(HttpMethod.Post, $"api/kutuphane/{Uri.EscapeDataString(id)}/sil", new { }, ct);

    private async Task<JsonNode> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct, TimeSpan? timeout = null)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout ?? TimeSpan.FromSeconds(20));
        using var req = new HttpRequestMessage(method, new Uri(Server, path));
        req.Headers.Add("X-Alachem", "1");
        req.Headers.TryAddWithoutValidation("User-Agent", "Alachemin (Windows; " + new string([.. Environment.MachineName.Where(char.IsAsciiLetterOrDigit)]) + ")");   // açık oturumlar listesinde cihazın adı
        if (Session is { Length: > 0 }) req.Headers.Add("Cookie", $"{CookieName}={Session}");
        if (body is HttpContent ready) req.Content = ready;
        else if (body is not null) req.Content = JsonContent.Create(body, options: Settings.AppSettings.JsonOptions);
        HttpResponseMessage res;
        try { res = await http.SendAsync(req, limit.Token); }
        catch (HttpRequestException) { throw new AccountException("Hesap sunucusuna ulaşılamadı. Sunucu açık mı?"); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new AccountException("Hesap sunucusu yanıt vermedi."); }
        using (res)
        {
            ReadSessionCookie(res);
            var text = await res.Content.ReadAsStringAsync(ct);
            JsonObject? j = null;
            try { j = text.Length > 0 ? JsonNode.Parse(text) as JsonObject : new JsonObject(); } catch (System.Text.Json.JsonException) { }
            if (!res.IsSuccessStatusCode)
            {
                if (res.StatusCode == HttpStatusCode.Unauthorized) Session = null;
                var msg = j?["error"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
                throw new AccountException(string.IsNullOrWhiteSpace(msg) ? $"Hesap sunucusu hata verdi ({(int)res.StatusCode})." : msg, res.StatusCode) { NeedsCode = j?["kod"] is JsonValue k && k.TryGetValue<bool>(out var b) && b };
            }
            // Otel/ağ giriş sayfası gibi JSON olmayan yanıt "oturum yok" ya da "hesap boş" sayılmaz: oturum silinir, hesap ezilirdi.
            return j ?? throw new AccountException("Hesap sunucusundan beklenmeyen yanıt geldi.");
        }
    }

    private void ReadSessionCookie(HttpResponseMessage res)
    {
        if (!res.Headers.TryGetValues("Set-Cookie", out var cookies)) return;
        foreach (var c in cookies)
        {
            var first = c.Split(';', 2)[0];
            var eq = first.IndexOf('=');
            if (eq <= 0 || first[..eq].Trim() != CookieName) continue;
            var value = first[(eq + 1)..].Trim();
            var expired = c.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase) || c.Contains("max-age=0", StringComparison.OrdinalIgnoreCase);
            Session = value.Length == 0 || expired ? null : value;   // çerezdeki biçimiyle saklanır, aynen geri gönderilir
        }
    }
}

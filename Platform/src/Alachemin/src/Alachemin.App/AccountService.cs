using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Alachemin.Core.Account;
using Alachemin.Core.Settings;

namespace Alachemin.App;

/// <summary>
/// İsteğe bağlı Alachemin hesabı: giriş/kayıt ve KİŞİSELLEŞTİRME eşitlemesi (<see cref="PersonalSettings.Keys"/>, oyun sözlükleri ve eklenen kütüphaneler).
/// Oturum anahtarı DPAPI sır deposunda; hesap özeti (ad, son eşitleme) veri klasöründe account.json'da (sır içermez).
/// Ayar kaydedildikten 3 sn sonra kişiselleştirme değiştiyse hesaba gönderilir. Girişte hesap ile bilgisayar farklıysa
/// kullanıcıya sorulur (hesaptan al / hesaba gönder); hesap boşsa bilgisayardaki gönderilir.
/// </summary>
public sealed class AccountService : IDisposable
{
    /// <param name="KeepSignedIn">"Bu bilgisayarda 30 gün hatırla" seçimi (null = işaretli). false ise oturum anahtarı diske yazılmaz:
    /// giriş yalnız uygulama açıkken geçerlidir, kapanınca sunucudaki oturum da kapatılır, sonraki açılışta parola istenir.</param>
    private sealed record Stored(string? Username, string? Name, bool Admin, DateTimeOffset? LastSync, string? ServerHash, string? LocalHash, string? Server, bool? KeepSignedIn = null);

    private bool KeepSignedIn => _state.KeepSignedIn != false;

    private readonly AppServices _app;
    private readonly string _file;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Timer _debounce;
    private AccountClient _client;
    private Stored _state;
    private bool _applying;
    private bool _choicePending;
    private bool _syncing;
    private string? _error;
    private bool? _online;
    private AccountSettings? _accountCopy;

    /// <summary>Durum değişti (arayüz yeniler).</summary>
    public event Action<object>? Changed;

    public AccountService(AppServices app, string file)
    {
        _app = app;
        _file = file;
        _state = Load(file);
        _client = NewClient();
        _client.Session = app.Secrets.Get(SecretNames.AccountSession);
        _debounce = new Timer(_ => _ = PushIfChangedAsync(), null, Timeout.Infinite, Timeout.Infinite);
        app.SettingsStore.Saved += OnSettingsSaved;
    }

    public bool LoggedIn => _client.Session is not null && _state.Username is not null;

    private AccountClient NewClient() =>
        new(AppServices.ServerHttp, (_app.Settings.AccountServer.Length > 0 ? AccountClient.ParseServer(_app.Settings.AccountServer) : _state.Server is { Length: > 0 } s ? AccountClient.ParseServer(s) : AccountClient.OwnServer()) ?? AccountClient.DefaultServer);

    /// <summary>Kullanılan sunucu. Adres ayarlanmamışsa ve önceki sürümle giriş yapılmışsa giriş yapılan sunucu kalır.</summary>
    public Uri Server => _client.Server;

    public object Status() => new
    {
        loggedIn = LoggedIn,
        user = LoggedIn ? new { username = _state.Username, name = _state.Name, admin = _state.Admin } : null,
        server = _client.Server.ToString().TrimEnd('/'),
        customServer = _client.Server != AccountClient.DefaultServer,
        online = _online,
        lastSync = _state.LastSync,
        device = Environment.MachineName,
        choicePending = _choicePending,
        accountDevice = _choicePending ? _accountCopy?.Device : null,
        accountUpdated = _choicePending ? _accountCopy?.Updated : null,
        syncing = _syncing,
        error = _error,
        legalVersion = AccountClient.LegalVersion,
        keepSignedIn = KeepSignedIn,
        synced = PersonalSettings.Synced,
        notSynced = PersonalSettings.NeverSynced,
    };

    /// <summary>Bağlantı ışığı: sunucu yanıt veriyor mu. Kapalıyken açıldıysa girişli hesap kendiliğinden yeniden eşitlenir.</summary>
    public async Task<object> PingAsync()
    {
        // Tailscale program açıldıktan sonra bağlandıysa kendi sunucumuz şimdi bulunur
        if (!LoggedIn && _client.Server == AccountClient.DefaultServer && NewClient() is var own && own.Server != _client.Server) _client = own;
        var client = _client;
        var online = await client.PingAsync();
        if (client != _client) return Status();
        var back = online && _online == false;
        _online = online;
        if (back && LoggedIn) { _error = null; await StartAsync(); }
        return Status();
    }

    /// <summary>Açılışta: kayıtlı oturum hâlâ geçerli mi, hesapta başka bilgisayardan değişiklik var mı.</summary>
    public async Task StartAsync()
    {
        if (_client.Session is null) return;
        try
        {
            var me = await _client.MeAsync();
            if (me is null) { EndSession("Oturumun süresi doldu; yeniden giriş yap."); return; }
            Remember(me);
            await ReconcileAsync(firstLogin: false);
        }
        catch (AccountException e) when (e.SessionEnded) { EndSession("Oturumun süresi doldu; yeniden giriş yap."); }
        catch (AccountException e) { _error = e.Message; _online = false; Log.Info($"Hesap: {e.Message}"); Raise(); }
    }

    public async Task<object> LoginAsync(string username, string password, bool keepSignedIn = true, string? code = null)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password)) throw new ArgumentException("Kullanıcı adı ve parola gerekli.");
        try { await _client.LoginAsync(username.Trim(), password, string.IsNullOrWhiteSpace(code) ? null : code.Trim()); }
        catch (AccountException e) when (e.NeedsCode) { return new { needCode = true, message = e.Message }; }
        await AfterLoginAsync(keepSignedIn);
        return Status();
    }

    public async Task<object> RegisterAsync(string username, string name, string password, string? email, bool consent)
    {
        if (!consent) throw new ArgumentException("Kayıt için kullanım koşullarını ve KVKK aydınlatma metnini onaylamalısın.");
        var status = await _client.RegisterAsync(username.Trim(), name.Trim(), password, email, consent);
        if (status == "etkin") { await AfterLoginAsync(keepSignedIn: true); return new { status, state = Status() }; }
        return new { status, state = Status() };
    }

    /// <summary>Şifremi unuttum: istek yöneticiye gider; kod ve şifre saklanmaz.</summary>
    public async Task<object> ForgotAsync(string username)
    {
        if (string.IsNullOrWhiteSpace(username)) throw new ArgumentException("Kullanıcı adı gerekli.");
        await _client.RequestResetAsync(username.Trim());
        return Status();
    }

    public async Task<object> ResetAsync(string username, string code, string password)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(code) || string.IsNullOrEmpty(password)) throw new ArgumentException("Kullanıcı adı, kod ve yeni şifre gerekli.");
        await _client.ResetPasswordAsync(username.Trim(), code.Trim(), password);
        return Status();
    }

    private async Task AfterLoginAsync(bool keepSignedIn)
    {
        // Hatırla seçilmediyse anahtar yalnız bellekte kalır (önceki kayıtlı anahtar da silinir).
        _app.Secrets.Set(SecretNames.AccountSession, keepSignedIn ? _client.Session : null);
        var me = await _client.MeAsync() ?? throw new AccountException("Giriş doğrulanamadı.");
        _error = null;
        Remember(me);
        Save(_state with { KeepSignedIn = keepSignedIn });
        Log.Info($"Hesap: {me.Username} olarak giriş yapıldı");
        await ReconcileAsync(firstLogin: true);
    }

    public async Task<object> LogoutAsync()
    {
        _debounce.Change(Timeout.Infinite, Timeout.Infinite);
        try { await _client.LogoutAsync(); }
        catch (AccountException e) { Log.Info($"Hesap çıkışı sunucuya iletilemedi: {e.Message}"); }
        EndSession(null);
        return Status();
    }

    /// <summary>Hesaptaki kişiselleştirmeyi bu bilgisayara uygular (motor ayarları değişmez).</summary>
    public async Task<object> PullAsync()
    {
        RequireLogin();
        var acc = await _client.GetSettingsAsync();
        if (acc.Data is null) throw new InvalidOperationException("Hesapta kayıtlı kişiselleştirme yok.");
        await ApplyFromAccountAsync(acc, removeMissing: false);   // buradaki sözlükler silinmez, hesaba eklenir
        return Status();
    }

    /// <summary>Bu bilgisayarın kişiselleştirmesini hesaba yazar (hesaptakinin üstüne).</summary>
    public async Task<object> PushAsync()
    {
        RequireLogin();
        await PushToAccountAsync();
        return Status();
    }

    /// <summary>Hesaptaki kişiselleştirmeyi siler (bilgisayardaki ayarlar kalır; otomatik gönderim de durmaz).</summary>
    public async Task<object> DeleteRemoteAsync()
    {
        RequireLogin();
        await _client.DeleteSettingsAsync();
        Save(_state with { ServerHash = null, LocalHash = null, LastSync = null });
        _choicePending = false;
        Log.Info("Hesap: hesaptaki kişiselleştirme silindi");
        Raise();
        return Status();
    }

    public async Task<object> ChangePasswordAsync(string current, string next)
    {
        RequireLogin();
        await _client.ChangePasswordAsync(current, next);
        Log.Info("Hesap: parola değişti");
        return Status();
    }
    public async Task<object> LibrariesAsync() { RequireLogin(); return await _client.LibrariesAsync(); }
    public async Task<string> LibraryAsync(string id) { RequireLogin(); return (await _client.LibraryAsync(id)).ToJsonString(); }
    public async Task<object> PutLibraryAsync(JsonNode library) { RequireLogin(); await _client.PutLibraryAsync(library); return await _client.LibrariesAsync(); }
    public async Task<object> DeleteLibraryAsync(string id) { RequireLogin(); await _client.DeleteLibraryAsync(id); return await _client.LibrariesAsync(); }
    public async Task<object> SessionsAsync() { RequireLogin(); return await _client.SessionsAsync(); }
    public async Task<object> CloseSessionAsync(string id) { RequireLogin(); await _client.CloseSessionAsync(id); return await _client.SessionsAsync(); }
    public async Task<object> TwoStepAsync(string action, string password, string code) { RequireLogin(); return await _client.TwoStepAsync(action, password, code); }
    public async Task<string> ExportAsync() { RequireLogin(); return (await _client.ExportAsync()).ToJsonString(new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }); }

    /// <summary>Hesabı ve sunucudaki bütün verisini siler (bilgisayardaki ayarlar kalır).</summary>
    public async Task<object> CloseAccountAsync(string password)
    {
        RequireLogin();
        if (string.IsNullOrEmpty(password)) throw new ArgumentException("Hesabı silmek için parolanı yaz.");
        _debounce.Change(Timeout.Infinite, Timeout.Infinite);
        await _client.CloseAccountAsync(password);
        Log.Info("Hesap: hesap silindi");
        EndSession(null);
        return Status();
    }

    /// <summary>Sunucu adresini değiştirir (boş = kendi sunucumuz). Oturum kapanır.</summary>
    public async Task<object> SetServerAsync(string? text)
    {
        if (!string.IsNullOrWhiteSpace(text) && AccountClient.ParseNewServer(text) is null)
            throw new ArgumentException("Adres http://localhost:49755 ya da https://ad.ağ.ts.net:49755 biçiminde olmalı.");
        if (LoggedIn) await LogoutAsync();
        Save(_state with { Server = null });
        _app.SaveSettings(_app.Settings with { AccountServer = text?.Trim().TrimEnd('/') ?? "" });
        _client = NewClient();
        _online = null;
        Raise();
        return Status();
    }

    // ------------------------------------------------------------------ eşitleme

    private async Task ReconcileAsync(bool firstLogin)
    {
        var acc = await _client.GetSettingsAsync();
        var local = Local();
        var localHash = Hash(local);
        switch (PersonalSettings.Next(acc.Data, local, acc.Hash != _state.ServerHash, localHash != _state.LocalHash, firstLogin))
        {
            case SyncStep.Same: Synced(acc.Hash, localHash); return;
            case SyncStep.Pull: await ApplyFromAccountAsync(acc, removeMissing: true); return;   // başka bilgisayarda değişmiş
            case SyncStep.Push: await PushToAccountAsync(); return;
        }
        // İkisi de farklı (ya da yeni giriş): kullanıcı seçsin.
        _accountCopy = acc;
        _choicePending = true;
        Raise();
    }

    /// <summary>Hesaba giden her şey: ayarların kişisel kısmı, oyun sözlükleri, eklenen kütüphaneler.</summary>
    private JsonObject Local()
    {
        var o = PersonalSettings.Extract(_app.Settings);
        o[PersonalFiles.Glossaries] = PersonalFiles.Read(Alachemin.Windows.AppPaths.Glossaries);
        o[PersonalFiles.Libraries] = PersonalFiles.Read(Alachemin.Windows.AppPaths.Libraries);
        return o;
    }

    private async Task ApplyFromAccountAsync(AccountSettings acc, bool removeMissing)
    {
        var extra = false;
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            _applying = true;
            try
            {
                extra = PersonalFiles.Write(Alachemin.Windows.AppPaths.Glossaries, acc.Data![PersonalFiles.Glossaries] as JsonObject, removeMissing)
                    | PersonalFiles.Write(Alachemin.Windows.AppPaths.Libraries, acc.Data[PersonalFiles.Libraries] as JsonObject, removeMissing);
                _app.LibrariesChanged();
                _app.ReplaceSettings(PersonalSettings.Apply(_app.Settings, acc.Data));
            }
            finally { _applying = false; }
        });
        Log.Info($"Hesap: kişiselleştirme hesaptan alındı ({acc.Device})");
        Synced(acc.Hash, Hash(Local()));
        if (extra) await PushToAccountAsync();
    }

    /// <summary>Sözlük ya da kütüphane dosyası değişti.</summary>
    public void FilesChanged() => OnSettingsSaved(_app.Settings);

    private void OnSettingsSaved(AppSettings _)
    {
        if (_applying || !LoggedIn || _choicePending) return;
        _debounce.Change(TimeSpan.FromSeconds(3), Timeout.InfiniteTimeSpan);
    }

    private async Task PushIfChangedAsync()
    {
        if (!LoggedIn || _choicePending) return;
        if (Hash(Local()) == _state.LocalHash) return;
        // Göndermeden önce hesaba bakılır: bu uygulama açıkken başka bilgisayarda yapılan değişiklik ezilmesin.
        try { await ReconcileAsync(firstLogin: false); }
        catch (AccountException e) when (e.SessionEnded) { EndSession("Oturumun süresi doldu; yeniden giriş yap."); }
        catch (AccountException e) { _error = e.Message; if (e.Status is null) _online = false; /* sunucu dönünce PingAsync yeniden eşitler */ Log.Info($"Hesap eşitlemesi: {e.Message}"); Raise(); }
        catch (Exception e) { Log.Warn($"Hesap eşitlemesi başarısız: {e.Message}"); }
    }

    private async Task PushToAccountAsync()
    {
        await _lock.WaitAsync();
        try
        {
            var local = Local();
            var localHash = Hash(local);
            _syncing = true; Raise();
            try
            {
                await _client.PutSettingsAsync(local, Environment.MachineName);
                var acc = await _client.GetSettingsAsync();
                // Araya başka bilgisayarın kaydı girdiyse onun özeti "görüldü" sayılmaz; sonraki eşitlemede fark edilir.
                Synced(acc.Data is not null && PersonalSettings.SameAs(acc.Data, local) ? acc.Hash : null, localHash);
            }
            catch (AccountException e) when (e.SessionEnded) { EndSession("Oturumun süresi doldu; yeniden giriş yap."); }
            finally { _syncing = false; }
        }
        finally { _lock.Release(); }
    }

    private void Synced(string? serverHash, string localHash)
    {
        _choicePending = false;
        _accountCopy = null;
        _error = null;
        Save(_state with { ServerHash = serverHash, LocalHash = localHash, LastSync = DateTimeOffset.Now });
        Raise();
    }

    // ------------------------------------------------------------------ yardımcılar

    private void RequireLogin()
    {
        if (!LoggedIn) throw new InvalidOperationException("Önce hesabına giriş yap.");
    }

    private void Remember(AccountUser me)
    {
        var sameUser = string.Equals(_state.Username, me.Username, StringComparison.OrdinalIgnoreCase);
        Save(sameUser
            ? _state with { Name = me.Name, Admin = me.Admin, Server = _client.Server.ToString() }
            : new Stored(me.Username, me.Name, me.Admin, null, null, null, _client.Server.ToString()));
    }

    private void EndSession(string? reason)
    {
        _client.Session = null;
        _app.Secrets.Set(SecretNames.AccountSession, null);
        _choicePending = false;
        _accountCopy = null;
        _error = reason;
        Save(new Stored(null, null, false, null, null, null, null, _state.KeepSignedIn));   // kutu seçimi çıkışta korunur
        Raise();
    }

    private static string Hash(JsonObject o) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(o.ToJsonString())));

    private void Raise() => Changed?.Invoke(Status());

    private static Stored Load(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<Stored>(File.ReadAllText(file), AppSettings.JsonOptions) ?? Empty : Empty; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return Empty; }
    }
    private static readonly Stored Empty = new(null, null, false, null, null, null, null);

    private void Save(Stored s)
    {
        _state = s;
        try
        {
            AtomicFile.Write(_file, JsonSerializer.Serialize(s, AppSettings.JsonOptions));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"account.json yazılamadı: {e.Message}"); }
    }

    public void Dispose()
    {
        _app.SettingsStore.Saved -= OnSettingsSaved;
        _debounce.Dispose();
        // Hatırlanmayan giriş uygulama kapanınca biter: sunucudaki oturum da kapatılır (en çok 2 sn beklenir).
        if (!KeepSignedIn && _client.Session is not null)
        {
            try { Task.Run(() => _client.LogoutAsync()).Wait(TimeSpan.FromSeconds(2)); } catch (Exception e) { Log.Info($"Hesap çıkışı kapanışta iletilemedi: {e.Message}"); }
        }
    }
}

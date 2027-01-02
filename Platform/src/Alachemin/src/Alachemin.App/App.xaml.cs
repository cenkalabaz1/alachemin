using System.Windows;
using System.Windows.Threading;
using Alachemin.Core.Settings;
using Alachemin.Windows;

namespace Alachemin.App;

public partial class App : Application
{
    /// <summary>Uygulama boyunca tek kopya servisler (basit kompozisyon kökü).</summary>
    public static AppServices Services { get; private set; } = null!;

    private Alachemin.Core.Health.CrashMarker? _crashMarker;
    private bool _startupFailed;

    protected override void OnStartup(StartupEventArgs e)
    {
        Environment.CurrentDirectory = Environment.SystemDirectory; // açtığımız programlar program klasörünü çalışma klasörü olarak devralıp kilitlemesin
        DispatcherUnhandledException += OnUnhandled;
        // Setup yeni sürümü yerine koyunca dener: pencere, ileti ve tek kopya denetimi olmadan çıkar
        if (e.Args is ["--check"]) { _startupFailed = true; Shutdown(StartupGuard.Complete ? 0 : 1); return; }
        if (!StartupGuard.Run()) { _startupFailed = true; Shutdown(); return; }
        if (!TakeSingleInstance()) { _startupFailed = true; Shutdown(); return; }
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Error("Yakalanmamış hata", args.ExceptionObject as Exception);
            Services?.RestoreGameVolume(); // çökerken kısılmış oyun sesi açık kalmasın
        };
        TaskScheduler.UnobservedTaskException += (_, args) => { Log.Error("Gözlenmeyen görev hatası", args.Exception); args.SetObserved(); };

        Services = new AppServices(
            new JsonSettingsStore(AppPaths.Settings),
            new DpapiSecretStore(AppPaths.Secrets));
        Services.RegisterSecrets();
        _crashMarker = new(Path.Combine(AppPaths.Root, "running.marker"));
        Services.CrashedLastTime = _crashMarker.Begin();
        if (Services.CrashedLastTime) Log.Warn("Önceki oturum beklenmedik şekilde kapanmış (çalışıyor işareti kalmış)");
        RecoverGameVolume();
        Log.Info($"Alachemin {AppServices.Version} başladı; veri klasörü {AppPaths.Root}");
        if (Services.Settings.Dubbing) _ = Services.Dubbing;
        // Kayıtlı kaynak pencere açılışta seçilsin (başlığı değiştiyse aynı uygulamanın penceresi).
        if (Alachemin.Windows.Capture.WindowList.FindSaved(Services.Settings.SourceWindowTitle, Services.Settings.SourceWindowProcess) is { } savedWindow)
        {
            Services.Capture.Select(savedWindow);
            Log.Info($"Kayıtlı kaynak pencere seçildi: \"{savedWindow.Title}\" ({savedWindow.Process})");
            Services.DetectGameFromWindow();
        }
        // Çevrimdışı model açılışta arka planda yüklensin (büyük modelde ilk altyazı beklemesin).
        if (Services.Settings.Translator == TranslatorKind.Offline) _ = Services.Models.Engine();
        if (Services.Settings.Outputs.HasFlag(OutputTargets.Obs) || Services.Settings.Outputs.HasFlag(OutputTargets.Tv))
        {
            try { Services.Obs.Start(); }
            catch (InvalidOperationException) { /* hata Ayarlar → Altyazı ve çıkış'ta gösterilir */ }
        }

        base.OnStartup(e);
        new MainWindow().Show();
        ListenForSetup();
        ThreadPool.RegisterWaitForSingleObject(_showEvent!, (_, _) => Dispatcher.BeginInvoke(ShowMain), null, Timeout.Infinite, executeOnlyOnce: false);
        _ = CheckUpdateOnStartAsync();
        _ = Services.Account.StartAsync();
    }

    private Mutex? _running;
    private EventWaitHandle? _showEvent;

    /// <summary>Aynı veri klasörüyle ikinci kopya açılmaz (ayarlar birbirini ezer, sahte "çöktü" uyarısı çıkar): açık olan öne gelir.</summary>
    private bool TakeSingleInstance()
    {
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Alachemin.Core.Update.InstallSignals.ShowEvent(AppPaths.Root));
        _running = new Mutex(false, Alachemin.Core.Update.InstallSignals.RunningMutex(AppPaths.Root));
        try
        {
            if (_running.WaitOne(0)) return true;
            AllowSetForegroundWindow(-1); // öne geçme hakkı açık olan kopyaya verilir
            _showEvent.Set();
            return _running.WaitOne(TimeSpan.FromSeconds(5)); // öteki tam kapanıyorsa beklenir ve bu kopya açılır
        }
        catch (AbandonedMutexException) { return true; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int process);

    private void ShowMain()
    {
        if (TrayIcon.Quitting || MainWindow is not { } w) return;
        w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    private EventWaitHandle? _closeEvent;

    /// <summary>Setup üstüne kurmadan önce bu olayla kapanmamızı ister.</summary>
    private void ListenForSetup()
    {
        _closeEvent = new EventWaitHandle(false, EventResetMode.ManualReset, Alachemin.Core.Update.InstallSignals.CloseEvent(AppContext.BaseDirectory));
        ThreadPool.RegisterWaitForSingleObject(_closeEvent, (_, _) => Dispatcher.BeginInvoke(CloseForSetup), null, Timeout.Infinite, executeOnlyOnce: true);
    }

    internal static void CloseForSetup()
    {
        try { if (Services.SessionRunning) Services.StopSession(); }
        catch (Exception e) { Log.Error("Kurulum için kapanırken oturum durdurulamadı", e); } // yine de kapanılır, setup bekliyor
        TrayIcon.Quitting = true;
        Current.Shutdown();
    }

    /// <summary>Açılışta güncelleme varsa yalnız bildirir (kurmak kullanıcının onayıyla, Hakkında'dan).</summary>
    private static async Task CheckUpdateOnStartAsync()
    {
        var s = Services.Settings;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            if (Services.Updates.Updater.Ready is null) Services.Updates.Updater.Clean(); // az önce kuran setup dosyasını birkaç saniye tutar
            if (!s.UpdateCheckOnStart || !Services.Updates.Updater.Enabled) return;
            if (await Services.Updates.Updater.CheckAsync() is { } info)
            {
                Log.Info($"Güncelleme var: {info.Version}");
                Services.RaiseNotice("update.available", new { version = info.Version.ToString(3) });
            }
        }
        catch (InvalidOperationException e)
        {
            Log.Info("Açılış güncelleme denetimi yapılamadı: " + e.Message);
        }
    }

    /// <summary>Önceki çalışma çökerken oyun sesi kısılmış kaldıysa (duck.json) geri açılır; tüm oturumlara bakılır.</summary>
    private static void RecoverGameVolume()
    {
        var path = Path.Combine(AppPaths.Root, "duck.json");
        if (!File.Exists(path)) return;
        try { new Alachemin.Core.Dubbing.GameDucker(new Alachemin.Windows.Speech.GameAudioSessions(() => null), path, Log.Warn).RecoverFromDisk(); }
        catch (Exception e) { Log.Warn("Oyun sesi kurtarılamadı: " + e.Message); }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Services?.StopAll();
        _crashMarker?.End();
        if (!_startupFailed) Log.Info("Alachemin kapandı");
        base.OnExit(e);
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Arayüz hatası", e.Exception);
        MessageBox.Show($"Beklenmeyen bir hata oluştu:\n{e.Exception.Message}\n\nAyrıntı: {Log.FilePath}",
            "Alachemin", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true; // Uygulama kapanmaz; kullanıcı devam edebilir.
    }
}

public sealed class AppServices(JsonSettingsStore settingsStore, ISecretStore secrets)
{
    public static string Version { get; } =
        typeof(AppServices).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public JsonSettingsStore SettingsStore { get; } = settingsStore;
    public ISecretStore Secrets { get; } = secrets;
    public CaptureHub Capture { get; } = new();
    /// <summary>Güncelleme, hesapla aynı sunucudan gelir; giriş gerekmez.</summary>
    public UpdateService Updates => _updates ??= new UpdateService();
    private UpdateService? _updates;

    private ReadLoop? _reader;

    /// <summary>Altyazı alanını okuyan döngü (ilk kullanımda kurulur; OCR motoru o zaman yüklenir).</summary>
    public ReadLoop Reader => _reader ??= new ReadLoop(Capture, Ocr, () => Settings.SubtitleArea);

    private Alachemin.Windows.Ocr.WindowsOcrReader? _ocr;

    /// <summary>Tek OCR motoru: ana okuma, ek alanlar ve tek seferlik araçlar paylaşır (motor kendi içinde sıralıdır).</summary>
    public Alachemin.Windows.Ocr.WindowsOcrReader Ocr => _ocr ??= new Alachemin.Windows.Ocr.WindowsOcrReader { Warn = Log.Warn };

    private QuickTools? _quick;

    /// <summary>Ekranı çevir, alan seçip çevir, ek alanlar (WP-H).</summary>
    public QuickTools Quick => _quick ??= new QuickTools(this);

    private AccountService? _account;
    /// <summary>İsteğe bağlı Alachemin hesabı (kişiselleştirme eşitlemesi).</summary>
    public AccountService Account => _account ??= new AccountService(this, Path.Combine(Alachemin.Windows.AppPaths.Root, "account.json"));

    private long _pushId;

    /// <summary>
    /// Elle üretilmiş bir satırı (alan seçip çevir) normal altyazı gibi çıkışlara (katman, OBS, TV, yayın penceresi) gönderir;
    /// süre sonunda, arada başka satır gelmediyse temizlenir.
    /// </summary>
    public void PushLine(string source, string target)
    {
        var id = (1L << 40) + Interlocked.Increment(ref _pushId);
        DisplaySubtitle?.Invoke(new Alachemin.Core.Pipeline.SubtitleState(id, Alachemin.Core.Pipeline.SubtitleStatus.Ready,
            source, null, target, null, "alan", 0, false));
        var seconds = Math.Clamp(3 + target.Length / 14.0, 4, 12);
        _ = Task.Delay(TimeSpan.FromSeconds(seconds)).ContinueWith(_ =>
        {
            if (Volatile.Read(ref _pushId) == id - (1L << 40)) DisplaySubtitle?.Invoke(Alachemin.Core.Pipeline.SubtitleState.Empty);
        });
    }
    public AppSettings Settings { get; set; } = settingsStore.Load();

    /// <summary>Tüm HTTP motorlarının paylaştığı istemci (bağlantı havuzu tek).</summary>
    /// <summary>Hesap sunucusu için: yönlendirme izlenmez (oturum anahtarı başka adrese gitmesin), süreyi çağıran sınırlar.</summary>
    public static HttpClient ServerHttp { get; } = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(10) }) { Timeout = Timeout.InfiniteTimeSpan };
    public static HttpClient Http { get; } = new() { Timeout = TimeSpan.FromSeconds(20) };

    private Alachemin.Core.Translation.TranslationService? _translation;

    public Alachemin.Core.Translation.TranslationService Translation
    {
        get
        {
            if (_translation is not null) return _translation;
            _translation = new(s => Alachemin.Core.Translation.TranslatorFactory.Create(s, Secrets, Http, Models.Engine))
            {
                DiskCache = new Alachemin.Core.Translation.TranslationDiskCache(Alachemin.Windows.AppPaths.Cache),
                Fallback = Models.Engine, // motor hata verirse ya da çeviriyi geri yollarsa çevrimdışı model (kuruluysa)
                Log = Log.Warn,
            };
            _translation.Configure(Settings);
            _translation.SetGlossary(Alachemin.Core.Translation.Glossary.Load(GlossaryPath));
            return _translation;
        }
    }

    private SubtitleSession? _session;

    /// <summary>Uçtan uca altyazı oturumu (okuma + kararlılaştırma + çeviri).</summary>
    public SubtitleSession Session
    {
        get
        {
            if (_session is not null) return _session;
            _session = new SubtitleSession(Reader, Translation, () => Settings.SubtitleArea);
            _session.ApplySpeed(Settings.Speed.Resolve());
            _session.Nameless = () => Settings.NamelessLines;
            _session.StateChanged += s =>
            {
                RecordStats(s);
                ObserveForGame(s);
                if (s.Status is Alachemin.Core.Pipeline.SubtitleStatus.Translating or Alachemin.Core.Pipeline.SubtitleStatus.Ready) Watchdog.SubtitleShown();
                Subtitle?.Invoke(s);
                // Oturum durmuşsa (durdurma/sıfırlama) bekleme yok; çalışırken süre kapısından geçer.
                if (_session is { IsRunning: true }) Gate.Feed(s); else Gate.ClearNow();
            };
            return _session;
        }
    }

    private Alachemin.Core.Packs.GameDetector _gameDetector = NewDetector();

    private static Alachemin.Core.Packs.GameDetector NewDetector()
    {
        Alachemin.Core.Packs.BuiltInGlossaries.UserFolder = AppPaths.Libraries;
        return new(Alachemin.Core.Packs.BuiltInGlossaries.All);
    }

    /// <summary>Kütüphane eklendi/kaldırıldı: liste yeniden okunur, oyun tanıyıcı yeni adları da bilir.</summary>
    public void LibrariesChanged()
    {
        Alachemin.Core.Packs.BuiltInGlossaries.Refresh();
        _gameDetector = NewDetector();
        _account?.FilesChanged();
    }
    private long _lastObservedId = -1;

    /// <summary>Okunan her yeni satır oyun tanıyıcıdan geçer; oyun tanınır ve etkin oyun o değilse geçilir.</summary>
    private void ObserveForGame(Alachemin.Core.Pipeline.SubtitleState s)
    {
        if (!Settings.AutoGame || DemoRunning || s.Id == _lastObservedId || string.IsNullOrWhiteSpace(s.Source)) return;
        _lastObservedId = s.Id;
        Alachemin.Core.Packs.BuiltInGlossary? pack;
        var detector = _gameDetector;
        lock (detector) pack = detector.Observe(s.Source);
        if (pack is not null) AutoSwitchGame(pack, "altyazı");
    }

    /// <summary>Kaynak pencere seçilince adından oyun tanınır (ör. GTA6.exe).</summary>
    public void DetectGameFromWindow()
    {
        if (!Settings.AutoGame || Capture.Selected is not { } w) return;
        if (_gameDetector.FromWindow(w.Title, w.Process) is { } pack) AutoSwitchGame(pack, "pencere adı");
    }

    /// <summary>Oyuna geçer (kütüphanede aynı oyun başka adla varsa o ad) ve hazır sözlüğün eksik terimlerini ekler. UI iş parçacığında.</summary>
    private void AutoSwitchGame(Alachemin.Core.Packs.BuiltInGlossary pack, string how)
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                var s = Settings;
                var switched = false;
                if (!pack.Matches(s.GameName))
                {
                    var game = s.Profiles.Values.Select(p => p.Name).FirstOrDefault(n => pack.Matches(n)) ?? pack.Game;
                    SaveSettings(s with { GameName = game });
                    SaveSettings(Settings.WithProfileSaved(game));
                    switched = true;
                }
                var before = Translation.Glossary.Terms.Count;
                var merged = Alachemin.Core.Packs.BuiltInGlossaries.Merge(Translation.Glossary, pack);
                var added = merged.Terms.Count - before;
                if (added > 0) SaveGlossary(merged);
                if (!switched && added == 0) return;
                Log.Info($"Oyun tanındı ({how}): {Settings.GameName}; sözlüğe {added} terim eklendi");
                SettingsChangedByApp?.Invoke(Settings);
                RaiseNotice("library.auto", new { game = Settings.GameName, added, how, switched });
            }
            catch (Exception e) { Log.Warn("Oyun otomatik tanınamadı: " + e.Message); }
        });
    }

    /// <summary>Altyazı durumu değişti (katman, arayüz, OBS, TV dinler).</summary>
    public event Action<Alachemin.Core.Pipeline.SubtitleState>? Subtitle;

    /// <summary>Gösterim süresi kapısından geçmiş altyazı (katman, OBS, TV dinler; arayüz ham durumu görür).</summary>
    public event Action<Alachemin.Core.Pipeline.SubtitleState>? DisplaySubtitle;

    /// <summary>Gösterilen son satırlar (Geçmiş sayfası, history.json).</summary>
    public Alachemin.Core.Pipeline.SubtitleHistory History { get; } = new(AppPaths.History, Log.Warn);

    private long _lastHistoryId = -1;

    private void RecordHistory(Alachemin.Core.Pipeline.SubtitleState s)
    {
        if (s.Status != Alachemin.Core.Pipeline.SubtitleStatus.Ready || string.IsNullOrWhiteSpace(s.Target) || s.Id == _lastHistoryId) return;
        _lastHistoryId = s.Id;
        History.Add(new Alachemin.Core.Pipeline.HistoryEntry(DateTime.Now, s.Speaker, s.Source, s.Target, s.Engine, s.Milliseconds));
    }

    private Alachemin.Core.Pipeline.DisplayGate? _gate;
    private System.Threading.Timer? _gateTimer;

    private Alachemin.Core.Pipeline.DisplayGate Gate
    {
        get
        {
            if (_gate is not null) return _gate;
            _gate = new Alachemin.Core.Pipeline.DisplayGate(() => Settings.Timing, () => DateTime.UtcNow, s =>
            {
                if (!DemoRunning) RecordHistory(s);
                // Önceki satırları üstte tut: yığın her çıkış durumunu görür, yalnız ayar açıkken duruma eklenir.
                var style = Settings.Style;
                DisplaySubtitle?.Invoke(_stack.Annotate(s, DateTime.UtcNow, style.StackPrevious ? style.StackCount : 0));
            });
            _gateTimer = new System.Threading.Timer(_ => _gate.Tick(), null, 150, 150);
            return _gate;
        }
    }

    private readonly Alachemin.Core.Pipeline.LineStack _stack = new();

    /// <summary>Ana sayfa sayaçları (son 5 dk: satır/dk, ortalama ve son gecikme, önbellek isabeti).</summary>
    public Alachemin.Core.Pipeline.LiveStats Stats { get; } = new();

    /// <summary>Yeni bir çeviri sayıldı; köprü arayüze iletir.</summary>
    public event Action? StatsChanged;

    private long _lastStatsId;

    /// <summary>Hazır çeviriyi sayaçlara işler (bir satır bir kez: numaralar artar, geri gelen eski satır ve düzeltme sayılmaz; deneme modu sayılmaz).</summary>
    private void RecordStats(Alachemin.Core.Pipeline.SubtitleState s)
    {
        if (s.Status != Alachemin.Core.Pipeline.SubtitleStatus.Ready || DemoRunning || s.Id <= _lastStatsId) return;
        _lastStatsId = s.Id;
        Stats.Record(DateTime.UtcNow, s.Milliseconds, s.FromCache);
        StatsChanged?.Invoke();
    }

    /// <summary>Oturum açıldı/kapandı (kısayolla da olabilir; arayüz güncellenir).</summary>
    public event Action<bool>? SessionRunningChanged;

    public bool SessionRunning => _session?.IsRunning ?? false;

    /// <summary>Kayıtlı kaynağı gerekirse başlığından bulur ve oturumu açar.</summary>
    public void StartSession()
    {
        if (Capture.Selected is null
            && Alachemin.Windows.Capture.WindowList.FindSaved(Settings.SourceWindowTitle, Settings.SourceWindowProcess) is { } saved)
            Capture.Select(saved);
        if (Capture.Selected is null) throw new InvalidOperationException("Önce Ayarlar → Görüntü kaynağı'ndan bir pencere seç.");
        Session.Start();
        Quick.StartRegions();
        Watchdog.Start();
        SessionRunningChanged?.Invoke(true);
    }

    private SessionWatchdog? _watchdog;

    /// <summary>Oturum izleyicisi: uyku engeli, kaynak pencere kurtarma, sağlık bildirimi.</summary>
    public SessionWatchdog Watchdog
    {
        get
        {
            if (_watchdog is null)
            {
                _watchdog = new SessionWatchdog(this);
                _watchdog.Emitted += RaiseNotice;
            }
            return _watchdog;
        }
    }

    /// <summary>Watchdog olayları (health, source.recovered); köprü arayüze iletir.</summary>
    public event Action<string, object?>? Notice;

    internal void RaiseNotice(string name, object? data) => Notice?.Invoke(name, data);

    /// <summary>Önceki oturum beklenmedik kapanmıştı (arayüz bir kez gösterir).</summary>
    public bool CrashedLastTime { get; set; }

    /// <summary>"Yeniden bağlan": kaynağı yeniden bulup yakalamayı baştan başlatır.</summary>
    public void Reconnect()
    {
        var selected = Capture.Selected;
        var found = Alachemin.Windows.Capture.WindowList.FindSaved(
                        selected?.Title ?? Settings.SourceWindowTitle, selected?.Process ?? Settings.SourceWindowProcess)
                    ?? throw new InvalidOperationException("Kaynak pencere bulunamadı; Ayarlar → Görüntü kaynağı'ndan yeniden seç.");
        Capture.Select(found);
        Watchdog.Reset();
        Log.Info("Yeniden bağlanıldı: " + found.Title);
    }

    private ModelInstaller? _models;

    /// <summary>Çevrimdışı model (indirme + motor).</summary>
    public ModelInstaller Models => _models ??= new ModelInstaller(this);

    /// <summary>Model kuruldu/silindi: çeviri motoru yeniden seçilir.</summary>
    public void ModelChanged() => _translation?.Configure(Settings);

    private PackService? _packs;

    public PackService Packs => _packs ??= new PackService(this);

    private Alachemin.Core.Dubbing.GameDucker? _ducker;

    /// <summary>Dublaj konuşurken oyun sesini kısan/geri açan denetleyici (kaynak pencere her çağrıda yeniden çözülür).</summary>
    public Alachemin.Core.Dubbing.GameDucker Ducker => _ducker ??= new Alachemin.Core.Dubbing.GameDucker(
        new Alachemin.Windows.Speech.GameAudioSessions(() =>
            Capture.Selected is { } w ? Alachemin.Windows.Speech.GameAudioSessions.ProcessIdsOfWindow(w.Handle) : Array.Empty<int>()),
        Path.Combine(Alachemin.Windows.AppPaths.Root, "duck.json"), Log.Warn);

    /// <summary>Çökme/kapanma güvenliği: kısılmış oyun sesi geri açılır (hata yutulur; çıkış yolunda çağrılır).</summary>
    public void RestoreGameVolume()
    {
        try { _ducker?.Restore(); }
        catch (Exception e) { Log.Warn("Oyun sesi geri açılamadı: " + e.Message); }
    }

    private DubbingOutput? _dubbing;

    /// <summary>Sesli okuma (ilk erişimde kurulur ve altyazıları dinlemeye başlar).</summary>
    public DubbingOutput Dubbing => _dubbing ??= new DubbingOutput(this);

    private ObsOutput? _obs;

    /// <summary>OBS tarayıcı kaynağı (yerel sunucu).</summary>
    public ObsOutput Obs => _obs ??= new ObsOutput(this);

    /// <summary>Oyunun üstündeki çeviri katmanı (ana pencere kurar).</summary>
    public OverlayWindow? Overlay { get; set; }

    /// <summary>Sistem geneli kısayollar (ana pencere kurar).</summary>
    public Alachemin.Windows.Overlay.HotkeyRegistry? Hotkeys { get; set; }

    /// <summary>Görünüm/yerleşim/süre ayarı değişti: katman ve OBS/TV canlı güncellenir.</summary>
    public void LookChanged()
    {
        Overlay?.ApplySettings();
        _obs?.StyleChanged();
        ApplyStreamWindow();
        ThemeMayHaveChanged?.Invoke();
    }

    /// <summary>Ayar kaydedildi; ana pencere başlık çubuğunu temaya uydurur (başka iş parçacığından gelebilir).</summary>
    public event Action? ThemeMayHaveChanged;

    public void OverlayEnabledChanged() => Overlay?.SetEnabled(Settings.Outputs.HasFlag(OutputTargets.Overlay));

    public object HotkeyInfo() => HotkeyActions.All.Select(a =>
    {
        var gesture = Settings.Shortcuts.GetValueOrDefault(a, "");
        var failed = Hotkeys?.Failed.Any(f => f.Name == a) == true;
        return new { Name = a, Label = HotkeyActions.Label(a), Display = gesture, ok = !failed && gesture != "", isDefault = gesture == HotkeyActions.Default(a) };
    }).ToArray();

    public void StopSession()
    {
        if (_session is null) return;
        var wasDemo = _session.IsDemo;
        _demoRunner?.Cancel();
        _quick?.StopRegions();
        _session.Stop();
        Paused = false;
        if (_gate is { } gate) gate.Frozen = false;
        if (!wasDemo) Watchdog.Stop();
        SessionRunningChanged?.Invoke(false);
    }

    // --- Duraklat / deneme / konumlandırma / yayın penceresi / kısayollar (WP-G) ---

    /// <summary>Çıkış durumu (duraklatma, tıklama geçirgenliği, konumlandırma, yayın penceresi, kısayollar) değişti; arayüz güncellenir.</summary>
    public event Action? UiStateChanged;

    public void RaiseUiChanged() => UiStateChanged?.Invoke();

    /// <summary>Ayarlar uygulama içinden değişti (ör. konumlandırma yeni yeri kaydetti); arayüz kendi kopyasını yeniler.</summary>
    public event Action<AppSettings>? SettingsChangedByApp;

    /// <summary>Duraklatıldı: oturum açık, ekrandaki satır (katman/OBS/TV/yayın penceresi) donar, yeni çeviri başlamaz.</summary>
    public bool Paused { get; private set; }

    public void SetPaused(bool on)
    {
        if (on && !SessionRunning) throw new InvalidOperationException("Duraklatmak için önce çeviriyi başlat.");
        if (Paused == on) return;
        Paused = on;
        _session!.Paused = on;
        var gate = Gate;
        gate.Frozen = on;
        if (!on) gate.Feed(_session.Current); // dondurulmuşken gelen en güncel durum sürdürünce gösterilir
        Log.Info(on ? "Altyazı duraklatıldı" : "Altyazı sürdürüldü");
        RaiseUiChanged();
    }

    /// <summary>Bağlamı sıfırlar; duraklatılmışsa önce sürdürür (donmuş eski satır kalmasın).</summary>
    public void ResetSession()
    {
        if (Paused) SetPaused(false);
        Session.Reset();
        Translation.ForgetAll(); // kullanıcı istedi: diskteki çeviriler de silinir
    }

    private DemoRunner? _demoRunner;

    public bool DemoRunning => _session?.IsDemo ?? false;

    /// <summary>Deneme modu: yerleşik örnek satırlar, okuma/OCR atlanarak gerçek hattan (kararlılaştırıcı, çeviri, çıkışlar) geçer.</summary>
    public void StartDemo()
    {
        if (SessionRunning) throw new InvalidOperationException("Önce çalışan çeviriyi durdur.");
        Session.StartDemo();
        _demoRunner = new DemoRunner(Session);
        _demoRunner.Start(() => Application.Current?.Dispatcher.InvokeAsync(() => { if (DemoRunning) StopSession(); }));
        SessionRunningChanged?.Invoke(true);
    }

    public void SetClickThrough(bool on)
    {
        SaveSettings(Settings with { OverlayClickThrough = on });
        Overlay?.SetClickThrough(on);
        RaiseUiChanged();
    }

    /// <summary>Konumlandırma modunu açar/kapatır; açılamazsa (kaynak pencere yok) açıklayıcı hata atar.</summary>
    public void ToggleOverlayEdit()
    {
        var overlay = Overlay ?? throw new InvalidOperationException("Katman hazır değil.");
        if (overlay.Editing) { overlay.EndEdit(); return; }
        if (!overlay.BeginEdit()) throw new InvalidOperationException("Konumlandırmak için Ayarlar → Görüntü kaynağı'ndan bir pencere seç; pencere açık ve görünür olmalı.");
    }

    /// <summary>Konumlandırma bitti: katmanın yeri, kaynak pencereye oranlı özel yerleşim olarak etkin oyun profiline yazılır.</summary>
    public void SaveCustomPlacement(Alachemin.Core.Geometry.PixelRect rect)
    {
        var handle = Capture.Selected?.Handle;
        if (handle is null || !Alachemin.Windows.Overlay.WindowTools.TryGetBounds(handle.Value, out var win)) return;
        var band = Alachemin.Core.Pipeline.OverlayLayout.ToWindowBand(rect, win);
        SaveSettings((Settings with { Placement = OverlayPlacement.Custom, CustomBand = band }).WithProfileSaved(Settings.GameName));
        Log.Info("Katman özel yere konumlandırıldı");
        SettingsChangedByApp?.Invoke(Settings);
        RaiseUiChanged();
    }

    /// <summary>Yayın penceresi ("Alachemin Yayın"): ayara göre açılır/kapanır, zemin rengi ve görünümü yenilenir.</summary>
    public StreamWindow? Stream { get; private set; }

    public void ApplyStreamWindow()
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            if (Settings.StreamWindow && Stream is null)
            {
                var w = new StreamWindow(() => Settings);
                Stream = w;
                DisplaySubtitle += w.Display;
                w.Closed += (_, _) =>
                {
                    DisplaySubtitle -= w.Display;
                    if (Stream == w) Stream = null;
                    if (Settings.StreamWindow && !_closingApp) { SaveSettings(Settings with { StreamWindow = false }); RaiseUiChanged(); }
                };
                w.Show();
            }
            else if (!Settings.StreamWindow && Stream is not null) Stream.Close();
            else Stream?.ApplySettings();
        });
    }

    private bool _closingApp;

    public void CloseStreamWindow()
    {
        _closingApp = true;
        Stream?.Close();
    }

    /// <summary>Kısayol tuşları ayardan yeniden kaydedilir.</summary>
    public void RebindHotkeys() => Shortcuts.Rebind(this);

    /// <summary>
    /// <paramref name="action"/> eylemine <paramref name="gestureText"/> atar: çakışma ya da geçersizlik Türkçe hata verir;
    /// tuş başka uygulamada ise geri alınır. Her durumda kısayollar sonunda yeniden kayıtlıdır.
    /// </summary>
    public void SetShortcut(string action, string gestureText)
    {
        try
        {
            if (HotkeyMap.Check(Settings.Shortcuts, action, gestureText) is { } error) throw new InvalidOperationException(error);
            var g = HotkeyGesture.Parse(gestureText)!.Value;
            var old = Settings;
            Settings = old with { Shortcuts = new Dictionary<string, string>(old.Shortcuts) { [action] = g.ToString() } };
            RebindHotkeys();
            if (Hotkeys?.Failed.Any(f => f.Name == action) == true)
            {
                Settings = old;
                throw new InvalidOperationException($"{g} tuşunu başka bir uygulama kullanıyor; başka bir birleşim dene.");
            }
            SettingsStore.Save(Settings);
        }
        finally { RebindHotkeys(); RaiseUiChanged(); }
    }

    /// <summary>Bir eylemi (null = hepsini) varsayılan tuşa döndürür.</summary>
    public void ResetShortcut(string? action)
    {
        if (action is null)
        {
            Settings = Settings with { Shortcuts = HotkeyMap.Defaults() };
            SettingsStore.Save(Settings);
            RebindHotkeys();
            RaiseUiChanged();
            return;
        }
        SetShortcut(action, HotkeyActions.Default(action));
    }

    /// <summary>Etkin oyunun sözlük dosyası (oyun adı boşsa "genel").</summary>
    public string GlossaryPath => Path.Combine(AppPaths.Glossaries, Alachemin.Core.Translation.Glossary.SlugOf(Settings.GameName) + ".json");

    public void SaveGlossary(Alachemin.Core.Translation.Glossary glossary)
    {
        glossary.Save(GlossaryPath, Settings.GameName);
        _translation?.SetGlossary(glossary);
        _account?.FilesChanged();
    }

    /// <summary>Anahtar değişince motor yeniden kurulur.</summary>
    public void SecretsChanged()
    {
        RegisterSecrets();
        _translation?.Configure(Settings);
    }

    /// <summary>Kayıtlı anahtar değerleri günlük maskelemesine bildirilir (biçime bakan kalıpların kaçırdığı anahtarlar için).</summary>
    public void RegisterSecrets()
    {
        foreach (var name in SecretNames.UserEditable) SecretMasker.AddKnown(Secrets.Get(name));
        SecretMasker.AddKnown(Secrets.Get(SecretNames.ServerAccessKey));
        SecretMasker.AddKnown(Secrets.Get(SecretNames.ServerTvKey));
    }

    public void StopAll()
    {
        // Adımlar ayrı korunur: biri hata verirse kalanlar ve "temiz kapandı" işareti yine çalışır.
        Step("oyun sesi", RestoreGameVolume);
        Step("hesap", () => _account?.Dispose());
        Step("izleyici", () => _watchdog?.Dispose());
        Step("zamanlayıcı", () => _gateTimer?.Dispose());
        Step("geçmiş", () => History.Dispose());
        // Arayüz ipliğinde beklemek kilitler (devamı aynı ipliğe döner); süreli beklenir ki süreç kapansın.
        Step("OBS sunucusu", () => { if (_obs is { } o && !Task.Run(o.StopAsync).Wait(TimeSpan.FromSeconds(3))) Log.Warn("OBS sunucusu 3 saniyede kapanmadı"); });
        Step("seslendirme", () => _dubbing?.Dispose());
        Step("modeller", () => _models?.Dispose());
        Step("oturum", () => _session?.Dispose());
        Step("okuma", () => _reader?.Dispose());
        Step("yakalama", Capture.Dispose);

        static void Step(string name, Action stop)
        {
            try { stop(); }
            catch (Exception e) { Log.Error("Kapanışta hata: " + name, e); }
        }
    }

    /// <summary>Hesaptan alma: ayarlar olduğu gibi yerleşir (oyun değişimi profil kaydı yapılmaz), sözlük yeniden okunur.</summary>
    public void ReplaceSettings(AppSettings settings)
    {
        Settings = settings.Sanitized();
        SettingsStore.Save(Settings);
        RebindHotkeys();
        _session?.ApplySpeed(Settings.Speed.Resolve());
        _translation?.Configure(Settings);
        _translation?.SetGlossary(Alachemin.Core.Translation.Glossary.Load(GlossaryPath));
        if (Settings.Dubbing) _ = Dubbing; // kurulmazsa altyazıları dinlemez, "açık" görünüp susar
        else { _dubbing?.Stop(); _ducker?.Restore(); }
        LookChanged();
        SettingsChangedByApp?.Invoke(Settings);
    }

    public void SaveSettings(AppSettings settings)
    {
        var oldSettings = Settings;
        var previousGame = Settings.GameName;
        var gameChanged = !string.Equals(previousGame, settings.GameName?.Trim(), StringComparison.OrdinalIgnoreCase);
        Settings = settings.Sanitized();
        // Oyun değişince eski oyunun görünümü profile yazılır, yenisinin profili yüklenir (SONRA-PATCH 4).
        if (gameChanged) Settings = Settings.SwitchedGame(previousGame).Sanitized();
        SettingsStore.Save(Settings);
        if (!Settings.Shortcuts.OrderBy(p => p.Key).SequenceEqual(oldSettings.Shortcuts.OrderBy(p => p.Key))) RebindHotkeys();
        _session?.ApplySpeed(Settings.Speed.Resolve());
        if (!Settings.Dubbing || !Settings.DubbingOptions.DuckGame) _ducker?.Restore(); // ayar kapandıysa oyun sesi hemen geri gelir
        _translation?.Configure(Settings);
        if (gameChanged) _translation?.SetGlossary(Alachemin.Core.Translation.Glossary.Load(GlossaryPath));
        // Oyunun kendi kaynağı farklıysa yakalama ona geçer (bulunamazsa mevcut kalır, günlüğe yazılır).
        if (gameChanged && !string.Equals(Settings.SourceWindowTitle, Capture.Selected?.Title, StringComparison.Ordinal) && Settings.SourceWindowTitle is { Length: > 0 })
        {
            if (Alachemin.Windows.Capture.WindowList.FindSaved(Settings.SourceWindowTitle, Settings.SourceWindowProcess) is { } source)
            {
                Capture.Select(source);
                Log.Info($"Oyunun kaynağı seçildi: \"{source.Title}\"");
            }
            else Log.Info($"Oyunun kaynağı şu an açık değil: \"{Settings.SourceWindowTitle}\"");
        }
        LookChanged();
    }
}

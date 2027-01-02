using System.Runtime.InteropServices;
using System.Windows;
using Alachemin.Core.Health;
using Alachemin.Windows;
using Alachemin.Windows.Capture;

namespace Alachemin.App;

/// <summary>
/// Açılış denetimi (spec §15, R1): WebView2, yerel DLL'ler ve veri klasörü eksikse çökmek yerine
/// ne yapılacağını Türkçe söyler. true dönerse uygulama açılmaya devam eder.
/// </summary>
public static class StartupGuard
{
    private static readonly string[] NativeLibs = ["llama.dll", "onnxruntime.dll"];

    /// <summary>Yerel kütüphaneler programın yanında.</summary>
    public static bool Complete => StartupProbe.MissingNative(AppContext.BaseDirectory, NativeLibs).Count == 0;

    public static bool Run()
    {
        // 1) Veri klasörü: AppPaths.Root ilk erişimde klasörü oluşturur; yazılamıyorsa tür başlatıcısı patlar.
        string root;
        try { root = AppPaths.Root; }
        catch (Exception e)
        {
            root = FallbackRoot();
            return Fatal("Veri klasörü", $"Alachemin veri klasörünü oluşturamadı:\n{root}\n\n{e.GetBaseException().Message}\n\n" +
                         "Klasörün yazma iznini kontrol edin ya da ALACHEMIN_DATA ortam değişkeniyle yazılabilir başka bir klasör seçin.");
        }
        if (!StartupProbe.IsWritable(root, out var writeError))
            return Fatal("Veri klasörü", $"Alachemin veri klasörüne yazamıyor:\n{root}\n\n{writeError}\n\n" +
                         "Klasör salt okunur, kilitli ya da disk dolu olabilir. İzinleri kontrol edin; gerekirse ALACHEMIN_DATA ortam değişkeniyle başka bir klasör seçin.");

        // 2) WebView2 çalışma zamanı: arayüz onsuz açılmaz.
        try
        {
            if (string.IsNullOrEmpty(Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString()))
                throw new Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException("WebView2 bulunamadı");
        }
        catch (Exception e) when (e is Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException or COMException or DllNotFoundException or BadImageFormatException)
        {
            return Fatal("WebView2", "Alachemin'in arayüzü için Microsoft Edge WebView2 Runtime gerekiyor ve bu bilgisayarda bulunamadı.\n\n" +
                         "https://go.microsoft.com/fwlink/p/?LinkId=2124703 adresinden kurup Alachemin'i yeniden açın.");
        }

        // 3) Yerel DLL'ler: eksikse uygulama açılır, yalnız çevrimdışı model/yerel okuma çalışmaz.
        var missing = StartupProbe.MissingNative(AppContext.BaseDirectory, NativeLibs);
        if (missing.Count > 0)
        {
            var list = string.Join(", ", missing);
            Log.Warn("Eksik yerel kütüphane: " + list);
            MessageBox.Show($"Şu yerel dosyalar bulunamadı: {list}\n\nÇevrimdışı çeviri modeli çalışmayabilir. " +
                            "Alachemin'i yeniden kurun ya da klasörünü eksiksiz kopyalayın. Diğer özellikler kullanılabilir.",
                "Alachemin", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        return true;
    }

    private static bool Fatal(string what, string message)
    {
        try { Log.Error("Açılış denetimi başarısız: " + what, null); } catch (Exception) { /* günlük de yazılamıyor olabilir */ }
        MessageBox.Show(message, "Alachemin açılamadı", MessageBoxButton.OK, MessageBoxImage.Error);
        return false;
    }

    private static string FallbackRoot()
    {
        var overridden = Environment.GetEnvironmentVariable("ALACHEMIN_DATA");
        return string.IsNullOrWhiteSpace(overridden)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Alachemin")
            : overridden;
    }
}

/// <summary>Oturum açıkken sistemin/ekranın uyumasını engeller (spec §15, R5).</summary>
public sealed class SleepGuard : IDisposable
{
    private const uint Continuous = 0x80000000, SystemRequired = 0x1, DisplayRequired = 0x2;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    private readonly object _gate = new();
    private ManualResetEventSlim? _release;
    private Thread? _thread;

    public bool Active { get { lock (_gate) return _thread is not null; } }

    /// <summary>Durum iş parçacığına bağlı olduğundan, ayrı ve uzun yaşayan bir iş parçacığı tutar.</summary>
    public void Acquire()
    {
        lock (_gate)
        {
            if (_thread is not null) return;
            var release = _release = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                SetThreadExecutionState(Continuous | SystemRequired | DisplayRequired);
                release.Wait();
                SetThreadExecutionState(Continuous);
            }) { IsBackground = true, Name = "Alachemin.SleepGuard" };
            _thread.Start();
        }
    }

    public void Release()
    {
        Thread? thread;
        lock (_gate)
        {
            _release?.Set();
            thread = _thread;
            _thread = null;
            _release = null;
        }
        thread?.Join(500);
    }

    public void Dispose() => Release();
}

/// <summary>
/// Çalışan oturumu izler: uyku engeli, kaynak pencere kaybolursa yeniden bulma (C4) ve
/// görüntü/altyazı sağlığı bildirimi (R6/R7). Olaylar <see cref="Emitted"/> ile arayüze gider.
/// </summary>
public sealed class SessionWatchdog : IDisposable
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);
    private const int SourceCheckEveryTicks = 2; // 2 sn

    private readonly AppServices _services;
    private readonly SessionHealth _health = new();
    private readonly SleepGuard _sleep = new();
    private readonly object _gate = new();
    private Timer? _timer;
    private int _ticks;
    private HealthReport _last = HealthReport.Ok;

    public SessionWatchdog(AppServices services) => _services = services;

    /// <summary>(olay adı, veri) — arayüz iş parçacığına köprü geçirir.</summary>
    public event Action<string, object?>? Emitted;

    public void Start()
    {
        lock (_gate)
        {
            if (_timer is not null) return;
            _health.Start(DateTime.UtcNow);
            _last = HealthReport.Ok;
            _ticks = 0;
            _services.Capture.FrameArrived += OnFrame;
            _sleep.Acquire();
            _timer = new Timer(_ => OnTick(), null, Tick, Tick);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_timer is null) return;
            _timer.Dispose();
            _timer = null;
            _services.Capture.FrameArrived -= OnFrame;
            _health.Stop();
            _sleep.Release();
        }
        Publish(HealthReport.Ok);
    }

    public void SubtitleShown() => _health.SubtitleShown(DateTime.UtcNow);

    /// <summary>Sayaçları sıfırlar (yeniden bağlanıldı).</summary>
    public void Reset()
    {
        lock (_gate) { if (_timer is not null) _health.Start(DateTime.UtcNow); }
        Publish(HealthReport.Ok);
    }

    private void OnFrame(Alachemin.Core.Capture.Frame _) => _health.FrameSeen(DateTime.UtcNow);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    private void OnTick()
    {
        try
        {
            if (_timer is null) return;
            if (++_ticks % SourceCheckEveryTicks == 0) RecoverSource();
            // WGC yalnız görüntü DEĞİŞİNCE kare gönderir: duraklatılmış oyun / sabit sahne kare üretmez.
            // Pencere açık, simge durumunda değil ve yakalama çalışıyorsa sabit görüntü sorun sayılmaz.
            var hub = _services.Capture;
            if (hub.Selected is { } sel && hub.Status.State is Alachemin.Core.Capture.CaptureState.Running
                && WindowList.IsAlive(sel.Handle) && !IsIconic(new IntPtr(sel.Handle)))
                _health.FrameSeen(DateTime.UtcNow);
            Publish(_health.Evaluate(DateTime.UtcNow));
        }
        catch (Exception e) { Log.Warn("İzleme hatası: " + e.Message); }
    }

    /// <summary>Kaynak pencere yok olduysa aynı başlık/uygulamadan yenisini bulup seçer (C4).</summary>
    private void RecoverSource()
    {
        var hub = _services.Capture;
        var selected = hub.Selected;
        if (selected is null) return;
        var lost = hub.Status.State is Alachemin.Core.Capture.CaptureState.Lost or Alachemin.Core.Capture.CaptureState.Failed;
        if (WindowList.IsAlive(selected.Handle))
        {
            // Kaynak duruyor, yalnız yakalaması koptu: başlığa bakıp başka pencereye geçmeden aynısı yeniden başlatılır.
            if (lost) hub.Select(selected);
            return;
        }

        var found = WindowList.FindSaved(selected.Title, selected.Process);
        if (found is null) return;
        Log.Info($"Kaynak pencere yeniden bulundu: \"{found.Title}\" ({found.Process})");
        hub.Select(found);
        _health.Start(DateTime.UtcNow);
        Emitted?.Invoke("source.recovered", new { title = found.Title, process = found.Process });
    }

    private void Publish(HealthReport report)
    {
        // Saniye sayacı her tikte değişir; yalnız anlamlı değişiklikte arayüze yazılır.
        if (report.Problem == _last.Problem && report.NoSubtitleHint == _last.NoSubtitleHint) return;
        _last = report;
        Emitted?.Invoke("health", Describe(report));
    }

    public object Describe(HealthReport r) => new { problem = r.Problem.ToString(), hint = r.NoSubtitleHint, seconds = r.SecondsSinceFrame };

    public object CurrentHealth => Describe(_last);

    public void Dispose()
    {
        Stop();
        _sleep.Dispose();
    }
}

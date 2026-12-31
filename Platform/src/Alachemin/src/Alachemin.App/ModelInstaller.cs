using Alachemin.Core.Models;
using Alachemin.Core.Translation;
using Alachemin.Windows;

namespace Alachemin.App;

/// <summary>
/// Çevrimdışı modeller: indirme (yalnız kullanıcı düğmeye basınca, aynı anda bir tane), seçim, silme ve
/// seçili modelin tek kopya motoru. Model değişince eski motor kapatılır (ekran kartı belleği boşalsın).
/// </summary>
public sealed class ModelInstaller(AppServices services) : IDisposable
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    private readonly Lock _gate = new();
    private CancellationTokenSource? _cts;
    private string? _downloadingId;
    private ITranslator? _engine;
    private string? _engineId;
    private int _engineThreads;
    private DownloadProgress? _progress;
    private string? _error;

    public event Action<object>? Changed;

    public static string FolderOf(ModelSpec spec) => Path.Combine(AppPaths.Models, spec.Id);
    public static bool IsInstalled(ModelSpec spec) => ModelDownloader.IsInstalled(FolderOf(spec), spec);

    /// <summary>Ayarlardaki model; tanınmıyorsa OPUS-MT.</summary>
    public ModelSpec Selected => ModelSpec.Find(services.Settings.OfflineModel) ?? ModelSpec.OpusMtEnTr;

    /// <summary>Seçili model kurulu ise tek kopya motor, değilse null (fabrika "indirilmedi" der).</summary>
    public ITranslator? Engine()
    {
        var spec = Selected;
        if (!IsInstalled(spec)) return null;
        lock (_gate)
        {
            var threads = Math.Clamp(services.Settings.OfflineThreads, 1, 8);
            // İş parçacığı sayısı model yüklenirken verilir: ayar değişince motor yeni sayıyla yeniden kurulur.
            if (_engineId == spec.Id && _engine is not null && _engineThreads == threads) return _engine;
            (_engine as IDisposable)?.Dispose();
            var folder = FolderOf(spec);
            _engine = spec.Engine == ModelEngine.Gguf
                ? new GemmaTranslator(Path.Combine(folder, spec.Files[0].Path), spec.Id, () => services.Settings.InformalAddress, threads: threads)
                : new OfflineTranslator(folder, threads);
            _engineId = spec.Id;
            _engineThreads = threads;
            Log.Info($"Çevrimdışı motor: {spec.Id} ({threads} iş parçacığı)");
            // Büyük model ilk çeviride ~20 sn yüklenir; altyazı beklemesin diye hemen arka planda ısıt.
            var engine = _engine;
            _ = Task.Run(async () =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    await engine.TranslateAsync(new TranslationRequest { Text = "Hello." }, CancellationToken.None);
                    Log.Info($"Motor hazır ({spec.Id}): {sw.ElapsedMilliseconds} ms");
                }
                catch (Exception e) when (e is TranslationException or ObjectDisposedException) { Log.Warn("Motor ısıtılamadı: " + e.Message); }
            });
            return _engine;
        }
    }

    public object Info() => new
    {
        selected = Selected.Id,
        informal = services.Settings.InformalAddress,
        downloading = _downloadingId,
        doneMb = _progress is null ? 0 : Math.Round(_progress.Done / 1048576.0),
        error = _error,
        freeGb = FreeGb(),
        models = ModelSpec.All.Select(m => new
        {
            id = m.Id,
            name = m.DisplayName,
            license = m.License,
            hint = m.Hint,
            gguf = m.Engine == ModelEngine.Gguf,
            totalMb = Math.Round(m.TotalBytes / 1048576.0),
            installed = IsInstalled(m),
        }),
    };

    private static double FreeGb()
    {
        try { return Math.Round(new DriveInfo(Path.GetPathRoot(AppPaths.Models)!).AvailableFreeSpace / 1073741824.0, 1); }
        catch (IOException) { return -1; }
    }

    public void Start(string id)
    {
        var spec = ModelSpec.Find(id) ?? throw new InvalidOperationException("Bilinmeyen model.");
        if (IsInstalled(spec) || _cts is not null) return;
        var free = FreeGb();
        if (free >= 0 && free * 1073741824.0 < spec.TotalBytes * 1.05 - ModelDownloader.BytesOnDisk(FolderOf(spec), spec))
            throw new InvalidOperationException($"Diskte yer yok: {spec.TotalBytes / 1073741824.0:0.0} GB gerekiyor, {free:0.0} GB boş.");
        _error = null;
        _progress = null;
        var cts = new CancellationTokenSource();
        _cts = cts;
        _downloadingId = spec.Id;
        Log.Info($"Model indirmesi başladı: {spec.Id} ({spec.TotalBytes / 1048576} MB)");
        var progress = new Progress<DownloadProgress>(p => { _progress = p; Changed?.Invoke(Info()); });
        _ = Task.Run(async () =>
        {
            try
            {
                await new ModelDownloader(Http).DownloadAsync(spec, FolderOf(spec), progress, cts.Token);
                Log.Info("Model indirildi ve doğrulandı: " + spec.Id);
            }
            catch (OperationCanceledException) { _error = "İndirme durduruldu."; }
            catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                _error = "İndirilemedi: " + e.Message;
                Log.Warn("Model indirme hatası: " + e.Message);
            }
            finally
            {
                _cts = null;
                _downloadingId = null;
                cts.Dispose();
                services.ModelChanged();
                Changed?.Invoke(Info());
            }
        });
        Changed?.Invoke(Info());
    }

    /// <summary>Kullanılacak modeli seçer (kurulu olmasa da; kurulmamışsa çeviri "indirilmedi" der).</summary>
    public void Select(string id)
    {
        var spec = ModelSpec.Find(id) ?? throw new InvalidOperationException("Bilinmeyen model.");
        services.SaveSettings(services.Settings with { OfflineModel = spec.Id });
        services.ModelChanged();
        Changed?.Invoke(Info());
    }

    /// <summary>Modelin dosyalarını siler (kullanıcı onayıyla, arayüzden). Seçili ve çalışan motor önce kapatılır.</summary>
    public void Delete(string id)
    {
        var spec = ModelSpec.Find(id) ?? throw new InvalidOperationException("Bilinmeyen model.");
        if (_downloadingId == spec.Id) throw new InvalidOperationException("Önce indirmeyi durdur.");
        lock (_gate)
        {
            if (_engineId == spec.Id) { (_engine as IDisposable)?.Dispose(); _engine = null; _engineId = null; }
        }
        var folder = FolderOf(spec);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Log.Info("Model silindi: " + spec.Id);
        services.ModelChanged();
        Changed?.Invoke(Info());
    }

    public void Cancel() => _cts?.Cancel();

    public void Dispose()
    {
        Cancel();
        (_engine as IDisposable)?.Dispose();
    }
}

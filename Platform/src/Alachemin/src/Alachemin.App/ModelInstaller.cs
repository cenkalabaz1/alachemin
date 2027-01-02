using Alachemin.Core.Models;
using Alachemin.Core.Translation;
using Alachemin.Windows;

namespace Alachemin.App;

/// <summary>
/// Çevrimdışı modeller: indirme (yalnız kullanıcı düğmeye basınca, aynı anda bir tane), seçim, silme ve
/// seçili modelin tek kopya motoru. İnen dosyalar veri klasöründe bekler; setup yönetici izniyle programın yanına koyar. Model değişince eski motor kapatılır (ekran kartı belleği boşalsın).
/// </summary>
public sealed class ModelInstaller(AppServices services) : IDisposable
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    private readonly Lock _gate = new();
    private CancellationTokenSource? _cts;
    private string? _downloadingId;
    private bool _placing;
    private ITranslator? _engine;
    private string? _engineId;
    private int _engineThreads;
    private DownloadProgress? _progress;
    private string? _error;

    public event Action<object>? Changed;

    public static string FolderOf(ModelSpec spec) => Path.Combine(AppPaths.Models, spec.Id);
    public static bool IsInstalled(ModelSpec spec) => spec.Files.All(f => ModelDownloader.Has(FolderOf(spec), f));
    private static string DownloadsOf(ModelSpec spec) => Path.Combine(AppPaths.ModelDownloads, spec.Id);
    /// <summary>İnmiş ama program klasörüne konmamış (izin verilmemiş).</summary>
    private static bool IsWaiting(ModelSpec spec) => !IsInstalled(spec) && spec.Files.All(f => ModelDownloader.Has(FolderOf(spec), f) || ModelDownloader.Has(DownloadsOf(spec), f));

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
        placing = _placing,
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
            waiting = IsWaiting(m),
        }),
    };

    private static double FreeGb() => Math.Round(Free(AppPaths.Models) / 1073741824.0, 1);

    private static long Free(string folder)
    {
        try { return new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace; }
        catch (IOException) { return long.MaxValue; }
    }

    /// <summary>Yerleştirme teker teker kopyalar ve kaynağı siler: aynı diskte inecek kadar + en büyük dosya kadar yer gerekir.</summary>
    private static void CheckSpace(ModelSpec spec)
    {
        void Need(string folder, long bytes)
        {
            var free = Free(folder);
            if (free < bytes * 1.02) throw new InvalidOperationException($"Diskte yer yok: {bytes / 1073741824.0:0.0} GB gerekiyor, {free / 1073741824.0:0.0} GB boş.");
        }
        var missing = spec.Files.Where(f => !ModelDownloader.Has(FolderOf(spec), f)).ToList();
        var download = Math.Max(0, missing.Sum(f => f.Size) - ModelDownloader.BytesOnDisk(DownloadsOf(spec), spec));
        if (AppPaths.Setup is null) { Need(AppPaths.ModelDownloads, download); return; }
        if (string.Equals(Path.GetPathRoot(AppPaths.Models), Path.GetPathRoot(AppPaths.ModelDownloads), StringComparison.OrdinalIgnoreCase))
            Need(AppPaths.Models, download + missing.Max(f => f.Size));
        else { Need(AppPaths.ModelDownloads, download); Need(AppPaths.Models, missing.Sum(f => f.Size)); }
    }

    /// <summary>Program klasörünü yalnız setup değiştirir; Windows yönetici izni sorar.</summary>
    private static async Task RunSetupAsync(string action, ModelSpec spec)
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppPaths.Setup!, [action, spec.Id])
            { UseShellExecute = false, RedirectStandardError = true, StandardErrorEncoding = System.Text.Encoding.UTF8, WorkingDirectory = Path.GetTempPath() })!;
        var error = await p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        if (p.ExitCode != 0) throw new InvalidOperationException(error.Trim());
    }

    public void Start(string id)
    {
        var spec = ModelSpec.Find(id) ?? throw new InvalidOperationException("Bilinmeyen model.");
        if (IsInstalled(spec) || _cts is not null) return;
        CheckSpace(spec);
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
                await new ModelDownloader(Http).DownloadAsync(spec, DownloadsOf(spec), progress, cts.Token, f => AppPaths.Setup is not null && ModelDownloader.Has(FolderOf(spec), f));
                Log.Info("Model indirildi ve doğrulandı: " + spec.Id);
                if (AppPaths.Setup is not null)
                {
                    _placing = true;
                    Changed?.Invoke(Info());
                    await RunSetupAsync("--motor-koy", spec);
                    Log.Info("Model yerleştirildi: " + FolderOf(spec));
                }
            }
            catch (OperationCanceledException) { _error = "İndirme durduruldu."; }
            catch (Exception e) when (_placing && e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                _error = $"Model indi ama yerine konmadı. {e.Message} Yeniden dene'ye basarsan bir daha inmez.";
                Log.Warn("Model yerleştirilemedi: " + e.Message);
            }
            catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                _error = "İndirilemedi: " + e.Message;
                Log.Warn("Model indirme hatası: " + e.Message);
            }
            finally
            {
                _cts = null;
                _downloadingId = null;
                _placing = false;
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
    public async Task DeleteAsync(string id)
    {
        var spec = ModelSpec.Find(id) ?? throw new InvalidOperationException("Bilinmeyen model.");
        if (_downloadingId == spec.Id) throw new InvalidOperationException("Önce indirmeyi durdur.");
        lock (_gate)
        {
            if (_engineId == spec.Id) { (_engine as IDisposable)?.Dispose(); _engine = null; _engineId = null; }
        }
        try
        {
            if (AppPaths.Setup is not null) await RunSetupAsync("--motor-sil", spec);
            if (Directory.Exists(DownloadsOf(spec))) Directory.Delete(DownloadsOf(spec), recursive: true);
            Log.Info("Model silindi: " + spec.Id);
        }
        finally
        {
            services.ModelChanged(); // izin verilmediyse motor yeniden açılır
            Changed?.Invoke(Info());
        }
    }

    public void Cancel() => _cts?.Cancel();

    public void Dispose()
    {
        Cancel();
        (_engine as IDisposable)?.Dispose();
    }
}

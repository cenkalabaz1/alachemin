using System.Windows.Media;
using System.Windows.Media.Imaging;
using Alachemin.Core.Capture;
using Alachemin.Windows.Capture;

namespace Alachemin.App;

/// <summary>
/// Seçili pencerenin yakalanmasını yönetir. Yakalama yalnız birisi istediği sürece açıktır
/// (önizleme açık ya da çeviri çalışıyor); kimse istemiyorsa durur, oyuna yük bindirmez.
/// </summary>
public sealed class CaptureHub : IDisposable
{
    private static readonly TimeSpan PreviewEvery = TimeSpan.FromMilliseconds(250);
    private const int PreviewMaxWidth = 1280;

    private readonly object _gate = new();
    private readonly HashSet<string> _demand = [];
    private readonly FramePacer _pacer = new();
    private readonly CpuLoad _cpu = new();
    private readonly Timer _cpuTimer;
    private WindowCapture? _capture;
    private DateTime _lastPreviewUtc;
    private int _encoding;
    private volatile Frame? _latest;

    public CaptureHub() =>
        _cpuTimer = new Timer(_ => _pacer.CpuPercent = _cpu.Sample(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

    public WindowInfo? Selected { get; private set; }
    public CaptureStatus Status { get; private set; } = new(CaptureState.Idle);
    public FramePacer Pacer => _pacer;

    /// <summary>Her kare (arka plan iş parçacığı).</summary>
    public event Action<Frame>? FrameArrived;
    public event Action<CaptureStatus>? StatusChanged;
    /// <summary>Önizleme JPEG'i, data URL olarak.</summary>
    public event Action<string>? PreviewReady;

    public bool PreviewOn => HasDemand("preview");

    public void Select(WindowInfo window)
    {
        lock (_gate)
        {
            Selected = window;
            Log.Info($"Kaynak pencere seçildi: \"{window.Title}\" ({window.Process}, {window.Width}×{window.Height})");
            Restart();
        }
    }

    public void SetDemand(string who, bool on)
    {
        lock (_gate)
        {
            var changed = on ? _demand.Add(who) : _demand.Remove(who);
            if (!changed) return;
            if (_demand.Count == 0) StopCapture();
            else if (_capture is null || Status.State is CaptureState.Lost or CaptureState.Failed) Restart();
        }
    }

    private bool HasDemand(string who) { lock (_gate) return _demand.Contains(who); }

    /// <summary>
    /// Tek seferlik işler için güncel kare. Yakalama zaten açıksa son kare (sabit görüntüde yeni kare gelmeyebilir) hemen döner;
    /// kapalıysa kısa süre açılır, ilk kare beklenir ve yeniden kapanır. Süre dolarsa null.
    /// </summary>
    public async Task<Frame?> GrabAsync(TimeSpan timeout)
    {
        if (_capture is not null && _latest is { } live) return live;
        var tcs = new TaskCompletionSource<Frame>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(Frame f) => tcs.TrySetResult(f);
        FrameArrived += Handler;
        var who = "grab-" + Guid.NewGuid().ToString("N"); // aynı anda iki istek birbirinin yakalamasını kapatmasın
        SetDemand(who, true);
        try
        {
            if (_latest is { } now) return now;
            return await Task.WhenAny(tcs.Task, Task.Delay(timeout)) == tcs.Task ? tcs.Task.Result : null;
        }
        finally
        {
            FrameArrived -= Handler;
            SetDemand(who, false);
        }
    }

    private void Restart()
    {
        StopCapture();
        if (Selected is null || _demand.Count == 0) return;
        _pacer.Reset();
        var capture = new WindowCapture(Selected.Handle, _pacer);
        capture.FrameArrived += frame => OnFrame(capture, frame);
        capture.StatusChanged += status => OnStatus(capture, status);
        _capture = capture;
        _ = StartSafelyAsync(capture);
    }

    private async Task StartSafelyAsync(WindowCapture capture)
    {
        try { await capture.RunAsync(); }
        catch (Exception e)
        {
            Log.Error("Yakalama beklenmedik biçimde durdu", e);
            OnStatus(capture, new CaptureStatus(CaptureState.Failed, Message: "Yakalama durdu: " + e.Message));
        }
    }

    private void StopCapture()
    {
        if (_capture is null) return;
        _capture.Dispose();
        _capture = null;
        _latest = null;
        OnStatus(new CaptureStatus(CaptureState.Idle));
    }

    /// <summary>Bırakılmış yakalamadan geç gelen durum ya da kare yenisinin üstüne yazılmaz.</summary>
    private void OnStatus(WindowCapture source, CaptureStatus status)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(source, _capture)) return;
            if (status.State is CaptureState.Lost or CaptureState.Failed) _latest = null;
            OnStatus(status);
        }
    }

    private void OnStatus(CaptureStatus status)
    {
        Status = status;
        if (status.State is CaptureState.Lost or CaptureState.Failed)
            Log.Warn($"Yakalama durumu: {status.State} {status.Message}");
        StatusChanged?.Invoke(status);
    }

    private void OnFrame(WindowCapture source, Frame frame)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(source, _capture)) return;
            _latest = frame;
        }
        FrameArrived?.Invoke(frame);
        if (!PreviewOn || PreviewReady is null) return;
        var now = DateTime.UtcNow;
        if (now - _lastPreviewUtc < PreviewEvery) return;
        if (Interlocked.CompareExchange(ref _encoding, 1, 0) != 0) return;
        _lastPreviewUtc = now;
        try { PreviewReady.Invoke(EncodePreview(frame)); }
        catch (Exception e) // önizleme yalnız görseldir; hatası yakalamayı durdurmaz
        {
            Log.Warn("Önizleme kodlanamadı: " + e.Message);
        }
        finally { Volatile.Write(ref _encoding, 0); }
    }

    /// <summary>Kareyi küçültüp JPEG'e çevirir (yalnız arayüzde göstermek için).</summary>
    public static string EncodePreview(Frame frame)
    {
        var source = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null, frame.Bgra, frame.Stride);
        BitmapSource scaled = source;
        if (frame.Width > PreviewMaxWidth)
        {
            var k = (double)PreviewMaxWidth / frame.Width;
            scaled = new TransformedBitmap(source, new ScaleTransform(k, k));
        }
        var encoder = new JpegBitmapEncoder { QualityLevel = 72 };
        encoder.Frames.Add(BitmapFrame.Create(scaled));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return "data:image/jpeg;base64," + Convert.ToBase64String(stream.GetBuffer(), 0, (int)stream.Length);
    }

    public void Dispose()
    {
        _cpuTimer.Dispose();
        lock (_gate) StopCapture();
    }
}

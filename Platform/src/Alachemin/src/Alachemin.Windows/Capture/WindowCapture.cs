using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Alachemin.Core.Capture;
using Windows.Foundation.Metadata;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using WinRT;

namespace Alachemin.Windows.Capture;

/// <summary>
/// Tek bir pencereyi yakalar.
/// Birincil yol: Windows.Graphics.Capture (GPU, yalnız o pencere; üstündeki katmanımız görüntüye girmez).
/// <see cref="FallbackAfter"/> içinde hiç kare gelmezse PrintWindow ile 5 kare/sn yedek yola geçer.
/// Kareler <see cref="FramePacer"/>'ın izin verdiği sıklıkta CPU'ya kopyalanır; arada kalanların yalnız en yenisi bekletilir.
/// </summary>
public sealed class WindowCapture : IFrameSource
{
    public static readonly TimeSpan FallbackAfter = TimeSpan.FromSeconds(5);
    /// <summary>Çerçevesiz yakalama izni; süreçte bir kez sorulur.</summary>
    private static readonly Lazy<Task<bool>> Borderless = new(RequestBorderlessAsync);
    private static readonly TimeSpan IdleCheck = TimeSpan.FromSeconds(1);
    private const string MinimizedMessage = "Pencere simge durumunda; görüntü için pencereyi aç.";
    private const string SessionType = "Windows.Graphics.Capture.GraphicsCaptureSession";
    private static readonly TimeSpan FallbackInterval = TimeSpan.FromMilliseconds(200);
    private static readonly Guid GraphicsCaptureItemIid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid DxgiDeviceIid = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");

    private readonly IntPtr _hwnd;
    private readonly bool _monitor;
    private readonly FramePacer _pacer;
    private readonly BlackFrameWatch _black = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _signal = new(0, 1);

    /// <summary>Havuzu, oturumu ve bekleyen kareyi korur; kare olayı başka iş parçacığından gelir.</summary>
    private readonly object _sync = new();
    private IDirect3DDevice? _device;
    private IntPtr _d3d;
    private GraphicsCaptureItem? _item;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;
    private Direct3D11CaptureFrame? _pending;
    private SizeInt32 _poolSize;
    private volatile bool _closed;

    public WindowCapture(long handle, FramePacer pacer)
    {
        _hwnd = (IntPtr)handle;
        _pacer = pacer;
        _monitor = !Native.IsWindow(_hwnd) && Overlay.Monitors.TryBounds(handle, out _);
    }

    public event Action<Frame>? FrameArrived;
    public event Action<CaptureStatus>? StatusChanged;
    public CaptureStatus Status { get; private set; } = new(CaptureState.Idle);

    public static bool IsWgcSupported => GraphicsCaptureSession.IsSupported();

    /// <summary>
    /// Yakalamayı <see cref="Dispose"/> çağrılana ya da kaynak kaybolana dek yürütür. Kaynakları yalnız bu döngü
    /// kurar ve bırakır; Dispose yalnız durdurma işareti verir, böylece süren kopyanın altından cihaz çekilmez.
    /// </summary>
    public async Task RunAsync()
    {
        SetStatus(new CaptureStatus(CaptureState.Starting));
        await Task.Run(async () =>
        {
            try { await CaptureAsync(); }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            finally { ReleaseDevice(); }
        });
    }

    private bool SourceAlive => _monitor
        ? Overlay.Monitors.TryBounds((long)_hwnd, out _)
        : Native.IsWindow(_hwnd);

    private bool Minimized => !_monitor && Native.IsIconic(_hwnd);

    private async Task CaptureAsync()
    {
        if (!SourceAlive)
        {
            SetStatus(new CaptureStatus(CaptureState.Lost, Message: "Pencere bulunamadı; kapanmış olabilir."));
            return;
        }
        if (!IsWgcSupported)
        {
            StatusMessageForFallback("Bu Windows sürümü pencere yakalamayı desteklemiyor; yedek yöntem kullanılıyor.");
            await FallbackLoopAsync();
            return;
        }
        try
        {
            await Borderless.Value;
            StartWgc();
        }
        catch (Exception e) when (IsCaptureError(e))
        {
            ReleaseDevice();
            StatusMessageForFallback($"Windows yakalama başlatılamadı ({e.GetType().Name}); yedek yönteme geçiliyor.");
            await FallbackLoopAsync();
            return;
        }
        if (!await WgcLoopAsync()) await FallbackLoopAsync();
    }

    private static bool IsCaptureError(Exception e) =>
        e is COMException or InvalidCastException or ArgumentException or UnauthorizedAccessException or InvalidOperationException;

    // ---------- Windows.Graphics.Capture ----------

    /// <returns>false: hiç kare gelmedi, yedek yönteme geçilmeli.</returns>
    private async Task<bool> WgcLoopAsync()
    {
        var gotFrame = false;
        var waited = TimeSpan.Zero;
        var broken = false;
        while (true)
        {
            if (broken) await Task.Delay(IdleCheck, _stop.Token); // hata sürerse saniyede birden sık denenmez
            bool idle;
            lock (_sync) idle = _pending is null;
            var wait = broken ? TimeSpan.Zero : idle ? IdleCheck : _pacer.Remaining(DateTime.UtcNow);
            var signaled = await _signal.WaitAsync(wait, _stop.Token);

            // Kapanma olayı her zaman gelmiyor (ölçüldü): sabit görüntüde saniyede bir pencereye de bakılır.
            if (_closed || ((broken || !signaled) && !SourceAlive))
            {
                SetStatus(new CaptureStatus(CaptureState.Lost, "wgc", "Kaynak pencere kapandı."));
                return true;
            }

            try
            {
                // Ekran kartı sürücüsü sıfırlandıysa bu cihazdan bir daha kare gelmez: baştan kurulur.
                if (broken || (!signaled && idle && DeviceRemoved()))
                {
                    ReleaseDevice();
                    StartWgc();
                    broken = false;
                    continue;
                }

                if (idle && !signaled)
                {
                    if (gotFrame) continue;
                    if (Minimized)
                    {
                        // Simge durumunda kare gelmez; bekleme süresi işlemez, pencere açılınca yakalama kendiliğinden sürer.
                        if (Status.Message != MinimizedMessage) SetStatus(Status with { Message = MinimizedMessage });
                        continue;
                    }
                    waited += IdleCheck;
                    if (waited < FallbackAfter) continue;
                    StatusMessageForFallback("Windows yakalamadan kare gelmedi; yedek yönteme geçildi.");
                    ReleaseDevice();
                    return false;
                }

                if (await TakeAsync() is not { } frame) continue;
                gotFrame = true;
                if (Status.Message == MinimizedMessage) SetStatus(Status with { Message = BlackMessage });
                Deliver(frame);
            }
            catch (OutOfMemoryException)
            {
                // Bellek sınırı doldu: bu kare atlanır, uygulama kapanmaz.
            }
            catch (Exception e) when (IsCaptureError(e))
            {
                broken = true;
            }
        }
    }

    /// <summary>Bekleyen son kareyi, sırası geldiyse belleğe alır.</summary>
    private async Task<Frame?> TakeAsync()
    {
        Direct3D11CaptureFrame frame;
        lock (_sync)
        {
            if (_pending is null || !_pacer.ShouldTake(DateTime.UtcNow)) return null;
            frame = _pending;
            _pending = null;
        }
        using (frame)
        {
            var content = frame.ContentSize;
            // Simge durumuna inerken gelen küçücük kare görüntü değildir.
            if (content.Width <= 0 || content.Height <= 0 || Minimized) return null;
            if (content.Width != _poolSize.Width || content.Height != _poolSize.Height)
            {
                // Havuz yeniden boyutlanınca Windows sabit görüntüyü tekrar göndermiyor (ölçüldü);
                // yeni oturum ise ilk kareyi her zaman gönderir.
                StartSession(content);
                return null;
            }
            using var surface = frame.Surface;
            using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(surface, BitmapAlphaMode.Premultiplied);
            return ToFrame(bitmap, content.Width, content.Height);
        }
    }

    private static async Task<bool> RequestBorderlessAsync()
    {
        // Windows 11: sarı yakalama çerçevesini kaldırmak için izin istenir; reddedilirse çerçeve kalır, sorun değil.
        if (!ApiInformation.IsPropertyPresent(SessionType, nameof(GraphicsCaptureSession.IsBorderRequired))) return false;
        try
        {
            var access = await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless);
            return access == global::Windows.Security.Authorization.AppCapabilityAccess.AppCapabilityAccessStatus.Allowed;
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException) { return false; }
    }

    private void StartWgc()
    {
        _stop.Token.ThrowIfCancellationRequested();
        (_device, _d3d) = CreateDevice();
        _item = CreateItem(_hwnd, _monitor);
        _item.Closed += OnClosed;
        var size = _item.Size;
        StartSession(new SizeInt32(Math.Max(1, size.Width), Math.Max(1, size.Height)));
    }

    private void StartSession(SizeInt32 size)
    {
        StopSession();
        lock (_sync)
        {
            _poolSize = size;
            // 3 yüzey: biri kopyalanırken biri bekler, biri de Windows'a boş kalır.
            _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, size);
            _session = _pool.CreateCaptureSession(_item);
            if (ApiInformation.IsPropertyPresent(SessionType, nameof(GraphicsCaptureSession.IsCursorCaptureEnabled)))
                _session.IsCursorCaptureEnabled = false;
            if (Borderless.Value.Result) _session.IsBorderRequired = false;
            _pool.FrameArrived += OnWgcFrame;
            _session.StartCapture();
        }
        SetStatus(new CaptureStatus(CaptureState.Running, "wgc", BlackMessage, size.Width, size.Height));
    }

    private void OnClosed(GraphicsCaptureItem _, object __)
    {
        _closed = true;
        Signal();
    }

    /// <summary>
    /// Yalnız en yeni kareyi elde tutar. Windows görüntü değişmedikçe kare göndermez; sırası gelmeyen kare atılırsa
    /// ve sahne donarsa ekrandaki son altyazı hiç okunmazdı.
    /// </summary>
    private void OnWgcFrame(Direct3D11CaptureFramePool pool, object _)
    {
        lock (_sync)
        {
            if (!Equals(pool, _pool)) return;
            try
            {
                while (pool.TryGetNextFrame() is { } frame)
                {
                    _pending?.Dispose();
                    _pending = frame;
                }
            }
            catch (Exception e) when (IsCaptureError(e))
            {
                return; // cihaz kaybı: döngü saniyelik denetimde görür ve yeniden kurar
            }
        }
        Signal();
    }

    private void Signal()
    {
        try { if (_signal.CurrentCount == 0) _signal.Release(); }
        catch (SemaphoreFullException) { } // iki olay aynı anda: işaret zaten verildi
    }

    private void StopSession()
    {
        lock (_sync)
        {
            if (_pool is not null) _pool.FrameArrived -= OnWgcFrame;
            _pending?.Dispose();
            _session?.Dispose();
            _pool?.Dispose();
            _pending = null;
            _session = null;
            _pool = null;
        }
    }

    private void ReleaseDevice()
    {
        StopSession();
        if (_item is not null) _item.Closed -= OnClosed;
        _item = null;
        _device?.Dispose();
        _device = null;
        if (_d3d != IntPtr.Zero) Marshal.Release(_d3d);
        _d3d = IntPtr.Zero;
    }

    private unsafe bool DeviceRemoved()
    {
        if (_d3d == IntPtr.Zero) return false;
        const int getDeviceRemovedReason = 39; // ID3D11Device sanal tablosundaki sıra
        var call = (delegate* unmanaged[Stdcall]<IntPtr, int>)(*(void***)_d3d)[getDeviceRemovedReason];
        return call(_d3d) < 0;
    }

    private static Frame ToFrame(SoftwareBitmap bitmap, int contentWidth, int contentHeight)
    {
        var fullStride = bitmap.PixelWidth * 4;
        var all = GC.AllocateUninitializedArray<byte>(fullStride * bitmap.PixelHeight);
        bitmap.CopyToBuffer(all.AsBuffer());
        var width = Math.Min(contentWidth, bitmap.PixelWidth);
        var height = Math.Min(contentHeight, bitmap.PixelHeight);
        if (width == bitmap.PixelWidth && height == bitmap.PixelHeight)
            return new Frame(width, height, fullStride, all, DateTime.UtcNow);

        // İçerik yüzeyden küçük: yalnız içerik bölgesini al.
        var stride = width * 4;
        var cropped = GC.AllocateUninitializedArray<byte>(stride * height);
        for (var y = 0; y < height; y++)
            Buffer.BlockCopy(all, y * fullStride, cropped, y * stride, stride);
        return new Frame(width, height, stride, cropped, DateTime.UtcNow);
    }

    private static (IDirect3DDevice Device, IntPtr D3d) CreateDevice()
    {
        const int hardware = 1, warp = 5;
        const uint bgraSupport = 0x20;
        var hr = Native.D3D11CreateDevice(IntPtr.Zero, hardware, IntPtr.Zero, bgraSupport, IntPtr.Zero, 0, 7, out var d3d, out _, out var context);
        if (hr < 0) hr = Native.D3D11CreateDevice(IntPtr.Zero, warp, IntPtr.Zero, bgraSupport, IntPtr.Zero, 0, 7, out d3d, out _, out context);
        Marshal.ThrowExceptionForHR(hr);
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d3d, in DxgiDeviceIid, out var dxgi));
            try
            {
                Marshal.ThrowExceptionForHR(Native.CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var inspectable));
                try
                {
                    var device = MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
                    Marshal.AddRef(d3d);
                    return (device, d3d);
                }
                finally { Marshal.Release(inspectable); }
            }
            finally { Marshal.Release(dxgi); }
        }
        finally
        {
            Marshal.Release(context);
            Marshal.Release(d3d);
        }
    }

    private static GraphicsCaptureItem CreateItem(IntPtr hwnd, bool monitor)
    {
        var factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        var interop = factory.AsInterface<IGraphicsCaptureItemInterop>();
        var iid = GraphicsCaptureItemIid;
        var pointer = monitor ? interop.CreateForMonitor(hwnd, ref iid) : interop.CreateForWindow(hwnd, ref iid);
        try { return MarshalInterface<GraphicsCaptureItem>.FromAbi(pointer); }
        finally { Marshal.Release(pointer); }
    }

    // ---------- PrintWindow yedeği ----------

    private async Task FallbackLoopAsync()
    {
        // Yedek yöntem (PrintWindow) yalnız pencerede çalışır; ekran yakalamada Windows yakalaması şart.
        if (_monitor) { SetStatus(new CaptureStatus(CaptureState.Lost, Message: "Ekran yakalanamadı (Windows yakalaması başlamadı). Ekranı yeniden seç ya da pencere seç.")); return; }
        using var grabber = new PrintWindowGrabber(_hwnd);
        var reported = false;
        while (!_stop.IsCancellationRequested)
        {
            if (!Native.IsWindow(_hwnd))
            {
                SetStatus(new CaptureStatus(CaptureState.Lost, "printwindow", "Kaynak pencere kapandı."));
                return;
            }
            if (_pacer.ShouldTake(DateTime.UtcNow))
            {
                var frame = grabber.Grab();
                if (frame is not null)
                {
                    if (!reported)
                    {
                        reported = true;
                        SetStatus(Status with { State = CaptureState.Fallback, Method = "printwindow", Width = frame.Width, Height = frame.Height });
                    }
                    Deliver(frame);
                }
            }
            await Task.Delay(FallbackInterval, _stop.Token);
        }
    }

    // ---------- ortak ----------

    private string BlackMessage => _black.IsBlack
        ? "Pencere simsiyah görünüyor. Korumalı içerik olabilir ya da pencere küçültülmüş olabilir."
        : "";

    private void Deliver(Frame frame)
    {
        if (_stop.IsCancellationRequested) return;
        if (_black.Observe(frame))
        {
            SetStatus(Status with { Message = BlackMessage });
        }
        FrameArrived?.Invoke(frame);
    }

    private void StatusMessageForFallback(string message) =>
        SetStatus(new CaptureStatus(CaptureState.Fallback, "printwindow", message));

    private void SetStatus(CaptureStatus status)
    {
        Status = status;
        StatusChanged?.Invoke(status);
    }

    /// <summary>Durdurma işareti verir; kaynakları <see cref="RunAsync"/> döngüsü bırakır.</summary>
    public void Dispose() => _stop.Cancel();
}

/// <summary>PrintWindow ile pencerenin istemci alanını DIB'e çizer. Yavaş ama korumasız pencerelerde her yerde çalışır.</summary>
internal sealed class PrintWindowGrabber(IntPtr hwnd) : IDisposable
{
    private IntPtr _dc, _bitmap, _bits, _old;
    private int _width, _height;

    public Frame? Grab()
    {
        if (!Native.GetClientRect(hwnd, out var rect)) return null;
        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        if (width <= 0 || height <= 0) return null;
        if (width != _width || height != _height) Allocate(width, height);
        if (_bitmap == IntPtr.Zero) return null; // GDI belleği yetmedi; sonraki turda yeniden denenir

        const uint clientOnly = 1;
        if (!Native.PrintWindow(hwnd, _dc, clientOnly | Native.PW_RENDERFULLCONTENT)) return null;
        var stride = width * 4;
        var bytes = GC.AllocateUninitializedArray<byte>(stride * height);
        Marshal.Copy(_bits, bytes, 0, bytes.Length);
        return new Frame(width, height, stride, bytes, DateTime.UtcNow);
    }

    private void Allocate(int width, int height)
    {
        Free();
        var screen = Native.GetDC(IntPtr.Zero);
        try
        {
            _dc = Native.CreateCompatibleDC(screen);
            var info = new Native.BITMAPINFO
            {
                bmiHeader = new Native.BITMAPINFOHEADER
                {
                    biSize = Marshal.SizeOf<Native.BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // üstten alta
                    biPlanes = 1,
                    biBitCount = 32,
                },
            };
            _bitmap = Native.CreateDIBSection(screen, ref info, 0, out _bits, IntPtr.Zero, 0);
            if (_bitmap == IntPtr.Zero) { Native.DeleteDC(_dc); _dc = IntPtr.Zero; return; }
            _old = Native.SelectObject(_dc, _bitmap);
            (_width, _height) = (width, height);
        }
        finally { Native.ReleaseDC(IntPtr.Zero, screen); }
    }

    private void Free()
    {
        if (_dc != IntPtr.Zero)
        {
            Native.SelectObject(_dc, _old);
            Native.DeleteDC(_dc);
        }
        if (_bitmap != IntPtr.Zero) Native.DeleteObject(_bitmap);
        _dc = _bitmap = _bits = _old = IntPtr.Zero;
        _width = _height = 0;
    }

    public void Dispose() => Free();
}

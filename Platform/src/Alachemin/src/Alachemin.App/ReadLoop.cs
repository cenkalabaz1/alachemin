using System.Diagnostics;
using Alachemin.Core.Capture;
using Alachemin.Core.Reading;

namespace Alachemin.App;

/// <summary>
/// Kare → altyazı alanını kırp → imza → (gerekirse) OCR. Aynı anda tek okuma yapılır (<see cref="FrameGate{T}"/>);
/// meşgulken atlanan SON kare okuma bitince hemen okunur, 15 sn'yi aşan okuma bırakılır. Okuma süresi kare hızı ayarlayıcısına bildirilir.
/// </summary>
public sealed class ReadLoop : IDisposable
{
    /// <summary>Bu yüksekliğin altındaki kırpıntı OCR'dan önce 2 kat büyütülür.</summary>
    private const int UpscaleBelowHeight = 160;

    private readonly CaptureHub _capture;
    private readonly ITextReader _reader;
    private readonly Func<Alachemin.Core.Geometry.NormRect> _area;
    private readonly ReadScheduler _scheduler = new();
    private readonly FrameGate<Frame> _gate = new();
    private readonly DeepReadPolicy _deep = new();
    private static readonly TimeSpan AgainAfter = TimeSpan.FromMilliseconds(150);
    private volatile bool _running;
    private int _again;
    private volatile bool _areaChanged;

    public ReadLoop(CaptureHub capture, ITextReader reader, Func<Alachemin.Core.Geometry.NormRect> area)
    {
        _capture = capture;
        _reader = reader;
        _area = area;
    }

    /// <param name="Lines">Okunan satırlar (boş olabilir: alanda yazı yok).</param>
    public event Action<IReadOnlyList<OcrLine>, ReadReason, long>? Read;

    public bool IsRunning => _running;

    public void Start()
    {
        if (_running) return;
        if (!_reader.IsAvailable) throw new InvalidOperationException(_reader.UnavailableReason);
        _running = true;
        _scheduler.Reset();
        _gate.Reset();
        _deep.Reset();
        Volatile.Write(ref _again, 0);
        _capture.FrameArrived += OnFrame;
        _capture.SetDemand("reader", true);
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        _capture.FrameArrived -= OnFrame;
        _capture.SetDemand("reader", false);
        _gate.Reset();
    }

    /// <summary>Alan değişti: bir sonraki kare kesin okunur.</summary>
    public void AreaChanged() => _areaChanged = true; // zamanlayıcıya yalnız okuma iş parçacığı dokunur

    /// <summary>Dinleyicinin kararı yarım kaldı: görüntü değişmese de bir kez daha okunur (yeni kare gelmezse aynı kare).</summary>
    public void ReadAgain() => Volatile.Write(ref _again, 1);

    private void OnFrame(Frame frame)
    {
        var now = DateTime.UtcNow;
        // Bekçi: okuma 15 sn'den uzun sürdüyse takıldı sayılır, bırakılır ve döngü sürer (geç sonucu atılır).
        if (_gate.AbandonIfStuck(now)) Log.Warn("Okuma 15 sn'yi aştı; takıldı sayıldı, bırakıldı");
        var ticket = _gate.TryBegin(frame, now);
        if (ticket == 0) return; // meşgul: kare "son atlanan" olarak saklandı, okuma bitince hemen okunur
        _ = Task.Run(() => RunAsync(frame, ticket));
    }

    private async Task RunAsync(Frame frame, long ticket)
    {
        while (true)
        {
            try { await ProcessAsync(frame, ticket); }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Log.Warn("Okuma hatası: " + e.Message);
                _scheduler.Reset(); // okunamayan kare "okundu" sayılmasın: sabit altyazı bir sonraki karede yeniden denenir
            }
            if (!_gate.Finish(ticket, DateTime.UtcNow, out var next, out var nextTicket)) return;
            if (next is null)
            {
                if (Volatile.Read(ref _again) == 0) return;
                await Task.Delay(AgainAfter); // kapı açık: bu arada gelen yeni kare isteği üstlenir
                if (!_running || Volatile.Read(ref _again) == 0) return;
                nextTicket = _gate.TryBegin(frame, DateTime.UtcNow);
                if (nextTicket == 0) return;
                next = frame;
            }
            frame = next;
            ticket = nextTicket;
        }
    }

    private async Task ProcessAsync(Frame frame, long ticket)
    {
        if (_areaChanged) { _areaChanged = false; _scheduler.Reset(); }
        var crop = ImageOps.Crop(frame, _area());
        var reason = _scheduler.Decide(RegionSignature.Of(crop));
        if (Interlocked.Exchange(ref _again, 0) == 1 && reason == ReadReason.None) reason = ReadReason.Settling;
        if (reason == ReadReason.None) return;

        var watch = Stopwatch.StartNew();
        var input = crop.Height < UpscaleBelowHeight ? ImageOps.Scale(crop, 2) : crop;
        var lines = await _reader.ReadAsync(input);
        if (lines.Count == 0)
        {
            // Karmaşık arka planda düz okuma boş dönebilir: yalnız açık renkli yazıyla bir kez daha dene.
            lines = await _reader.ReadAsync(ImageOps.BrightTextOnly(input));
        }
        // Görüntü değişmesine rağmen her 3. ardışık boş okumada, vazgeçmeden önce büyütülmüş "derin" okuma.
        var changed = reason is ReadReason.Changed or ReadReason.First;
        if (_deep.Record(changed, lines.Count == 0))
        {
            lines = await _reader.ReadAsync(ImageOps.Scale(crop, crop.Height < UpscaleBelowHeight ? 3 : 2));
            if (lines.Count > 0) _deep.Reset();
        }
        watch.Stop();
        if (!_gate.IsCurrent(ticket)) return; // bu arada takıldı sayılıp bırakıldı: eski sonuç atılır
        _capture.Pacer.LastWork = watch.Elapsed;
        Read?.Invoke(lines, reason, watch.ElapsedMilliseconds);
    }

    public void Dispose() => Stop();
}

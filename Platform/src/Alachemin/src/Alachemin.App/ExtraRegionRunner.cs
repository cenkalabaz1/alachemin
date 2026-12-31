using Alachemin.Core.Pipeline;
using Alachemin.Core.Reading;
using Frame = Alachemin.Core.Capture.Frame;

namespace Alachemin.App;

/// <summary>
/// "Sürekli" ek alanları okur (WP-H, spec §5 RegionWatcher): her alanın kendi imza karşılaştırıcısı ve kararlılaştırıcısı vardır;
/// ana alandan seyrek (en çok 1,5 sn'de bir) okunur. Yeni metin bağlamsız (TranslateOnce) çevrilir ve <c>show</c> ile
/// bildirilir; metin kalkınca <c>show(…, null)</c>. Ana okuma döngüsünden bağımsızdır; OCR motoru ortak ve kendi içinde sıralıdır.
/// </summary>
public sealed class ExtraRegionRunner : IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);
    private const int UpscaleBelowHeight = 160;

    private sealed class State(ExtraRegion region)
    {
        public ExtraRegion Region { get; } = region;
        public SubtitleStabilizer Stabilizer { get; } = new();
        public ReadScheduler Scheduler { get; } = new();
        public Dictionary<long, string> Done { get; } = [];
        public DateTime Last;
        public volatile bool Busy;
    }

    private readonly CaptureHub _capture;
    private readonly ITextReader _reader;
    private readonly Func<IReadOnlyList<ExtraRegion>> _regions;
    private readonly Func<string, Task<string>> _translate;
    private readonly Action<int, ExtraRegion, string?> _show;
    private readonly Dictionary<int, State> _states = [];
    private readonly Lock _lock = new();
    private bool _running;

    /// <param name="show">(sıra, alan, çeviri ya da null = kutuyu kaldır); herhangi bir iş parçacığından çağrılır.</param>
    public ExtraRegionRunner(CaptureHub capture, ITextReader reader, Func<IReadOnlyList<ExtraRegion>> regions,
        Func<string, Task<string>> translate, Action<int, ExtraRegion, string?> show)
    {
        _capture = capture;
        _reader = reader;
        _regions = regions;
        _translate = translate;
        _show = show;
    }

    public void Start()
    {
        if (_running) return;
        _running = true;
        _capture.FrameArrived += OnFrame;
        _capture.SetDemand("regions", true);
    }

    public void Stop()
    {
        if (!_running) return;
        _capture.FrameArrived -= OnFrame;
        _capture.SetDemand("regions", false);
        lock (_lock)
        {
            _running = false;
            foreach (var (i, st) in _states) _show(i, st.Region, null);
            _states.Clear();
        }
    }

    private void OnFrame(Frame frame)
    {
        var regions = _regions();
        var now = DateTime.UtcNow;
        List<(int Index, State State)> due = [];
        lock (_lock)
        {
            if (!_running) return;
            // Silinen/kipi değişen/yeri değişen alanın durumu atılır (kutusu kaldırılır).
            foreach (var i in _states.Keys.ToList())
            {
                var st = _states[i];
                if (i < regions.Count && regions[i].Mode == ExtraRegionMode.Continuous && regions[i] == st.Region) continue;
                _states.Remove(i);
                _show(i, st.Region, null);
            }
            for (var i = 0; i < regions.Count; i++)
            {
                if (regions[i].Mode != ExtraRegionMode.Continuous) continue;
                if (!_states.TryGetValue(i, out var st)) _states[i] = st = new State(regions[i]);
                if (st.Busy || now - st.Last < Every) continue;
                st.Busy = true;
                st.Last = now;
                due.Add((i, st));
            }
        }
        foreach (var (i, st) in due) _ = Task.Run(() => ProcessAsync(i, st, frame));
    }

    private async Task ProcessAsync(int index, State st, Frame frame)
    {
        var translating = false;
        try
        {
            var region = st.Region;
            var crop = ImageOps.Crop(frame, region.Area);
            var reason = st.Scheduler.Decide(RegionSignature.Of(crop));
            // Karar yarımsa (nokta ile bitmeyen metin, kalkan metin) sabit görüntüde de okunur; yoksa 20 × 1,5 sn beklenirdi.
            if (reason == ReadReason.None)
            {
                lock (_lock) if (!st.Stabilizer.NeedsRead) return;
                reason = ReadReason.Settling;
            }
            var input = crop.Height < UpscaleBelowHeight ? ImageOps.Scale(crop, 2) : crop;
            var lines = await _reader.ReadAsync(input);
            if (lines.Count == 0) lines = await _reader.ReadAsync(ImageOps.BrightTextOnly(input));
            var text = TextTools.JoinLines(BlockGrouper.InReadingOrder(lines));
            text = TextTools.IsNoise(text) ? "" : TextTools.RepairOcr(text);
            var changed = reason is ReadReason.Changed or ReadReason.First;
            IReadOnlyList<StabilizerEvent> events;
            lock (_lock) events = st.Stabilizer.Observe(text, DateTime.UtcNow, changed);
            foreach (var e in events)
            {
                switch (e.Kind)
                {
                    case StabilizerEventKind.Cleared:
                        if (!ShowIfCurrent(index, st, null)) return;
                        break;
                    case StabilizerEventKind.Restored when st.Done.TryGetValue(e.Id, out var old):
                        if (!ShowIfCurrent(index, st, old)) return;
                        break;
                    default:
                        var source = e.Speaker is null ? e.Text : e.Speaker + ": " + e.Text;
                        translating = true;
                        var target = await _translate(source);
                        translating = false;
                        if (st.Done.Count > 16) st.Done.Clear(); // yalnız 1,5 sn içinde geri gelen metin için gerekir
                        st.Done[e.Id] = target;
                        if (!ShowIfCurrent(index, st, target)) return;
                        break;
                }
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log.Warn($"Ek alan {index + 1} okunamadı/çevrilemedi: {e.Message}");
            if (!translating) return;
            // Metin "gösterildi" sayılmıştı: ekranda durdukça bir daha denenmezdi. Kısa aradan sonra baştan okunur.
            ShowIfCurrent(index, st, null);
            lock (_lock)
            {
                st.Stabilizer.Reset();
                st.Scheduler.Reset();
                st.Last = DateTime.UtcNow + RetryAfter - Every;
            }
        }
        finally { st.Busy = false; }
    }

    /// <summary>Denetim ve gösterme aynı kilitte: durdurma araya girip ekranda sahipsiz kutu bırakamaz.</summary>
    private bool ShowIfCurrent(int index, State st, string? text)
    {
        lock (_lock)
        {
            if (!_running || !_states.TryGetValue(index, out var cur) || !ReferenceEquals(cur, st)) return false;
            _show(index, st.Region, text);
            return true;
        }
    }

    public void Dispose() => Stop();
}

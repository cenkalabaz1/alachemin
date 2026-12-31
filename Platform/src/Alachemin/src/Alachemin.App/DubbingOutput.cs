using Alachemin.Core.Dubbing;
using Alachemin.Core.Pipeline;
using Alachemin.Core.Settings;
using Alachemin.Windows.Speech;

namespace Alachemin.App;

/// <summary>
/// Hazır olan her yeni çeviriyi Windows sesiyle okur (spec §10, SONRA-PATCH 2). Satır başına konuşmacıya göre ses
/// seçilir, sayılar yazıyla okunur. En çok 3 satır bekler; bekleyenler çalan sürerken önceden sentezlenir.
/// "Yeni satır eskisini kessin" açıkken (varsayılan) yeni satır bekleyenleri siler ve çalanı keser; kapalıyken çalan
/// bitene kadar dokunulmaz. Aynı satır (aynı numara, aynı çeviri) tekrar okunmaz. Altyazı ekrandan kalkınca okuma kesilmez.
/// </summary>
public sealed class DubbingOutput : IDisposable
{
    private sealed class Line(string text, string? voiceId, DubbingSettings options)
    {
        public string Text { get; } = text;
        public string? VoiceId { get; } = voiceId;
        public DubbingSettings Options { get; } = options;
        public CancellationTokenSource Cts { get; } = new();
        public Task<SpeechClip?>? Clip { get; set; }
    }

    private readonly AppServices _services;
    private readonly Lazy<WindowsSpeaker> _speaker = new(() => new WindowsSpeaker("tr-TR"));
    private readonly SpeechQueue<Line> _queue = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _life = new();
    private readonly object _sync = new();
    private Line? _playing;
    private Task? _worker;
    private long _lastId;
    private string? _lastText;
    private bool _demo;

    public DubbingOutput(AppServices services)
    {
        _services = services;
        _services.Subtitle += OnSubtitle;
        _services.SessionRunningChanged += OnSessionRunning;
        _services.UiStateChanged += OnUiState;
    }

    /// <summary>Durdur'a basılınca sıradaki eski satırlar okunmaya devam etmez. Deneme modu kendiliğinden bittiği için son satırı tamamlanır.</summary>
    private void OnSessionRunning(bool running)
    {
        if (running) _demo = _services.DemoRunning;
        else if (!_demo) Stop();
    }

    private void OnUiState()
    {
        if (_services.Paused) Stop();
    }

    public WindowsSpeaker Speaker => _speaker.Value;

    public async Task<object?> InfoAsync()
    {
        var options = _services.Settings.DubbingOptions;
        var voices = WindowsSpeaker.AllVoices();
        IReadOnlyList<AudioDeviceInfo> devices;
        try { devices = await Task.Run(WindowsSpeaker.AudioDevicesAsync); }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            Log.Warn("Dublaj: ses cihazları listelenemedi: " + e.Message);
            devices = [];
        }
        // Bilinen konuşmacılar: son geçmişteki adlar + elle eşlenmiş olanlar.
        var speakers = _services.History.Snapshot().Select(e => e.Speaker).Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => DubbingSettings.SpeakerKey(n)).Concat(options.SpeakerVoices.Keys)
            .Distinct().Take(DubbingSettings.MaxSpeakers).ToArray();
        return new
        {
            on = _services.Settings.Dubbing,
            available = Speaker.IsAvailable,
            voice = Speaker.Voice?.Name,
            reason = Speaker.UnavailableReason,
            voices = voices.Select(v => new { id = v.Id, name = $"{v.Name} ({v.Language})" }).ToArray(),
            turkishVoices = Speaker.TurkishVoiceIds().Count,
            devices = devices.Select(d => new { id = d.Id, name = d.Name }).ToArray(),
            deviceMissing = options.DeviceId.Length > 0 && devices.All(d => d.Id != options.DeviceId),
            speakers,
            options,
        };
    }

    private void OnSubtitle(SubtitleState s)
    {
        if (!_services.Settings.Dubbing || s.Status != SubtitleStatus.Ready || string.IsNullOrWhiteSpace(s.Target)) return;
        if (s.Id == _lastId && s.Target == _lastText) return;
        _lastId = s.Id;
        _lastText = s.Target;
        var speaker = s.Speaker ?? TextTools.SplitSpeaker(s.Target).Speaker;
        Log.Info($"Dublaj: okunuyor #{s.Id}");
        Say(s.Target, speaker, forceInterrupt: false);
    }

    /// <summary>Metni sıraya koyar. <paramref name="forceInterrupt"/> (Dinle düğmesi) ayardan bağımsız keser.</summary>
    public void Say(string text, string? speaker = null, bool forceInterrupt = true)
    {
        var spoken = SpeechText.Prepare(text);
        if (spoken is null || !Speaker.IsAvailable) return;
        var options = _services.Settings.DubbingOptions;
        var installed = WindowsSpeaker.AllVoices().Select(v => v.Id).ToArray();
        var line = new Line(spoken, VoiceChooser.Choose(options, speaker, installed, Speaker.TurkishVoiceIds()), options);

        // Sentez hemen başlar: çalan satır sürerken sıradakiler hazırlanır. Kuyruğa girmeden atanır; okuyan iş parçacığı
        // satırı girer girmez alabilir.
        line.Clip = Task.Run(() => Speaker.SynthesizeAsync(line.Text, line.VoiceId, line.Options, line.Cts.Token));
        SpeechQueue<Line>.Offered offered;
        lock (_sync)
        {
            offered = _queue.Offer(line, forceInterrupt || options.InterruptOnNew);
            if (offered.CutPlaying) _playing?.Cts.Cancel();
        }
        foreach (var dropped in offered.Dropped) Discard(dropped);

        EnsureWorker();
        _wake.Release();
    }

    private static void Discard(Line line)
    {
        line.Cts.Cancel();
        line.Clip?.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result?.Dispose(); else _ = t.Exception; }, TaskScheduler.Default);
    }

    private void EnsureWorker()
    {
        lock (_sync) _worker ??= Task.Run(WorkAsync);
    }

    private async Task WorkAsync()
    {
        var ct = _life.Token;
        try
        {
            while (true)
            {
                await _wake.WaitAsync(ct);
                while (true)
                {
                    Line? line;
                    lock (_sync)
                    {
                        if (!_queue.TryTake(out line)) break;
                        _playing = line;
                    }
                    DuckStart(line);
                    await PlayAsync(line, ct);
                    lock (_sync) _playing = null;
                }
                DuckEnd(); // sıra boşaldı: kısa bir gecikmeyle oyun sesi geri açılır (satırlar arası inip çıkmasın)
            }
        }
        catch (OperationCanceledException) { /* kapanış */ }
    }

    private Timer? _restoreTimer;

    /// <summary>Dublaj konuşmaya başlarken (ayar açıksa) oyunun ses oturumunu kısar. Hata dublajı durdurmaz.</summary>
    private void DuckStart(Line line)
    {
        _restoreTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        var o = _services.Settings.DubbingOptions;
        if (!o.DuckGame) return;
        try
        {
            lock (_sync) // Stop() ile yarışmasın: iptal edilmiş satır için oyun sesi yeniden kısılmaz
                if (!line.Cts.IsCancellationRequested) _services.Ducker.Duck(o.DuckPercent);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Log.Warn("Oyun sesi kısılamadı: " + e.Message); }
    }

    private void DuckEnd()
    {
        if (!_services.Ducker.IsDucked) return;
        _restoreTimer ??= new Timer(_ => _services.RestoreGameVolume());
        _restoreTimer.Change(500, Timeout.Infinite);
    }

    private async Task PlayAsync(Line line, CancellationToken life)
    {
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            using var clip = await line.Clip!;
            if (clip is null) return;
            using var link = CancellationTokenSource.CreateLinkedTokenSource(line.Cts.Token, life);
            await Speaker.PlayAsync(clip, line.Options.DeviceId, link.Token, Log.Warn);
            Log.Info($"Dublaj: okundu ({line.Text.Length} harf, {watch.ElapsedMilliseconds} ms)");
        }
        catch (OperationCanceledException) { Log.Info("Dublaj: yeni satır geldi, okuma kesildi"); }
        catch (Exception e) when (e is not OutOfMemoryException) // süzülen hata okuyan görevi bitirir, dublaj yeniden açılana dek susardı
        {
            Log.Warn("Dublaj hatası: " + e.Message);
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            foreach (var l in _queue.Clear()) Discard(l);
            _playing?.Cts.Cancel();
        }
        if (_speaker.IsValueCreated) Speaker.Stop();
        _lastText = null; // yeniden başlayınca aynı satır yine okunur
        _restoreTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        _services.RestoreGameVolume();
    }

    public void Dispose()
    {
        _services.Subtitle -= OnSubtitle;
        _services.SessionRunningChanged -= OnSessionRunning;
        _services.UiStateChanged -= OnUiState;
        Stop();
        _life.Cancel();
        _worker?.Wait(TimeSpan.FromSeconds(1)); // oynatıcı kullanımdayken kapatılmasın
        _restoreTimer?.Dispose();
        if (_speaker.IsValueCreated) Speaker.Dispose();
    }
}

using Alachemin.Core.Settings;
using Windows.Devices.Enumeration;
using Windows.Media.Core;
using Windows.Media.Devices;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;

namespace Alachemin.Windows.Speech;

public sealed record VoiceInfo(string Id, string Name, string Language);

public sealed record AudioDeviceInfo(string Id, string Name);

/// <summary>Sentezlenmiş, henüz çalınmamış ses (bir sonraki satır çalan sürerken hazırlanır).</summary>
public sealed class SpeechClip : IDisposable
{
    internal SpeechClip(SpeechSynthesisStream stream) => Stream = stream;
    internal SpeechSynthesisStream Stream { get; }
    public void Dispose() => Stream.Dispose();
}

/// <summary>
/// Windows'un yerleşik konuşma sentezi (WinRT SpeechSynthesizer + MediaPlayer). İnternet ya da indirme gerekmez.
/// Hedef dilde ses yoksa <see cref="IsAvailable"/> false ve <see cref="UnavailableReason"/> nasıl kurulacağını söyler.
/// Sentez ile çalma ayrıdır: kuyruk, sıradaki satırı çalan sürerken sentezleyebilir (spec §10 "Kuyruk").
/// Ses seviyesi/hız/perde sentezleyicinin seçenekleriyle, çıkış cihazı <see cref="MediaPlayer.AudioDevice"/> ile verilir.
/// </summary>
public sealed class WindowsSpeaker : IDisposable
{
    private readonly SpeechSynthesizer _synth = new();
    private readonly MediaPlayer _player = new() { AudioCategory = MediaPlayerAudioCategory.Speech };
    private readonly SemaphoreSlim _synthGate = new(1, 1);
    private readonly SemaphoreSlim _playGate = new(1, 1);
    private TaskCompletionSource? _playing;
    private string? _deviceApplied; // en son uygulanan cihaz kimliği ("" = varsayılan; null = sonraki satırda yeniden denenir)
    private bool _deviceMissing;    // kayıtlı cihazın yokluğu günlüğe yazıldı
    private readonly VoiceInformation? _defaultVoice;

    public WindowsSpeaker(string language = "tr-TR")
    {
        Language = language;
        var all = SpeechSynthesizer.AllVoices;
        var voice = all.FirstOrDefault(v => v.Language.Equals(language, StringComparison.OrdinalIgnoreCase))
                    ?? all.FirstOrDefault(v => v.Language.StartsWith(language[..2], StringComparison.OrdinalIgnoreCase));
        if (voice is not null)
        {
            _synth.Voice = _defaultVoice = voice;
            Voice = new VoiceInfo(voice.Id, voice.DisplayName, voice.Language);
        }
        _player.MediaEnded += (_, _) => _playing?.TrySetResult();
        _player.MediaFailed += (_, e) =>
        {
            _deviceApplied = null; // cihaz çalarken çıkarılmış olabilir
            _playing?.TrySetException(new InvalidOperationException($"ses çalınamadı ({e.Error}) {e.ErrorMessage}".TrimEnd()));
        };
    }

    public string Language { get; }

    /// <summary>İlk Türkçe ses (varsayılan).</summary>
    public VoiceInfo? Voice { get; }
    public bool IsAvailable => Voice is not null;

    public string? UnavailableReason => IsAvailable ? null :
        "Bu bilgisayarda Türkçe ses yok. Ayarlar → Saat ve dil → Konuşma → Ses ekle → Türkçe.";

    public static IReadOnlyList<VoiceInfo> AllVoices() =>
        SpeechSynthesizer.AllVoices.Select(v => new VoiceInfo(v.Id, v.DisplayName, v.Language)).ToArray();

    /// <summary>Yüklü Türkçe seslerin kimlikleri (sabit sırayla).</summary>
    public IReadOnlyList<string> TurkishVoiceIds() =>
        AllVoices().Where(v => v.Language.StartsWith(Language[..2], StringComparison.OrdinalIgnoreCase)).Select(v => v.Id).ToArray();

    /// <summary>Ses çıkış (render) cihazları.</summary>
    public static async Task<IReadOnlyList<AudioDeviceInfo>> AudioDevicesAsync()
    {
        var found = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector());
        return found.Select(d => new AudioDeviceInfo(d.Id, d.Name)).ToArray();
    }

    /// <summary>Metni verilen sesle ve ayarlarla sentezler (çalmaz). Ses yoksa varsayılan Türkçe ses kullanılır.</summary>
    public async Task<SpeechClip?> SynthesizeAsync(string text, string? voiceId, DubbingSettings options, CancellationToken ct)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(text)) return null;
        await _synthGate.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            var voice = SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Id == voiceId) ?? _defaultVoice; // yoksa önceki konuşmacının sesinde kalmasın
            if (voice is not null) _synth.Voice = voice;
            _synth.Options.AudioVolume = options.Volume / 100.0;
            _synth.Options.SpeakingRate = options.Rate;
            _synth.Options.AudioPitch = options.Pitch;
            return new SpeechClip(await _synth.SynthesizeTextToStreamAsync(text).AsTask(ct));
        }
        finally
        {
            _synthGate.Release();
        }
    }

    /// <summary>
    /// Hazır sesi çalar; bitince ya da iptal edilince döner. Kaydedilmiş cihaz yoksa varsayılana düşer ve
    /// <paramref name="log"/>'a yazar.
    /// </summary>
    public async Task PlayAsync(SpeechClip clip, string? deviceId, CancellationToken ct, Action<string>? log = null)
    {
        await _playGate.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            await ApplyDeviceAsync(deviceId ?? "", log);
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _playing = done;
            _player.Source = MediaSource.CreateFromStream(clip.Stream, clip.Stream.ContentType);
            _player.Play();
            await using (ct.Register(() => { _player.Pause(); done.TrySetCanceled(ct); }))
                await done.Task;
        }
        finally
        {
            _playGate.Release();
        }
    }

    private async Task ApplyDeviceAsync(string deviceId, Action<string>? log)
    {
        if (deviceId == _deviceApplied) return;
        _deviceApplied = deviceId;
        if (deviceId.Length == 0) { _player.AudioDevice = null; return; }
        try
        {
            var device = await DeviceInformation.CreateFromIdAsync(deviceId) ?? throw new ArgumentException("cihaz yok");
            _player.AudioDevice = device;
            _deviceMissing = false;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException or System.Runtime.InteropServices.COMException)
        {
            // Cihaz çıkarılmış olabilir: varsayılana dön, ayarı değiştirme (cihaz geri takılınca yine kullanılır).
            _player.AudioDevice = null;
            _deviceApplied = null;
            if (_deviceMissing) return; // her satırda aynı uyarı yazılmaz
            _deviceMissing = true;
            log?.Invoke("Dublaj: kayıtlı ses cihazı bulunamadı, varsayılan cihaz kullanılıyor.");
        }
    }

    /// <summary>Çalan okumayı durdurur.</summary>
    public void Stop()
    {
        _player.Pause();
        _playing?.TrySetResult();
    }

    public void Dispose()
    {
        Stop();
        _player.Dispose();
        _synth.Dispose();
    }
}

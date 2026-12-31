using Alachemin.Core.Pipeline;
using Alachemin.Core.Reading;
using Alachemin.Core.Translation;

namespace Alachemin.App;

/// <summary>
/// Uçtan uca altyazı akışı: okuma döngüsü → kararlılaştırıcı → çeviri → <see cref="StateChanged"/>.
/// Okuma olayları tek tek (sırayla) gelir; çeviriler arka planda koşar ve yalnız hâlâ geçerliyse yayınlanır.
/// Karar ile yayın aynı kilittedir (<c>_lock</c>): dinleyiciler kilit altında çağrılır, arayüzü beklememelidir (InvokeAsync).
/// </summary>
public sealed class SubtitleSession : IDisposable
{
    private readonly ReadLoop _reader;
    private readonly Func<Alachemin.Core.Geometry.NormRect> _area;
    private SourceGeometry? _geometry;
    private readonly TranslationService _translation;
    private readonly SubtitleStabilizer _stabilizer = new();
    private readonly SentenceJoiner _joiner = new();
    private readonly SpeakerNames _names = new();
    private readonly Dictionary<long, SubtitleState> _done = new();
    private readonly Lock _lock = new();
    private readonly SettledText _settled = new();
    private readonly StaleTracker _stale = new();
    private readonly SilenceWatch _silence = new();
    private readonly ClipGuard _clip = new();
    private HeldRead? _held;
    private bool _flushing;
    private CancellationTokenSource _cts = new();
    private long _revision;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _waiting;
    private volatile bool _running;

    public SubtitleSession(ReadLoop reader, TranslationService translation, Func<Alachemin.Core.Geometry.NormRect> area)
    {
        _area = area;
        _reader = reader;
        _translation = translation;
    }

    public event Action<SubtitleState>? StateChanged;

    public SubtitleState Current { get; private set; } = SubtitleState.Empty;
    public bool IsRunning => _running;

    private volatile bool _paused;
    private bool _demo;

    /// <summary>Duraklatıldı: oturum açık kalır ama okumalar yok sayılır, yeni çeviri başlamaz (ekrandaki satır çıkış kapısında donar).</summary>
    public bool Paused 
    {
        get => _paused;
        set
        {
            var resumed = _paused && !value;
            _paused = value;
            if (resumed) _reader.AreaChanged(); // duraklamada değişen satır, görüntü artık sabit olsa da hemen okunsun
        }
    }

    /// <summary>Deneme modu: okuma/OCR yok, satırlar <see cref="FeedDemo"/> ile verilir; kalanı gerçek hat.</summary>
    public bool IsDemo => _demo;

    /// <summary>Çeviri hızı modunun sayılarını kararlılaştırıcıya ve cümle birleştiriciye uygular (çalışırken de değişebilir).</summary>
    public void ApplySpeed(Alachemin.Core.Settings.SpeedTuning tuning)
    {
        lock (_lock)
        {
            _stabilizer.Apply(tuning);
            _joiner.Apply(tuning);
        }
    }

    public void Start()
    {
        if (_running) return;
        Reset();
        _reader.Read += OnRead;
        _running = true; // okuyucudan önce: ilk satır "oturum kapalı" sayılıp çıkışlardan silinmesin
        try { _reader.Start(); }
        catch { _running = false; _reader.Read -= OnRead; throw; }
        Log.Info($"Oturum başladı; motor {_translation.EngineName}");
    }

    /// <summary>Deneme modunu başlatır: gerçek okuma yok, çeviri hattı (kararlılaştırıcı → çeviri → çıkışlar) aynen çalışır.</summary>
    public void StartDemo()
    {
        if (_running) return;
        Reset();
        _demo = true;
        _running = true;
        Log.Info($"Deneme modu başladı; motor {_translation.EngineName}");
    }

    /// <summary>Deneme satırını okuma gibi işler ("" = ekranda altyazı yok). Satır kutusu alanın ortasındadır.</summary>
    public void FeedDemo(string text, bool changed)
    {
        if (!_running || !_demo || _paused) return;
        IReadOnlyList<OcrLine> lines = text.Length == 0 ? [] : [new OcrLine(text, 0.1, 0.4, 0.8, 0.2)];
        OnRead(lines, changed ? ReadReason.Changed : ReadReason.Refresh, 0);
    }

    public void Stop()
    {
        if (!_running) return;
        lock (_lock)
        {
            _running = false;
            _cts.Cancel();
        }
        if (!_demo)
        {
            _reader.Read -= OnRead;
            _reader.Stop();
        }
        var wasDemo = _demo;
        _demo = false;
        _paused = false;
        Publish(SubtitleState.Empty);
        Log.Info(wasDemo ? "Deneme modu bitti" : "Oturum durdu");
    }

    /// <summary>Kaynak/oyun değişti: kararlılaştırıcı, çeviri önbelleği ve bağlam birlikte sıfırlanır.</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _cts.Cancel();
            _cts.Dispose();
            _cts = new CancellationTokenSource();
            _stabilizer.Reset();
            _joiner.Reset();
            _names.Reset();
            _speakerGate.Reset();
            _settled.Reset();
            _stale.Reset();
            _silence.Reset();
            _clip.Reset();
            _held = null;
            _lastReady = null;
            _done.Clear();
        }
        _reader.AreaChanged(); // ekranda duran satır yenilenmeyi beklemeden yeniden okunsun
        _translation.ResetAll();
        Publish(SubtitleState.Empty);
    }

    private void OnRead(IReadOnlyList<OcrLine> lines, ReadReason reason, long ms)
    {
        if (_paused) return;
        var now = DateTime.UtcNow;
        var text = TextTools.JoinLines(BlockGrouper.InReadingOrder(lines));
        // HUD/menü kırıntısı ("00", "Contacts", tuş ipucu) altyazı değildir: boş okuma gibi davranılır.
        if (TextTools.IsNoise(text)) text = "";
        else text = TextTools.RepairOcr(text);
        var geometry = text.Length > 0 && lines.Count > 0 ? SourceGeometry.From(lines, _area()) : null;
        lock (_lock)
        {
            if (!_running || _paused) return; // okuma sürerken durduruldu
            if (geometry is not null) _geometry = geometry;
            if (text.Length == 0) { _clip.Reset(); _held = null; }
            else if (_clip.ShouldHold(lines, now))
            {
                // Satırın kutusu alan kenarına değiyor: yarım okunmuş olabilir; en çok 600 ms kenara değmeyen okuma beklenir.
                var first = _held is null;
                _held = new HeldRead(text, reason is ReadReason.Changed or ReadReason.First);
                if (first && !_flushing) { _flushing = true; _ = Task.Run(FlushHeldAsync); }
                return;
            }
            else _held = null;
            foreach (var e in Process(text, reason is ReadReason.Changed or ReadReason.First, now)) Apply(e);
        }
    }

    private sealed record HeldRead(string Text, bool Changed);

    /// <summary>Bekletilen okuma için kenara değmeyen okuma gelmediyse süre dolunca olduğu gibi kabul edilir.</summary>
    private async Task FlushHeldAsync()
    {
        while (true)
        {
            await Task.Delay(ClipGuard.MaxHold + TimeSpan.FromMilliseconds(50));
            lock (_lock)
            {
                if (_held is not null && _running && !_paused && !_clip.HoldExpired(DateTime.UtcNow)) continue;
                var h = _held;
                _held = null;
                _flushing = false; // _held ile aynı kilitte: araya giren yeni satır sahipsiz kalmasın
                if (h is null || !_running || _paused) return;
                try { foreach (var e in Process(h.Text, h.Changed, DateTime.UtcNow)) Apply(e); }
                catch (Exception ex) { Log.Warn("Bekletilen satır işlenemedi: " + ex.Message); }
                return;
            }
        }
    }

    /// <summary>Tek okumayı işler (kilit altında çağrılır): oturmuş metin → kararlılaştırıcı → sessizlik bekçisi → defter.</summary>
    private IReadOnlyList<StabilizerEvent> Process(string text, bool changed, DateTime now)
    {
        // Karar verilmiş satır ekranda duruyor: yeniden işlenmez, yalnız "hâlâ burada" diye not edilir (P5).
        if (text.Length > 0 && _settled.IsSettled(text, now))
        {
            _stabilizer.NoteSeen();
            return [];
        }
        var fire = _silence.Feed(text, now);
        var events = _stabilizer.Observe(text, now, changed).ToList();
        // Yazı 10 sn sabit durup hiçbir şey gösterilmediyse bir kez zorla (P10).
        if (fire && !events.Any(x => x.Kind != StabilizerEventKind.Cleared))
        {
            events.AddRange(_stabilizer.ForceAccept(now));
            Log.Info("Sessizlik bekçisi: 10 sn sabit yazı gösterilmemişti; zorla çevriliyor");
        }
        foreach (var e in events)
        {
            switch (e.Kind)
            {
                case StabilizerEventKind.Cleared:
                    _settled.Forget(e.Text);
                    _stale.Gone(e.Id, now);
                    _stale.Prune(now);
                    break;
                default:
                    _settled.Remember(e.Text, now);
                    _silence.NoteShown();
                    _stale.Back(e.Id);
                    break;
            }
        }
        if (_stabilizer.NeedsRead) _reader.ReadAgain();
        return events;
    }

    private bool IsStale(long id)
    {
        lock (_lock) return _stale.IsStale(id, DateTime.UtcNow);
    }

    /// <summary>Biten çeviriyi saklar (kilit altında). Yalnız az önce kalkan satır geri gelebilir; eskileri uzun oturumda birikmesin.</summary>
    private void Remember(long id, SubtitleState state)
    {
        _done[id] = state;
        if (_done.Count <= 16) return;
        foreach (var old in _done.Keys.Where(k => k < id - 8).ToArray()) _done.Remove(old);
    }

    private readonly SpeakerGate _speakerGate = new();

    /// <summary>Adsız satır ayarı (uygulama verir; verilmezse Auto).</summary>
    public Func<NamelessLines> Nameless { get; set; } = () => NamelessLines.Auto;

    /// <summary>Olayı uygular (kilit altında çağrılır).</summary>
    private void Apply(StabilizerEvent e)
    {
        switch (e.Kind)
        {
            case StabilizerEventKind.Cleared:
                if (Current.Id == e.Id) Publish(SubtitleState.Empty);
                break;
            case StabilizerEventKind.Restored when _done.TryGetValue(e.Id, out var old):
                Publish(old);
                break;
            default: // Shown, Revised, ya da çevirisi tamamlanmadan geri gelen satır
                // OCR bozuk adı ("Wcia") bilinen ada ("Lucia") oturt; yalnız addan oluşan satırı ("Jason•.") atla.
                e = e with { Speaker = _names.Snap(e.Speaker) };
                if (_names.IsNameOnly(e.Text, e.Speaker)) break;
                // Altyazıları hep "Ad: …" olan oyunda adsız okunan yazı (menü, tabela) çevrilmez.
                if (e.Kind == StabilizerEventKind.Shown && !_speakerGate.Allow(e.Speaker, e.Text, Nameless())) { Log.Info("Adsız satır atlandı: " + e.Text); break; }
                // OCR aynı satırı küçük farklarla yeniden okuduysa ("freakihg me@ut") yeniden çevirme: titreme olur.
                if (NearDuplicate(e) is { } same)
                {
                    Remember(e.Id, same);
                    Publish(same);
                    break;
                }
                Translate(e);
                break;
        }
    }

    private SubtitleState? _lastReady;
    private DateTime _lastReadyAt;

    /// <summary>Son çevrilen satırla neredeyse aynı (≥%85, belirgin uzamamış, aynı konuşmacı, 20 sn içinde) ise onun çevirisi.</summary>
    private SubtitleState? NearDuplicate(StabilizerEvent e)
    {
        var last = _lastReady;
        if (last is null || DateTime.UtcNow - _lastReadyAt > TimeSpan.FromSeconds(20)) return null;
        if (!string.Equals(last.Speaker, e.Speaker, StringComparison.OrdinalIgnoreCase)) return null;
        if (e.Text.Length > last.Source.Length * 1.15 + 3) return null; // satır büyüdüyse (devamı geldi) çevrilmeli
        if (TextTools.Similarity(e.Text, last.Source) < 0.85) return null;
        return last with { Id = e.Id, Source = e.Text, FromCache = true, Milliseconds = 0, Geometry = _geometry ?? last.Geometry };
    }

    private void Translate(StabilizerEvent e)
    {
        var revision = ++_revision;
        var geometry = _geometry;
        // Yeni satır çevrilirken ekrandaki son çeviri kalır (kayan altyazıda boş ekran/titreme olmasın).
        // Yer tutucu (önceki satırın çevirisi) gösteriliyorsa ona dokunulmaz: eski söz yeni konuşmacının adını almasın.
        if (Current is not { Status: SubtitleStatus.Translating, Target: not null } || Current.Id != e.Id)
            Publish(new SubtitleState(e.Id, SubtitleStatus.Translating, e.Text, e.Speaker,
                Current.Id == e.Id ? Current.Target : null, null, _translation.EngineName, 0, false, geometry));
        // Bölünmüş cümle: önceki yarım kartla birlikte çevrilir (ekranda tüm cümlenin çevirisi durur).
        var source = _joiner.Prepare(e.Id, e.Text, e.Speaker, DateTime.UtcNow);
        var ct = _cts.Token;
        // Sıra: aynı anda tek çeviri çalışır, en çok bir satır bekler. Daha yeni satır gelince bekleyen atılır;
        // böylece yavaş motorda (büyük model) eski satırlar birikip gecikme büyümez, çalışan çeviri ise hep biter.
        var waiting = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var waitToken = waiting.Token;
        _waiting?.Cancel();
        _waiting?.Dispose(); // bağlı kaynak bırakılmazsa oturum boyunca _cts üstünde birikir
        _waiting = waiting;
        _ = Task.Run(async () =>
        {
            SubtitleState result;
            try
            {
                await _gate.WaitAsync(waitToken);
            }
            catch (OperationCanceledException) { return; }
            try
            {
                lock (_lock)
                {
                    if (_waiting == waiting) { _waiting = null; waiting.Dispose(); }
                }
                // Sırada beklerken satır ekrandan çıkalı 2,5 sn geçtiyse çevrilmez, ekrana basılmaz (P9).
                if (IsStale(e.Id)) { Log.Info("Bayat satır atıldı: " + e.Text); return; }
                var parts = TextTools.SplitSpeakers(source);
                TranslationResult r;
                string target;
                if (parts.Count > 1)
                {
                    // İki (ya da daha çok) konuşmacı: her replik ayrı çevrilir, her biri kendi satırında "Ad: …" olarak durur.
                    r = await _translation.TranslateAsync(e.Id, parts[0].Text, parts[0].Speaker ?? e.Speaker, ct);
                    var lines = new List<string> { parts[0].Speaker is { } s0 ? s0 + ": " + r.Text : r.Text };
                    foreach (var part in parts.Skip(1))
                    {
                        var more = await _translation.TranslateOnceAsync(part.Text, part.Speaker, ct);
                        lines.Add(part.Speaker + ": " + more.Text);
                        r = r with { Milliseconds = r.Milliseconds + more.Milliseconds, FromCache = r.FromCache && more.FromCache };
                    }
                    target = string.Join("\n", lines);
                }
                else
                {
                    r = await _translation.TranslateAsync(e.Id, source, e.Speaker, ct);
                    target = TextTools.BreakInnerSpeakers(r.Text, source);
                }
                result = new SubtitleState(e.Id, SubtitleStatus.Ready, e.Text, e.Speaker, target, null, r.Engine, r.Milliseconds, r.FromCache, geometry);
                lock (_lock)
                {
                    if (ct.IsCancellationRequested) return; // sıfırlandı: eski oyunun satırı belleğe girmesin
                    Remember(e.Id, result);
                    _lastReady = result;
                    _lastReadyAt = DateTime.UtcNow;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) // tür ne olursa olsun: yakalanmayan hata satırı sonsuza dek "çevriliyor"da bırakır
            {
                Log.Warn("Çeviri hatası: " + ex.Message); // ileti TranslationException kaynağında maskeli; Log yine maskeler
                result = new SubtitleState(e.Id, SubtitleStatus.Failed, e.Text, e.Speaker, null, ex.Message, _translation.EngineName, 0, false, geometry);
            }
            finally
            {
                _gate.Release();
            }
            lock (_lock)
            {
                if (!ct.IsCancellationRequested) PublishResult(e, revision, result);
            }
        });
    }

    /// <summary>Biten çeviriyi, satır hâlâ geçerliyse yayınlar (kilit altında).</summary>
    private void PublishResult(StabilizerEvent e, long revision, SubtitleState result)
    {
        var cur = Current;
        // Bu arada daha yeni bir satır geldiyse eski sonuç ekrana basılmaz (bağlama ve önbelleğe yine girdi).
        if (cur.Id == e.Id && _revision == revision) Publish(result);
        else if (result.Status != SubtitleStatus.Ready) return;
        else if (cur.Id == e.Id && cur.Status == SubtitleStatus.Translating && cur.Source == e.Text) Publish(result);
        // Satır çevrilmeden değiştiyse (kayan altyazı) ekrandaki satırın yeri boş kalmasın: biten son çeviri, yenisi gelene
        // kadar yer tutucu olur. Kaynak, konuşmacı ve çeviri aynı satırdandır (eski söz yeni konuşmacının adıyla çıkmasın).
        else if (cur.Status == SubtitleStatus.Translating && cur.Id > e.Id)
        {
            if (cur.Target is null || _revision == revision + 1)
                Publish(result with { Id = cur.Id, Status = SubtitleStatus.Translating });
        }
        // Satır çevrilirken ekrandan kalktıysa ve henüz bayat değilse yine gösterilir; süresini çıkış kapısı tutar.
        else if (cur.Status == SubtitleStatus.Empty && !_stale.IsStale(e.Id, DateTime.UtcNow))
        {
            Publish(result);
            Publish(SubtitleState.Empty);
        }
    }

    private void Publish(SubtitleState state)
    {
        lock (_lock)
        {
            Current = state;
            StateChanged?.Invoke(state);
        }
    }

    public void Dispose()
    {
        Stop();
        _cts.Dispose();
    }
}

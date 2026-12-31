using System.Diagnostics;
using Alachemin.Core.Settings;

namespace Alachemin.Core.Translation;

/// <summary>
/// Motor + önbellek + bağlam penceresi. Ayar değişince <see cref="Configure"/> ile motor yenilenir;
/// motor ya da oyun değişirse önbellek ve bağlam sıfırlanır.
/// </summary>
public sealed class TranslationService
{
    private readonly Func<AppSettings, ITranslator> _factory;
    private readonly TranslationCache _cache = new();
    private readonly ContextWindow _context = new(3);
    private ITranslator? _engine;
    private AppSettings? _settings;
    private Glossary _glossary = Glossary.Empty;
    private readonly EngineGuard _guard;
    private int _epoch; // oyun/motor/sözlük değiştikçe artar: süren eski istek yeni oyunun önbelleğine ve bağlamına yazmaz

    public Glossary Glossary => _glossary;

    /// <summary>Oyunun sözlüğü değişti: önbellek temizlenir (eski çeviriler eski terimleri taşıyabilir).</summary>
    public void SetGlossary(Glossary glossary)
    {
        _glossary = glossary;
        Interlocked.Increment(ref _epoch);
        _cache.Clear();
    }

    public TranslationService(Func<AppSettings, ITranslator> factory, EngineGuard? guard = null)
    {
        _factory = factory;
        _guard = guard ?? new EngineGuard();
    }

    /// <summary>Kalıcı (disk) önbellek; null ise yalnız bellek önbelleği kullanılır.</summary>
    public TranslationDiskCache? DiskCache { get; set; }

    /// <summary>Yedek (çevrimdışı) motor; motor hata verir ya da boş/aynı metin dönerse denenir. Kurulu değilse null döner.</summary>
    public Func<ITranslator?>? Fallback { get; set; }

    /// <summary>Tanı iletisi (uygulama günlüğe yazar; anahtar içermez).</summary>
    public Action<string>? Log { get; set; }

    public string? EngineName => _engine?.Name;

    /// <summary>Önceki satırlar motora bağlam olarak verilsin mi (ölçüm için kapatılabilir).</summary>
    public bool SendContext { get; set; } = true;

    /// <summary>Türkçe son düzeltme kuralları uygulansın mı (ölçüm için kapatılabilir).</summary>
    public bool PostEdit { get; set; } = true;

    /// <summary>Kısa kalıp tablosu (<see cref="Idioms"/>) motordan önce denensin mi (ölçüm için kapatılabilir).</summary>
    public bool UseIdioms { get; set; } = true;

    public void Configure(AppSettings settings)
    {
        var old = _settings;
        var engine = _factory(settings);
        var engineChanged = _engine is null || engine.Name != _engine.Name || old?.ExtraInstruction != settings.ExtraInstruction
                            || old?.InformalAddress != settings.InformalAddress;
        var gameChanged = old is not null && !string.Equals(old.GameName, settings.GameName, StringComparison.OrdinalIgnoreCase);
        _engine = engine;
        _settings = settings;
        _guard.Reset(); // ayar/anahtar değişti: bekleme ve 429 bütçesi sıfırlanır
        if (engineChanged || gameChanged) ResetAll();
    }

    /// <summary>Oyun ya da kaynak değişti: önbellek ve bağlam birlikte temizlenir.</summary>
    public void ResetAll()
    {
        Interlocked.Increment(ref _epoch);
        _cache.Clear();
        _context.Reset();
    }

    /// <summary>
    /// Kullanıcı "Sıfırla" ya da "Geçmişi sil" dedi: bellek, bağlam ve diskteki çeviriler silinir. Oyun değişiminde
    /// çağrılmaz (disk anahtarında oyun adı var, eski oyunun çevirileri saklı kalmalı).
    /// </summary>
    public void ForgetAll()
    {
        ResetAll();
        DiskCache?.Clear();
    }

    /// <summary>Tek seferlik çeviri (Dene kutusu): sözlük ve son düzeltme uygulanır, bağlam/önbellek kullanılmaz.</summary>
    public async Task<TranslationResult> TranslateOnceAsync(string text, string? speaker, CancellationToken ct)
    {
        var engine = _engine ?? throw new InvalidOperationException("Çeviri motoru ayarlanmadı.");
        var request = BuildRequest(text, speaker, []);
        if (UseIdioms && Idioms.TryGet(text, out var idiom)) return new TranslationResult(TurkishPostEdit.Apply(idiom, text), "kalıp", 0, true);
        var watch = Stopwatch.StartNew();
        var r = await RunAsync(engine, request, ct);
        return new TranslationResult(r.Text, r.Engine, watch.ElapsedMilliseconds, false);
    }

    private TranslationRequest BuildRequest(string text, string? speaker, IReadOnlyList<ContextPair> context)
    {
        var settings = _settings!;
        return new TranslationRequest
        {
            Text = text,
            Speaker = speaker,
            Context = SendContext ? context : [],
            GameName = string.IsNullOrWhiteSpace(settings.GameName) ? null : settings.GameName,
            Glossary = _glossary.Find(text),
            ExtraInstruction = settings.ExtraInstruction,
            Informal = settings.InformalAddress,
        };
    }

    /// <summary>Çıktı çeviri değil, modelin yorumu mu (kaynakta geçmeyen "Türkçe"/"çeviri" sözleri).</summary>
    public static bool TranslatorCommentary(string output, string source) =>
        !source.Contains("Turkish", StringComparison.OrdinalIgnoreCase) && !source.Contains("translat", StringComparison.OrdinalIgnoreCase)
        && (output.Contains("Türkçe", StringComparison.OrdinalIgnoreCase) || output.Contains("çevirisi", StringComparison.OrdinalIgnoreCase)
            // "Bunun karşılığını ödeyeceksin" gerçek diyalogdur; açıklama ise sözü tırnak içinde anar.
            || (output.Contains("karşılığı", StringComparison.OrdinalIgnoreCase) && output.Contains('"')));

    private string Finish(string translated, TranslationRequest request)
    {
        // Model çeviri yerine açıklama yazdıysa ("… ifadelerinin Türkçe karşılıklarıdır") orijinal metin gösterilir.
        if (TranslatorCommentary(translated, request.Text)) translated = request.Text;
        translated = Glossary.Enforce(translated, request.Glossary);
        if (request.TargetLanguage == "tr" && PostEdit) translated = TurkishPostEdit.Apply(translated, request.Text);
        if (string.IsNullOrWhiteSpace(translated)) throw new TranslationException("Boş çeviri döndü.");
        return translated;
    }

    /// <param name="id">Kararlılaştırıcının satır numarası; düzeltilen satır bağlamda yerine yazılır.</param>
    /// <param name="id">Kararlılaştırıcının satır numarası; düzeltilen satır bağlamda yerine yazılır.</param>
    public async Task<TranslationResult> TranslateAsync(long id, string text, string? speaker, CancellationToken ct)
    {
        var epoch = Volatile.Read(ref _epoch);
        var engine = _engine ?? throw new InvalidOperationException("Çeviri motoru ayarlanmadı.");
        var request = BuildRequest(text, speaker, _context.Snapshot());

        if (UseIdioms && Idioms.TryGet(text, out var idiom))
        {
            idiom = TurkishPostEdit.Apply(idiom, text);
            _context.Add(id, new ContextPair(text, idiom, speaker));
            return new TranslationResult(idiom, "kalıp", 0, true);
        }

        if (TryCached(engine, request, out var cached))
        {
            _context.Add(id, new ContextPair(text, cached, speaker));
            return new TranslationResult(cached, engine.Name, 0, true);
        }

        var watch = Stopwatch.StartNew();
        var r = await RunAsync(engine, request, ct);
        watch.Stop();

        if (epoch == Volatile.Read(ref _epoch))
        {
            if (r.Cacheable) Store(engine, request, r.Text);
            _context.Add(id, new ContextPair(text, r.Text, speaker));
        }
        return new TranslationResult(r.Text, r.Engine, watch.ElapsedMilliseconds, false);
    }

    /// <summary>
    /// Ön çeviri (T4): satırı önbelleğe koyar; bağlama dokunmaz, ekrana bir şey basmaz. Önbellekteyse, kalıpsa,
    /// motor beklemedeyse ya da yanıt şüpheliyse (yedek motor, kaynağın aynısı) hiçbir şey saklamadan false döner.
    /// Bu sürümde oturum hattından çağrılmıyor: sonraki satırı önceden bilen bir okuma yok (bkz. ILERLEME).
    /// </summary>
    public async Task<bool> PrefetchAsync(string text, string? speaker, CancellationToken ct)
    {
        var epoch = Volatile.Read(ref _epoch);
        var engine = _engine;
        if (engine is null || _settings is null || string.IsNullOrWhiteSpace(text)) return false;
        if (UseIdioms && Idioms.TryGet(text, out _)) return false;
        var request = BuildRequest(text, speaker, _context.Snapshot());
        if (TryCached(engine, request, out _)) return false;
        try
        {
            var r = await RunAsync(engine, request, ct, allowFallback: false);
            if (!r.Cacheable || epoch != Volatile.Read(ref _epoch)) return false;
            Store(engine, request, r.Text);
            return true;
        }
        catch (TranslationException) { return false; }
    }

    // ---- önbellek (bellek + disk) ----

    private bool TryCached(ITranslator engine, TranslationRequest request, out string value)
    {
        var key = TranslationCache.KeyOf(engine.Name, request);
        if (_cache.TryGet(key, out value)) return true;
        if (DiskCache is { } disk && disk.TryGet(engine.Name, TranslationDiskCache.KeyOf(engine.Name, request), out value))
        {
            _cache.Set(key, value);
            return true;
        }
        value = "";
        return false;
    }

    private void Store(ITranslator engine, TranslationRequest request, string value)
    {
        _cache.Set(TranslationCache.KeyOf(engine.Name, request), value);
        DiskCache?.Set(engine.Name, TranslationDiskCache.KeyOf(engine.Name, request), value);
    }

    // ---- motor çağrısı: zaman aşımı, bekleme, makullük denetimi, yedek motor ----

    private sealed record Outcome(string Text, string Engine, bool Cacheable);

    private async Task<Outcome> RunAsync(ITranslator engine, TranslationRequest request, CancellationToken ct, bool allowFallback = true)
    {
        string? echo = null;
        TranslationException? error = null;
        try
        {
            var raw = await CallAsync(engine, request, ct);
            if (ReplyCheck.IsEmpty(raw)) throw new TranslationException($"{engine.Name}: boş çeviri döndü.");
            var text = Finish(raw, request);
            if (!ReplyCheck.IsEcho(request.Text, text)) return new Outcome(text, engine.Name, true);
            echo = text; // çevrilmemiş tekrar: yedek varsa o çevirir
            error = new TranslationException($"{engine.Name}: çeviri kaynağın aynısı döndü.");
        }
        catch (TranslationException e) { error = e; }

        // Yapılandırma hatası (anahtar yok, model yok) yedekle gizlenmez: kullanıcı sebebini görsün.
        var fallback = allowFallback && engine is not UnavailableTranslator ? Fallback?.Invoke() : null;
        if (fallback is not null && fallback.Name != engine.Name)
        {
            Log?.Invoke($"{engine.Name} kullanılamadı ({error.Message}); çevrimdışı motora geçildi.");
            try
            {
                var raw = await AskAsync(fallback, request, ct);
                if (!ReplyCheck.IsEmpty(raw)) return new Outcome(Finish(raw, request), fallback.Name, false);
            }
            catch (TranslationException) when (echo is not null) { /* kaynağın aynısı yine de elde */ }
            catch (TranslationException e) { throw new TranslationException($"{error.Message} Yedek motor da çeviremedi: {e.Message}", e); }
        }
        if (echo is not null) return new Outcome(echo, engine.Name, false);
        throw error;
    }

    /// <summary>
    /// Motorun beklenmedik hatası (boş yanıt dizisi, geçersiz adres, bozuk model dosyası) çeviri hatasına çevrilir;
    /// yoksa yedek motor denenmiyor, satır ekranda "çevriliyor" durumunda kalıyordu.
    /// </summary>
    private static async Task<string> AskAsync(ITranslator engine, TranslationRequest request, CancellationToken ct)
    {
        try { return await engine.TranslateAsync(request, ct); }
        catch (Exception e) when (e is not (TranslationException or OperationCanceledException))
        {
            throw new TranslationException($"{engine.Name}: beklenmedik yanıt ya da ayar ({SecretMasker.Mask(e.Message)}).", e);
        }
    }

    private async Task<string> CallAsync(ITranslator engine, TranslationRequest request, CancellationToken ct)
    {
        // Kullanılamayan motor zaten sebebini söylüyor; bekleme/zaman aşımı mantığına sokulmaz.
        if (engine is UnavailableTranslator) return await engine.TranslateAsync(request, ct);
        _guard.BeforeCall(engine.Name);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var timeout = EngineGuard.TimeoutFor(engine.Name);
        if (timeout is { } t) cts.CancelAfter(t);
        try
        {
            var reply = await AskAsync(engine, request, cts.Token);
            _guard.Success(engine.Name);
            return reply;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            var e = new TranslationException($"{engine.Name}: yanıt {timeout?.TotalSeconds:0} sn içinde gelmedi (zaman aşımı).");
            _guard.Failure(engine.Name, e);
            throw e;
        }
        catch (TranslationException e)
        {
            _guard.Failure(engine.Name, e);
            throw;
        }
    }
}

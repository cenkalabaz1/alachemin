namespace Alachemin.Core.Translation;

/// <summary>429 (istek sınırı) yanıtı. <see cref="RetryAfter"/> sunucu söylediyse dolu olur.</summary>
public sealed class RateLimitException(string message, TimeSpan? retryAfter = null, Exception? inner = null)
    : TranslationException(message, inner)
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>
/// Motor başına zaman aşımı, art arda hatadan sonra bekleme (cooldown) ve 429 bütçesi (spec §6.3, §6.4).
/// Saf mantık: saat dışarıdan verilir, ağ çağrısı yapmaz. Bekleyen motor atlanır, anlaşılır Türkçe hata fırlatır.
/// </summary>
public sealed class EngineGuard(Func<DateTimeOffset>? clock = null, int errorThreshold = 2)
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan DefaultRetry = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan MaxRetry = TimeSpan.FromMinutes(2);

    private sealed class State
    {
        public int Errors;
        public int RateLimits;
        public DateTimeOffset BlockedUntil;
        public string BlockedReason = "";
        public int? Budget;                       // 429'dan öğrenilen dakikalık istek sayısı
        public readonly Queue<DateTimeOffset> Recent = new();
    }

    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly Dictionary<string, State> _states = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    /// <summary>İstek zaman aşımı; null = sınır yok (çevrimdışı motorlar). Bulut 5 sn, DeepL 4 sn, yerel/uzak LLM 15 sn.</summary>
    public static TimeSpan? TimeoutFor(string engine)
    {
        if (engine.StartsWith("deepl", StringComparison.Ordinal)) return TimeSpan.FromSeconds(4);
        if (engine.StartsWith("gemini:", StringComparison.Ordinal)) return TimeSpan.FromSeconds(5);
        // Haiku hızlıdır; büyük Claude modelleri 5 sn'de yetişmeyebilir.
        if (engine.StartsWith("claude:", StringComparison.Ordinal))
            return engine.Contains("haiku", StringComparison.OrdinalIgnoreCase) ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(15);
        if (engine.StartsWith("llm:", StringComparison.Ordinal)) return TimeSpan.FromSeconds(15);
        return null;
    }

    /// <summary>Hata sonrası bekleme: DeepL 15 sn, bulut LLM 1 dk, yerel LLM 5 sn.</summary>
    public static TimeSpan CooldownFor(string engine)
    {
        if (engine.StartsWith("deepl", StringComparison.Ordinal)) return TimeSpan.FromSeconds(15);
        if (engine.StartsWith("gemini:", StringComparison.Ordinal) || engine.StartsWith("claude:", StringComparison.Ordinal)) return TimeSpan.FromMinutes(1);
        return TimeSpan.FromSeconds(5);
    }

    /// <summary>İstekten önce çağrılır: motor bekliyorsa ya da dakikalık bütçe dolduysa fırlatır; değilse isteği sayar.</summary>
    public void BeforeCall(string engine)
    {
        lock (_lock)
        {
            var now = _now();
            var s = Get(engine);
            if (now < s.BlockedUntil)
                throw new TranslationException($"{Label(engine)} geçici olarak atlandı ({Math.Ceiling((s.BlockedUntil - now).TotalSeconds):0} sn sonra yeniden denenecek): {s.BlockedReason}.");
            while (s.Recent.Count > 0 && now - s.Recent.Peek() >= Window) s.Recent.Dequeue();
            if (s.Budget is { } budget && s.Recent.Count >= budget)
                throw new TranslationException($"{Label(engine)}: dakikalık istek bütçesi ({budget}) doldu, biraz bekleniyor.");
            s.Recent.Enqueue(now);
        }
    }

    public void Success(string engine)
    {
        lock (_lock)
        {
            var s = Get(engine);
            s.Errors = 0;
            s.RateLimits = 0;
        }
    }

    /// <summary>Hata bildirir. 429 hemen bekletir (Retry-After varsa ona uyar); diğer hatalar eşik aşılınca.</summary>
    public void Failure(string engine, Exception error)
    {
        lock (_lock)
        {
            var now = _now();
            var s = Get(engine);
            if (error is RateLimitException limit)
            {
                s.RateLimits++;
                var wait = limit.RetryAfter ?? TimeSpan.FromTicks(DefaultRetry.Ticks << Math.Min(s.RateLimits - 1, 3));
                if (wait > MaxRetry) wait = MaxRetry;
                if (wait < TimeSpan.FromSeconds(1)) wait = TimeSpan.FromSeconds(1);
                s.BlockedUntil = now + wait;
                s.BlockedReason = "istek sınırı aşıldı";
                // Dakikada kaç isteğin geçtiğini öğren: bundan fazlası yeniden 429 yer.
                // Az istekle 429 gelirse sınır dakikalık değildir (saniyelik/jeton sınırı): yalnız geri çekilme uygulanır.
                if (s.Recent.Count >= 3) s.Budget = s.Recent.Count - 1;
                return;
            }
            s.Errors++;
            if (s.Errors >= errorThreshold)
            {
                s.BlockedUntil = now + CooldownFor(engine);
                s.BlockedReason = $"art arda {s.Errors} hata, sonuncusu: {error.Message.TrimEnd('.')}"; // "kota doldu", "anahtar geçersiz" kaybolmasın
            }
        }
    }

    public void Reset()
    {
        lock (_lock) _states.Clear();
    }

    private State Get(string engine)
    {
        if (!_states.TryGetValue(engine, out var s)) _states[engine] = s = new State();
        return s;
    }

    private static string Label(string engine)
    {
        var i = engine.IndexOf(':');
        return i < 0 ? engine : engine[..i];
    }
}

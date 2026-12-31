namespace Alachemin.Core.Pipeline;

public enum StabilizerEventKind
{
    /// <summary>Yeni altyazı göründü: çevrilmeli.</summary>
    Shown,
    /// <summary>Kısa süre önce kalkan altyazı geri geldi: eski çeviri yeniden gösterilir, yeniden çevrilmez.</summary>
    Restored,
    /// <summary>Altyazı ekrandan kalktı.</summary>
    Cleared,
    /// <summary>Ekrandaki altyazı tamamlandı (harf harf yazılan metin uzadı): aynı numarayla yeniden çevrilir.</summary>
    Revised,
}

/// <param name="Id">Her yeni altyazıya artan numara; geç gelen çevirinin hangi satıra ait olduğu buradan anlaşılır.</param>
public sealed record StabilizerEvent(StabilizerEventKind Kind, long Id, string Text, string? Speaker);

/// <summary>
/// OCR okumalarını titremeyen altyazı olaylarına çevirir. Her okuma <see cref="Observe"/> ile verilir,
/// dönen olaylar sırayla uygulanır. Kurallar:
/// - Aynı altyazı sayılmak için benzerlik ≥ <see cref="SameLine"/>.
/// - Yeni metin, <see cref="StableReads"/> okumada aynı kalınca gösterilir; temiz ve noktalamayla bitiyorsa ilk okumada.
/// - Bozuk görünen metin <see cref="GarbledHold"/> boyunca aynı kalmadıkça gösterilmez.
/// - Alan <see cref="ClearAfter"/> boyunca boşsa altyazı silinir; ama görüntü hiç değişmediyse (OCR geçici olarak
///   kaçırmış olabilir) <see cref="HoldUnchanged"/>'e kadar tutulur.
/// - Silinen altyazı <see cref="RestoreWithin"/> içinde geri gelirse yeniden çevrilmez.
/// </summary>
public sealed class SubtitleStabilizer
{
    public const double SameLine = 0.85;
    public const int StableReads = 2;
    public static readonly TimeSpan ClearAfter = TimeSpan.FromMilliseconds(800);
    public static readonly TimeSpan HoldUnchanged = TimeSpan.FromSeconds(4);
    public static readonly TimeSpan GarbledHold = TimeSpan.FromMilliseconds(700);
    public static readonly TimeSpan RestoreWithin = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// Oyunların çoğu konuşmacı adını yalnız ilk satırda yazar. Adsız yeni satır, son adlı satır ekrandan kalktıktan
    /// sonra bu süre içinde gelirse aynı konuşmacıya atanır (konuşma sürüyor sayılır).
    /// </summary>
    public static readonly TimeSpan SpeakerCarry = TimeSpan.FromSeconds(6);

    /// <summary>Hız modu (Hızlı/Dengeli/Doğru): yeni metnin gösterilmesi için gereken aynı okuma sayısı (varsayılan <see cref="StableReads"/>).</summary>
    public int Reads { get; set; } = StableReads;

    /// <summary>Bozuk görünen okumanın aynı kalması gereken süre (varsayılan <see cref="GarbledHold"/>).</summary>
    public TimeSpan GarbledWait { get; set; } = GarbledHold;

    /// <summary>Noktalamayla bitmeyen (yarım) metin ilk görüldüğü andan bu kadar geçmeden gösterilmez; 0 = bekletme yok.</summary>
    public TimeSpan IncompleteWait { get; set; } = TimeSpan.Zero;

    /// <summary>Hız modunun sayılarını uygular (çalışırken de değişebilir).</summary>
    public void Apply(Settings.SpeedTuning t)
    {
        Reads = t.StableReads;
        GarbledWait = TimeSpan.FromSeconds(t.GarbledSeconds);
        IncompleteWait = TimeSpan.FromSeconds(t.IncompleteSeconds);
    }

    private Line? _shown;
    private Candidate? _candidate;
    private Line? _lastCleared;
    private DateTime _lastClearedAt;
    private DateTime _emptySince = DateTime.MinValue;
    private bool _changedWhileEmpty;
    private long _nextId = 1;
    private string? _lastSpeaker;
    private DateTime _lastSpeakerAt;

    /// <param name="Carried">Ad ekranda yazmıyordu, önceki satırdan taşındı (karşılaştırmada ad hesaba katılmaz).</param>
    private sealed record Line(long Id, string Text, string? Speaker, bool Carried = false);

    private sealed class Candidate(string text, DateTime first)
    {
        public string Text { get; set; } = text;
        public DateTime First { get; } = first;
        public DateTime SameSince { get; set; } = first;
        public int Reads { get; set; } = 1;
    }

    /// <summary>Şu an ekranda kabul edilen altyazı (yoksa null).</summary>
    public string? CurrentText => _shown?.Text;
    public long? CurrentId => _shown?.Id;

    /// <summary>
    /// Karar yarım: aday ikinci okumayı ya da kalkan satır silinmeyi bekliyor. Görüntü hiç değişmese de yeniden okunmalı;
    /// yoksa karar <see cref="Reading.ReadScheduler.RefreshAfterFrames"/> kare sonraya kalır (2 sn, ek alanlarda 30 sn).
    /// </summary>
    public bool NeedsRead => _candidate is not null || (_shown is not null && _emptySince != DateTime.MinValue);

    /// <param name="text">Okunan metin (satırlar birleştirilmiş); boş = alanda yazı yok.</param>
    /// <param name="regionChanged">Bu okumayı tetikleyen görüntü değişimi var mıydı (zamanlayıcı kararı).</param>
    public IReadOnlyList<StabilizerEvent> Observe(string text, DateTime now, bool regionChanged)
    {
        var events = new List<StabilizerEvent>(2);
        text = text.Trim();

        if (text.Length == 0)
        {
            _candidate = null;
            if (_shown is null) return events;
            if (_emptySince == DateTime.MinValue) { _emptySince = now; _changedWhileEmpty = regionChanged; }
            else _changedWhileEmpty |= regionChanged;

            var empty = now - _emptySince;
            if (empty >= ClearAfter && (_changedWhileEmpty || empty >= HoldUnchanged)) Clear(now, events);
            return events;
        }

        _emptySince = DateTime.MinValue;
        _changedWhileEmpty = false;

        // Ekrandakiyle aynı altyazı: genelde bir şey yapılmaz. Harf harf yazılan altyazıda ise eksik hali
        // gösterilmiş olabilir; metin belirgin uzadıysa aynı numarayla "düzeltildi" olayı çıkar (yeniden çevrilir).
        // Konuşmacı etiketi okumadan okumaya gelip gidebilir ("ANYA: Hi there." ↔ "Hi there."): karşılaştırma
        // hem tam metinle hem etiketsiz gövdeyle yapılır, böylece etiket yüzünden silinip yeniden gösterilmez (H2).
        if (_shown is not null && MatchesShown(text, _shown))
        {
            _candidate = null;
            var (sp, bd) = TextTools.SplitSpeaker(text);
            var shownBody = _shown.Text;
            if (bd.Length >= shownBody.Length + 3 && !TextTools.EndsLikeSentence(shownBody) && !TextTools.LooksGarbled(text))
            {
                _shown = _shown with { Text = bd, Speaker = sp ?? _shown.Speaker, Carried = sp is null && _shown.Carried };
                events.Add(new StabilizerEvent(StabilizerEventKind.Revised, _shown.Id, _shown.Text, _shown.Speaker));
            }
            return events;
        }

        // Aday güncelle.
        if (_candidate is not null && SameText(text, _candidate.Text))
        {
            _candidate.Reads++;
            if (!string.Equals(text, _candidate.Text, StringComparison.Ordinal))
            {
                _candidate.SameSince = now;
                // Uzayan metin (harf harf yazılan altyazı) en uzun haliyle tutulur.
                if (text.Length >= _candidate.Text.Length) _candidate.Text = text;
            }
        }
        else
        {
            _candidate = new Candidate(text, now);
        }

        if (!IsReady(_candidate, now)) return events;
        return Accept(now, events);
    }

    /// <summary>
    /// Sessizlik bekçisi için: bekleyen aday henüz eşiği geçmediyse de kabul edilir (bir kez zorla çevirme, Analiz §5.10).
    /// Aday yoksa ya da zaten ekrandaki satırsa bir şey yapmaz.
    /// </summary>
    public IReadOnlyList<StabilizerEvent> ForceAccept(DateTime now)
    {
        var events = new List<StabilizerEvent>(2);
        if (_candidate is null) return events;
        return Accept(now, events);
    }

    /// <summary>Okuma görüldü ama işlenmedi (oturmuş metin): boşluk sayacı sıfırlanır, altyazı silinmez.</summary>
    public void NoteSeen()
    {
        _emptySince = DateTime.MinValue;
        _changedWhileEmpty = false;
    }

    private IReadOnlyList<StabilizerEvent> Accept(DateTime now, List<StabilizerEvent> events)
    {
        var accepted = _candidate!.Text;
        _candidate = null;
        if (_shown is not null) Clear(now, events);

        var (speaker, body) = TextTools.SplitSpeaker(accepted);
        if (_lastCleared is not null && now - _lastClearedAt <= RestoreWithin && MatchesShown(accepted, _lastCleared))
        {
            _shown = _lastCleared;
            events.Add(new StabilizerEvent(StabilizerEventKind.Restored, _shown.Id, _shown.Text, _shown.Speaker));
            return events;
        }

        var carried = false;
        if (speaker is null && _lastSpeaker is not null && now - _lastSpeakerAt <= SpeakerCarry)
        {
            speaker = _lastSpeaker;
            carried = true;
        }
        _shown = new Line(_nextId++, body, speaker, carried);
        if (speaker is not null) { _lastSpeaker = speaker; _lastSpeakerAt = now; }
        events.Add(new StabilizerEvent(StabilizerEventKind.Shown, _shown.Id, body, speaker));
        return events;
    }

    /// <summary>Oturum sıfırlama (kaynak ya da oyun değişti).</summary>
    public void Reset()
    {
        _shown = null;
        _candidate = null;
        _lastCleared = null;
        _emptySince = DateTime.MinValue;
        _lastSpeaker = null;
    }

    private bool IsReady(Candidate c, DateTime now)
    {
        if (TextTools.LooksGarbled(c.Text)) return c.Reads >= Reads && now - c.SameSince >= GarbledWait;
        if (c.Reads >= Reads)
        {
            // Doğru modu: cümle bitmediyse kısa süre daha beklenir (devamı gelebilir); süre dolunca olduğu gibi geçer.
            return IncompleteWait <= TimeSpan.Zero || TextTools.EndsLikeSentence(c.Text) || now - c.First >= IncompleteWait;
        }
        return TextTools.EndsLikeSentence(c.Text);
    }

    private void Clear(DateTime now, List<StabilizerEvent> events)
    {
        if (_shown is null) return;
        events.Add(new StabilizerEvent(StabilizerEventKind.Cleared, _shown.Id, _shown.Text, _shown.Speaker));
        if (_shown.Speaker is not null) _lastSpeakerAt = now; // süre, satırın ekrandan kalktığı andan sayılır
        _lastCleared = _shown;
        _lastClearedAt = now;
        _shown = null;
        _emptySince = DateTime.MinValue;
    }

    /// <summary>Yeni metin, eskisinin sonuna eklenerek mi uzadı? (Harf harf yazılan altyazı.)</summary>
    private static bool IsGrowthOf(string text, string shown)
    {
        var a = TextTools.Fold(shown);
        var b = TextTools.Fold(text);
        return a.Length >= 8 && b.Length > a.Length && b.StartsWith(a, StringComparison.Ordinal);
    }

    /// <summary>İki okuma aynı satır mı? Tam metin ya da konuşmacı etiketi atılmış gövde benzerse evet.</summary>
    private static bool SameText(string a, string b) =>
        TextTools.Similarity(a, b) >= SameLine
        || TextTools.Similarity(TextTools.SplitSpeaker(a).Text, TextTools.SplitSpeaker(b).Text) >= SameLine;

    private static bool MatchesShown(string text, Line shown)
    {
        var full = FullText(shown);
        var body = TextTools.SplitSpeaker(text).Text;
        return SameText(text, full) || SameText(body, shown.Text) || IsGrowthOf(text, full) || IsGrowthOf(body, shown.Text);
    }

    private static string FullText(Line l) => l.Speaker is null || l.Carried ? l.Text : $"{l.Speaker}: {l.Text}";
}

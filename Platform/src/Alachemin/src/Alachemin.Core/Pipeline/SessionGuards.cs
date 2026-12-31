using Alachemin.Core.Reading;

namespace Alachemin.Core.Pipeline;

/// <summary>
/// "Oturmuş metin" belleği (Analiz §5.5): karar verilmiş (gösterilmiş) satır ekranda kaldıkça yeniden işlenmez;
/// <see cref="ForgetAfter"/> boyunca görünmezse unutulur. Karşılaştırma konuşmacı etiketinden bağımsızdır.
/// Satır belirgin uzadıysa (harf harf yazılan altyazı) oturmuş sayılmaz, kararlılaştırıcıya gider.
/// </summary>
public sealed class SettledText
{
    public static readonly TimeSpan ForgetAfter = TimeSpan.FromMilliseconds(1500);

    private sealed record Entry(string Body, DateTime LastSeen);
    private readonly List<Entry> _entries = [];

    public int Count => _entries.Count;

    /// <summary>Karar verilen satırı belleğe yazar (zaten benzeri varsa tazeler).</summary>
    public void Remember(string text, DateTime now)
    {
        var body = Body(text);
        if (body.Length == 0) return;
        _entries.RemoveAll(e => TextTools.Similarity(e.Body, body) >= SubtitleStabilizer.SameLine);
        _entries.Add(new Entry(body, now));
    }

    /// <summary>Okunan metin oturmuş bir satırın aynısı mı? Öyleyse görülme zamanı tazelenir.</summary>
    public bool IsSettled(string text, DateTime now)
    {
        _entries.RemoveAll(e => now - e.LastSeen > ForgetAfter);
        var body = Body(text);
        for (var i = 0; i < _entries.Count; i++)
        {
            var e = _entries[i];
            if (TextTools.Similarity(body, e.Body) < SubtitleStabilizer.SameLine) continue;
            if (body.Length >= e.Body.Length + 3) continue; // uzadı: yeniden işlenmeli
            _entries[i] = e with { LastSeen = now };
            return true;
        }
        return false;
    }

    /// <summary>Satır ekrandan kalktı (kararlılaştırıcı sildi).</summary>
    public void Forget(string text)
    {
        var body = Body(text);
        _entries.RemoveAll(e => TextTools.Similarity(e.Body, body) >= SubtitleStabilizer.SameLine);
    }

    public void Reset() => _entries.Clear();

    private static string Body(string text) => TextTools.SplitSpeaker(text.Trim()).Text;
}

/// <summary>
/// Bayat çeviri ayıklama (Analiz §5.9): satır ekrandan çıkalı <see cref="StaleAfter"/>'dan fazla olduysa,
/// sırada bekleyen çevirisi atılır (ekrana basılmaz). Satır geri gelirse bayatlık kalkar.
/// </summary>
public sealed class StaleTracker
{
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMilliseconds(2500);

    private readonly Dictionary<long, DateTime> _gone = [];

    public void Gone(long id, DateTime now) => _gone[id] = now;
    public void Back(long id) => _gone.Remove(id);
    public void Reset() => _gone.Clear();

    public bool IsStale(long id, DateTime now) => _gone.TryGetValue(id, out var at) && now - at > StaleAfter;

    /// <summary>Bellek şişmesin: çok eski kayıtlar atılır.</summary>
    public void Prune(DateTime now)
    {
        if (_gone.Count < 64) return;
        foreach (var k in _gone.Where(p => now - p.Value > TimeSpan.FromMinutes(1)).Select(p => p.Key).ToArray())
            _gone.Remove(k);
    }
}

/// <summary>
/// Sessizlik bekçisi (Analiz §5.10): yazı ekranda <see cref="After"/> boyunca durduğu halde hiçbir şey gösterilmediyse
/// (ör. eşiğin altında takıldı) bir kez zorla çevirtir. <see cref="Feed"/> her okumada, <see cref="NoteShown"/> her
/// gösterimde çağrılır; <see cref="Feed"/> true dönerse çağıran kararlılaştırıcıyı zorlar.
/// </summary>
public sealed class SilenceWatch
{
    public static readonly TimeSpan After = TimeSpan.FromSeconds(10);

    private string _text = "";
    private DateTime _since;
    private bool _shown;
    private bool _forced;

    public bool Feed(string text, DateTime now)
    {
        text = text.Trim();
        if (text.Length == 0) { _text = ""; return false; }
        if (_text.Length == 0 || TextTools.Similarity(text, _text) < SubtitleStabilizer.SameLine)
        {
            _text = text; _since = now; _shown = false; _forced = false;
            return false;
        }
        if (_shown || _forced || now - _since < After) return false;
        _forced = true;
        return true;
    }

    public void NoteShown() => _shown = true;
    public void Reset() { _text = ""; _shown = false; _forced = false; }
}

/// <summary>
/// Kırpılmış satır koruması (OCR bulgusu H3): kutusu altyazı alanının üst/alt kenarına değen satır yarım okunmuş
/// olabilir. Böyle okuma en çok <see cref="MaxHold"/> bekletilir; kenara değmeyen okuma gelirse bekleme biter,
/// gelmezse olduğu gibi kabul edilir. Zaman dışarıdan verilir.
/// </summary>
public sealed class ClipGuard
{
    public const double EdgeFraction = 0.02;
    public static readonly TimeSpan MaxHold = TimeSpan.FromMilliseconds(600);

    private DateTime? _holdSince;

    public bool IsHolding => _holdSince is not null;

    public static bool Touches(IReadOnlyList<OcrLine> lines)
    {
        foreach (var l in lines)
        {
            if (l.Height <= 0 || l.Text.Trim().Length == 0) continue;
            if (l.Y <= EdgeFraction || l.Y + l.Height >= 1 - EdgeFraction) return true;
        }
        return false;
    }

    /// <returns>true = bu okuma bekletilsin (kararlılaştırıcıya verilmesin).</returns>
    public bool ShouldHold(IReadOnlyList<OcrLine> lines, DateTime now)
    {
        if (!Touches(lines)) { _holdSince = null; return false; }
        _holdSince ??= now;
        return now - _holdSince.Value < MaxHold;
    }

    /// <summary>Bekletme süresi doldu mu (yeni okuma gelmediyse bekleyen okuma kabul edilmeli)?</summary>
    public bool HoldExpired(DateTime now) => _holdSince is { } s && now - s >= MaxHold;

    /// <summary>Boş okuma / yeni oturum: bekletme biter.</summary>
    public void Reset() => _holdSince = null;
}

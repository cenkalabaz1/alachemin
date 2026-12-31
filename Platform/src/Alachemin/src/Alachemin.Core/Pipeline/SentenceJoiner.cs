namespace Alachemin.Core.Pipeline;

/// <summary>
/// Bölünmüş cümleleri birleştirir. Oyun ve dizi altyazıları uzun cümleyi iki karta böler; kayan altyazı
/// (YouTube) ise önceki satırın sonunu yeni satırda tekrar eder. Yarım satırı tek başına çevirmek bozuk
/// Türkçe verir (özne/yüklem farklı kartta). Bu sınıf yeni satırı, hemen önceki yarım satırla (bitiş
/// noktalaması yoksa, aynı konuşmacıysa ve kısa süre içindeyse) tek cümle olarak çeviriye verir; ekranda
/// o an duran kartın yerine tüm cümlenin çevirisi gösterilir. Bekletme yoktur: ilk yarı yine hemen çevrilir.
/// </summary>
public sealed class SentenceJoiner
{
    /// <summary>Yarım satırdan sonra devamın gelmesi beklenen en uzun süre.</summary>
    public TimeSpan Window { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Birleşik metin bundan uzunsa birleştirme yapılmaz (kayan altyazıda sonsuz büyümesin).</summary>
    public int MaxChars { get; init; } = 240;

    /// <summary>Hız modunun devam bekleme süresini uygular.</summary>
    public void Apply(Settings.SpeedTuning t) => Window = TimeSpan.FromSeconds(t.JoinSeconds);

    private long _currentId = -1;
    private string? _current;
    private string? _speaker;
    private string _prefix = "";
    private DateTime _at;

    public void Reset()
    {
        _currentId = -1;
        _current = null;
        _speaker = null;
        _prefix = "";
    }

    /// <summary>Çevrilecek metni döndürür (birleşik ya da satırın kendisi).</summary>
    /// <param name="id">Kararlılaştırıcının satır numarası; aynı numara = aynı satırın büyümüş/düzeltilmiş hâli.</param>
    public string Prepare(long id, string text, string? speaker, DateTime now)
    {
        text = text.Trim();
        if (id != _currentId)
        {
            var continues = _current is not null
                            && IsIncomplete(_current)
                            && LooksLikeContinuation(_current!, text)
                            && now - _at <= Window
                            && string.Equals(_speaker, speaker, StringComparison.OrdinalIgnoreCase);
            _prefix = continues ? Join(_prefix, _current!) : "";
            if (_prefix.Length + text.Length > MaxChars) _prefix = "";
            _currentId = id;
            _speaker = speaker;
        }
        _current = text;
        _at = now;
        return _prefix.Length == 0 ? text : Join(_prefix, text);
    }

    /// <summary>
    /// Yeni satır öncekinin devamı gibi mi başlıyor: küçük harf ya da "..." ile; virgülle biten satırdan sonra
    /// "I" ile de ("Go on ahead," + "I'll catch up…"). "Was she acting weird, or..." + "No more than usual."
    /// gibi yarıda bırakılmış soru ile yeni kişinin cevabı birleşmesin.
    /// </summary>
    public static bool LooksLikeContinuation(string previous, string next)
    {
        var n = next.TrimStart().TrimStart('\x27', '"', '‘', '’', '“').TrimStart();
        if (n.Length == 0) return false;
        if (n.StartsWith("...", StringComparison.Ordinal) || n[0] == '…') return true;
        if (char.IsLower(n[0])) return true;
        var p = previous.TrimEnd();
        return p.EndsWith(',') && (n.StartsWith("I ", StringComparison.Ordinal) || n.StartsWith("I'", StringComparison.Ordinal) || n.StartsWith("I’", StringComparison.Ordinal));
    }

    /// <summary>Cümle bitiş işaretiyle bitmiyorsa yarımdır ("…" ve "--" de devam işaretidir).</summary>
    public static bool IsIncomplete(string text)
    {
        var t = text.TrimEnd().TrimEnd('"', '\'', '”', '’', ')', ']', '»');
        if (t.Length == 0) return false;
        if (t.EndsWith("...", StringComparison.Ordinal) || t.EndsWith('…') || t.EndsWith("--", StringComparison.Ordinal) || t.EndsWith('-'))
            return true;
        return t[^1] is not ('.' or '!' or '?');
    }

    /// <summary>
    /// İki parçayı birleştirir. Kayan altyazıda ikinci parça birincinin sonunu tekrar eder; en uzun ortak
    /// sözcük dizisi (en az 2 sözcük) bir kez yazılır. Sonraki parça öncekini içeriyorsa (büyüme) yalnız o kalır.
    /// </summary>
    public static string Join(string first, string second)
    {
        if (first.Length == 0) return second;
        if (second.Length == 0) return first;
        if (second.StartsWith(first, StringComparison.OrdinalIgnoreCase)) return second;
        if (first.EndsWith(second, StringComparison.OrdinalIgnoreCase)) return first;

        var a = first.TrimEnd('.', '…', ' ').TrimEnd().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var b = second.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var n = Math.Min(a.Length, b.Length); n >= 2; n--)
        {
            var match = true;
            for (var i = 0; i < n && match; i++)
                match = Norm(a[a.Length - n + i]) == Norm(b[i]);
            if (match) return (string.Join(' ', a) + " " + string.Join(' ', b.Skip(n))).Trim();
        }
        // "…" ile biten parçanın üç noktası birleşince düşer: "I was going to..." + "...tell you" → "I was going to tell you".
        var left = first.TrimEnd();
        if (left.EndsWith("...", StringComparison.Ordinal)) left = left[..^3];
        else if (left.EndsWith('…')) left = left[..^1];
        var right = second.TrimStart().TrimStart('.', '…').TrimStart();
        return (left.TrimEnd().TrimEnd('-').TrimEnd() + " " + right).Trim();
    }

    private static string Norm(string w) => w.Trim('.', ',', '!', '?', '"', '\'', '…').ToLowerInvariant();
}

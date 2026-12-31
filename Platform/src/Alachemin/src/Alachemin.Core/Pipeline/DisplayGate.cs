using Alachemin.Core.Settings;

namespace Alachemin.Core.Pipeline;

/// <summary>
/// Çıkışların (katman, OBS, TV) önündeki gösterim süresi kapısı (SONRA-PATCH 3). Oturumdan gelen durumları alır;
/// çeviri ekranda en az <see cref="DisplayTiming.MinSeconds"/> ve okuma hızına göre gereken süre kadar kalır, orijinal
/// kalktıktan sonra <see cref="DisplayTiming.HoldSeconds"/> daha tutulur, en çok <see cref="DisplayTiming.MaxSeconds"/> görünür.
/// Saat dışarıdan verilir; <see cref="Tick"/> zamanlayıcıdan çağrılır.
/// </summary>
public sealed class DisplayGate(Func<DisplayTiming> timing, Func<DateTime> clock, Action<SubtitleState> emit)
{
    private readonly Lock _lock = new();
    private SubtitleState _shown = SubtitleState.Empty;
    private string _shownText = "";
    private bool _has;
    private DateTime _shownAt;
    private DateTime? _emptyAt;
    private SubtitleState? _pending;
    private (long Id, string Text)? _expired;

    private static string? TextOf(SubtitleState s) => s.Status switch
    {
        SubtitleStatus.Ready or SubtitleStatus.Translating => s.Target,
        SubtitleStatus.Failed => s.Error,
        _ => null,
    };

    private bool _frozen;

    /// <summary>
    /// Duraklatıldı: ekrandaki satır olduğu gibi kalır (süre dolsa da kalkmaz), yeni durumlar çıkışa gitmez.
    /// Sürdürülünce bekleyen süreler baştan sayılır; çağıran güncel durumu yeniden <see cref="Feed"/> eder.
    /// </summary>
    public bool Frozen
    {
        get { lock (_lock) return _frozen; }
        set
        {
            lock (_lock)
            {
                if (_frozen == value) return;
                _frozen = value;
                if (!value) { _pending = null; _shownAt = clock(); if (_emptyAt is not null) _emptyAt = clock(); }
            }
        }
    }

    public void Feed(SubtitleState s)
    {
        lock (_lock)
        {
            if (_frozen) return;
            var now = clock();
            var t = timing().Sanitized();
            var text = TextOf(s);
            if (string.IsNullOrWhiteSpace(text))
            {
                if (s.Status == SubtitleStatus.Empty)
                {
                    // Bekleyen kısa satır atılmaz: sırası gelince gösterilir, sonra süresi dolunca kalkar.
                    if (!_has) emit(s);
                    else _emptyAt ??= now; // kalkış Tick'te, süreler dolunca
                    return;
                }
                // Çevirisi henüz olmayan yeni satır: eskisi ekranda kalır, yoksa durum olduğu gibi geçer.
                _emptyAt = null;
                if (!_has) emit(s);
                return;
            }
            _emptyAt = null;
            if (_expired is { } x && x.Id == s.Id && x.Text == text) return; // süresi dolmuş satır yeniden belirmez
            if (!_has) { Show(s, text, now); return; }
            if (s.Id == _shown.Id)
            {
                _pending = null; // ekrandaki satır geri geldi: bekleyen satır onun üstüne yazılmasın
                if (text != _shownText) Show(s, text, now);
                else { _shown = s; emit(s); }
                return;
            }
            if ((now - _shownAt).TotalSeconds >= t.MinSeconds) Show(s, text, now);
            else _pending = s;
        }
    }

    public void Tick()
    {
        lock (_lock)
        {
            if (!_has || _frozen) return;
            var now = clock();
            var t = timing().Sanitized();
            var shownFor = (now - _shownAt).TotalSeconds;
            if (_pending is { } p && shownFor >= t.MinSeconds)
            {
                Show(p, TextOf(p) ?? "", now);
                return;
            }
            if (t.MaxSeconds > 0 && shownFor >= t.MaxSeconds)
            {
                _expired = (_shown.Id, _shownText);
                Hide();
                return;
            }
            if (_emptyAt is { } e)
            {
                var clearAt = Later(e.AddSeconds(t.HoldSeconds), _shownAt.AddSeconds(Required(t, _shownText)));
                if (t.MaxSeconds > 0) clearAt = Earlier(clearAt, _shownAt.AddSeconds(t.MaxSeconds));
                if (now >= clearAt) { _expired = null; Hide(); }
            }
        }
    }

    /// <summary>Süreleri beklemeden hemen temizler (oturum durdu).</summary>
    public void ClearNow()
    {
        lock (_lock)
        {
            _expired = null;
            Hide();
        }
    }

    /// <summary>Metnin ekranda kalması gereken en az süre (sn): en kısa süre ile okuma süresinin büyüğü.</summary>
    public static double Required(DisplayTiming t, string text)
    {
        var read = t.CharsPerSecond > 0 ? text.Length / t.CharsPerSecond : 0;
        return Math.Max(t.MinSeconds, read);
    }

    private void Show(SubtitleState s, string text, DateTime now)
    {
        _shown = s;
        _shownText = text;
        _shownAt = now;
        _has = true;
        _pending = null;
        _expired = null;
        emit(s);
    }

    private void Hide()
    {
        _has = false;
        _pending = null;
        _emptyAt = null;
        _shown = SubtitleState.Empty;
        emit(SubtitleState.Empty);
    }

    private static DateTime Later(DateTime a, DateTime b) => a > b ? a : b;
    private static DateTime Earlier(DateTime a, DateTime b) => a < b ? a : b;
}

namespace Alachemin.Core.Pipeline;

/// <summary>
/// "Önceki satırları üstte tut": ekranda gösterilen çevirinin yerini yenisi alınca eski çeviriyi (en çok
/// <see cref="Capacity"/> tane) kısa süre hatırlar; çıkışlar bunları yeni satırın üstünde soluk çizer.
/// Yalnız hazır (çevirisi tamam) satırlar sayılır; "çevriliyor" durumunda eski metin taşınsa da yeni satır sayılmaz.
/// Ekran boşalınca (satır kalktı) yığın silinir. Saat dışarıdan verilir.
/// </summary>
public sealed class LineStack
{
    public const int Capacity = 2;

    /// <summary>Yedek satırın üstte kalabileceği en uzun süre (yeni konuşma başlamışsa eski satır asılı kalmasın).</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(12);

    private readonly List<(StackedLine Line, DateTime At)> _previous = [];
    private long _currentId = -1;
    private StackedLine? _current;

    /// <summary>Gelen çıkış durumunu işler; üstte gösterilecek önceki satırları (eskiden yeniye) döndürür.</summary>
    public IReadOnlyList<StackedLine> Observe(SubtitleState s, DateTime now)
    {
        if (s.Status == SubtitleStatus.Empty)
        {
            _previous.Clear();
            _current = null;
            _currentId = -1;
            return [];
        }
        if (s.Status == SubtitleStatus.Ready && !string.IsNullOrWhiteSpace(s.Target))
        {
            var line = new StackedLine(s.Speaker, s.Target!);
            if (_current is not null && s.Id != _currentId && _current.Text != line.Text)
            {
                _previous.Add((_current, now));
                if (_previous.Count > Capacity) _previous.RemoveAt(0);
            }
            _current = line;
            _currentId = s.Id;
        }
        _previous.RemoveAll(p => now - p.At > MaxAge);
        return _previous.Select(p => p.Line).ToArray();
    }

    /// <summary>Çıkış durumuna <paramref name="count"/> kadar önceki satırı ekler (0 = kapalı; durum olduğu gibi döner).</summary>
    public SubtitleState Annotate(SubtitleState s, DateTime now, int count)
    {
        var all = Observe(s, now);
        if (count <= 0 || all.Count == 0) return s;
        return s with { Previous = all.Skip(Math.Max(0, all.Count - count)).ToArray() };
    }

    public void Reset()
    {
        _previous.Clear();
        _current = null;
        _currentId = -1;
    }
}

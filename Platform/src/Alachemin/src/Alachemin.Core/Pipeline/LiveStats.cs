namespace Alachemin.Core.Pipeline;

/// <summary>Ana sayfadaki canlı sayaçlar. Boş pencerede hepsi 0'dır.</summary>
/// <param name="LinesPerMinute">Pencere içindeki satır sayısı ÷ pencere dakikası (her zaman tam pencereye bölünür; çalışmaya yeni başlanmışsa değer düşük görünür).</param>
/// <param name="AverageMs">Motorun gerçekten çevirdiği (süresi &gt; 0) satırların ortalama süresi.</param>
/// <param name="LastMs">En son motor çevirisinin süresi (pencere dışına çıksa da son değer kalır).</param>
/// <param name="CacheHitPercent">Pencerede önbellek/kalıp isabeti olan satırların yüzdesi (0–100).</param>
public sealed record LiveStatsSnapshot(double LinesPerMinute, long AverageMs, long LastMs, int CacheHitPercent, int Lines);

/// <summary>
/// Son <see cref="Window"/> (varsayılan 5 dk) içinde çevrilen satırların yuvarlanan istatistiği. Saat dışarıdan verilir;
/// iş parçacığı güvenlidir. Bellek: en çok <see cref="MaxEntries"/> kayıt.
/// </summary>
public sealed class LiveStats
{
    public const int MaxEntries = 2000;

    private readonly Lock _lock = new();
    private readonly Queue<(DateTime At, long Ms, bool Cached)> _items = new();
    private long _lastMs;

    public TimeSpan Window { get; init; } = TimeSpan.FromMinutes(5);

    /// <param name="ms">Çeviri süresi; önbellek/kalıp isabetinde 0.</param>
    /// <param name="fromCache">Önbellekten ya da kalıp tablosundan geldi.</param>
    public void Record(DateTime now, long ms, bool fromCache)
    {
        lock (_lock)
        {
            _items.Enqueue((now, Math.Max(0, ms), fromCache));
            while (_items.Count > MaxEntries) _items.Dequeue();
            if (!fromCache && ms > 0) _lastMs = ms;
            Trim(now);
        }
    }

    public LiveStatsSnapshot Snapshot(DateTime now)
    {
        lock (_lock)
        {
            Trim(now);
            var total = _items.Count;
            if (total == 0) return new LiveStatsSnapshot(0, 0, _lastMs, 0, 0);
            var timed = _items.Where(i => !i.Cached && i.Ms > 0).Select(i => i.Ms).ToArray();
            var cached = _items.Count(i => i.Cached);
            return new LiveStatsSnapshot(
                Math.Round(total / Window.TotalMinutes, 1),
                timed.Length == 0 ? 0 : (long)Math.Round(timed.Average()),
                _lastMs,
                (int)Math.Round(100.0 * cached / total),
                total);
        }
    }

    public void Reset()
    {
        lock (_lock) { _items.Clear(); _lastMs = 0; }
    }

    private void Trim(DateTime now)
    {
        while (_items.Count > 0 && now - _items.Peek().At > Window) _items.Dequeue();
    }
}

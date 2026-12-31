namespace Alachemin.Core.Dubbing;

/// <summary>
/// Dublaj kuyruğunun politikası (spec §10 "Kuyruk"): en çok <see cref="Capacity"/> bekleyen satır.
/// "Kessin" açıkken yeni satır bekleyenleri siler ve çalanı kesmeyi ister; kapalıyken çalana dokunmaz,
/// kuyruk doluysa en eski bekleyen düşer. Saf mantık: sentez/çalma çağıranda.
/// </summary>
public sealed class SpeechQueue<T>
{
    public const int Capacity = 3;

    private readonly object _gate = new();
    private readonly LinkedList<T> _pending = new();

    /// <param name="Dropped">Kuyruktan atılan (artık okunmayacak) satırlar.</param>
    /// <param name="CutPlaying">Çalan okuma kesilmeli mi.</param>
    public sealed record Offered(IReadOnlyList<T> Dropped, bool CutPlaying);

    public int Count { get { lock (_gate) return _pending.Count; } }

    public Offered Offer(T item, bool interrupt)
    {
        lock (_gate)
        {
            var dropped = new List<T>();
            if (interrupt)
            {
                dropped.AddRange(_pending);
                _pending.Clear();
            }
            else
            {
                while (_pending.Count >= Capacity)
                {
                    dropped.Add(_pending.First!.Value);
                    _pending.RemoveFirst();
                }
            }
            _pending.AddLast(item);
            return new Offered(dropped, interrupt);
        }
    }

    public bool TryTake(out T item)
    {
        lock (_gate)
        {
            if (_pending.First is null) { item = default!; return false; }
            item = _pending.First.Value;
            _pending.RemoveFirst();
            return true;
        }
    }

    public IReadOnlyList<T> Clear()
    {
        lock (_gate)
        {
            var all = _pending.ToArray();
            _pending.Clear();
            return all;
        }
    }
}

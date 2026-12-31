using Alachemin.Core.Pipeline;

namespace Alachemin.Core.Translation;

/// <summary>Önceki bir altyazı ve çevirisi (bağlam için).</summary>
public sealed record ContextPair(string Source, string Target, string? Speaker);

/// <summary>Sözlükte sabitlenmiş terim: kaynak → hedef (hedef boşsa terim çevrilmeden korunur).</summary>
public sealed record GlossaryTerm(string Source, string Target);

/// <summary>Tek bir altyazının çeviri isteği.</summary>
public sealed record TranslationRequest
{
    public required string Text { get; init; }
    public string? Speaker { get; init; }
    public IReadOnlyList<ContextPair> Context { get; init; } = [];
    public string? GameName { get; init; }
    public IReadOnlyList<GlossaryTerm> Glossary { get; init; } = [];
    public string ExtraInstruction { get; init; } = "";
    /// <summary>Hitap "sen" olsun (oyun diyaloğu çoğunlukla samimi).</summary>
    public bool Informal { get; init; }
    public string SourceLanguage { get; init; } = "en";
    public string TargetLanguage { get; init; } = "tr";
}

public sealed record TranslationResult(string Text, string Engine, long Milliseconds, bool FromCache);

/// <summary>Bir çeviri motoru. Uygulamalar iş parçacığı güvenli olmalı.</summary>
public interface ITranslator
{
    /// <summary>Kısa ad (önbellek anahtarı ve günlük için), örn. "deepl", "claude:claude-opus-5-5".</summary>
    string Name { get; }

    Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct);
}

/// <summary>Kullanıcıya gösterilecek, anlaşılır çeviri hatası (anahtar yok, sunucu yanıt vermedi, vb.).</summary>
public class TranslationException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Son birkaç altyazıyı ve çevirisini tutar. Oyun ya da kaynak değişince <see cref="Reset"/> çağrılır:
/// bir oyunun bağlamı diğerine sızmaz.
/// </summary>
public sealed class ContextWindow(int size = 3)
{
    private readonly LinkedList<(long Id, ContextPair Pair)> _items = new();
    private readonly Lock _lock = new();

    public int Size { get; } = size;

    public IReadOnlyList<ContextPair> Snapshot()
    {
        lock (_lock) return _items.Select(i => i.Pair).ToArray();
    }

    /// <summary>Çeviriyi ekler; aynı numaralı satır varsa (düzeltilmiş altyazı) yerine yazar.</summary>
    public void Add(long id, ContextPair pair)
    {
        lock (_lock)
        {
            for (var node = _items.First; node is not null; node = node.Next)
                if (node.Value.Id == id) { node.Value = (id, pair); return; }
            _items.AddLast((id, pair));
            while (_items.Count > Size) _items.RemoveFirst();
        }
    }

    public void Reset()
    {
        lock (_lock) _items.Clear();
    }
}

/// <summary>
/// Çeviri önbelleği (en son kullanılanı tutar). Anahtar: motor + konuşmacı + katlanmış metin.
/// Bağlam anahtara girmez; aynı cümle aynı oyunda hemen hep aynı çevrilir ve tekrar sormak hem gecikme hem para.
/// </summary>
public sealed class TranslationCache(int capacity = 2000)
{
    private readonly Dictionary<string, LinkedListNode<(string Key, string Value)>> _map = new();
    private readonly LinkedList<(string Key, string Value)> _order = new();
    private readonly Lock _lock = new();

    public int Count { get { lock (_lock) return _map.Count; } }

    public static string KeyOf(string engine, TranslationRequest r) =>
        $"{engine}\u001f{r.TargetLanguage}\u001f{r.Speaker}\u001f{TextTools.Fold(r.Text)}";

    public bool TryGet(string key, out string value)
    {
        lock (_lock)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                value = node.Value.Value;
                return true;
            }
        }
        value = "";
        return false;
    }

    public void Set(string key, string value)
    {
        lock (_lock)
        {
            if (_map.TryGetValue(key, out var old)) _order.Remove(old);
            var node = _order.AddFirst((key, value));
            _map[key] = node;
            while (_map.Count > capacity)
            {
                var last = _order.Last!;
                _order.RemoveLast();
                _map.Remove(last.Value.Key);
            }
        }
    }

    public void Clear()
    {
        lock (_lock) { _map.Clear(); _order.Clear(); }
    }
}

using System.Text.Json;

namespace Alachemin.Core.Pipeline;

/// <summary>Geçmişteki tek satır (spec §5.11).</summary>
public sealed record HistoryEntry(DateTime Time, string? Speaker, string Source, string Target, string? Engine, long Milliseconds);

/// <summary>
/// Ekranda gösterilen son satırların geçmişi: en çok <see cref="Capacity"/> kayıt, iş parçacığı güvenli.
/// Dosyaya (history.json) ertelenmiş ve atomik yazılır; bozuk dosya boş başlatır. Arka plan zamanlayıcısı
/// <see cref="Add"/> sonrası <see cref="SaveDelay"/> bekler; <see cref="Flush"/> hemen yazar (testler ve çıkış).
/// </summary>
public sealed class SubtitleHistory : IDisposable
{
    public const int Capacity = 200;
    public static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(2);

    private readonly object _gate = new();
    private readonly List<HistoryEntry> _items = []; // eskiden yeniye
    private readonly string? _path;
    private readonly Action<string>? _log;
    private readonly Timer? _timer;
    private bool _dirty;

    /// <param name="path">history.json yolu; null ise yalnız bellekte tutulur.</param>
    public SubtitleHistory(string? path = null, Action<string>? log = null)
    {
        _path = path;
        _log = log;
        Load();
        if (_path is not null) _timer = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public event Action<HistoryEntry>? Added;

    public void Add(HistoryEntry entry)
    {
        lock (_gate)
        {
            _items.Add(entry);
            if (_items.Count > Capacity) _items.RemoveRange(0, _items.Count - Capacity);
            _dirty = true;
        }
        _timer?.Change(SaveDelay, Timeout.InfiniteTimeSpan);
        Added?.Invoke(entry);
    }

    /// <summary>En yeni başta.</summary>
    public IReadOnlyList<HistoryEntry> Snapshot()
    {
        lock (_gate) return _items.AsEnumerable().Reverse().ToArray();
    }

    public void Clear()
    {
        lock (_gate)
        {
            _items.Clear();
            _dirty = true;
        }
        Flush();
    }

    /// <summary>Bekleyen değişikliği hemen dosyaya yazar.</summary>
    public void Flush()
    {
        if (_path is null) return;
        string json;
        lock (_gate)
        {
            if (!_dirty) return;
            json = JsonSerializer.Serialize(_items);
            _dirty = false;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            Settings.AtomicFile.Write(_path, json);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) // zamanlayıcıda yakalanmazsa uygulama kapanır
        {
            lock (_gate) _dirty = true;
            _log?.Invoke("Geçmiş yazılamadı: " + error.Message);
        }
    }

    private void Load()
    {
        if (_path is null || !File.Exists(_path)) return;
        try
        {
            var loaded = JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(_path));
            if (loaded is null) return;
            var valid = loaded.Where(e => e is not null && e.Source is not null && e.Target is not null).ToList();
            _items.AddRange(valid.Count > Capacity ? valid.Skip(valid.Count - Capacity) : valid);
        }
        catch (Exception error) when (error is JsonException or IOException)
        {
            _items.Clear();
            _log?.Invoke("Geçmiş dosyası bozuk, boş başlatıldı: " + error.Message);
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        Flush();
    }
}

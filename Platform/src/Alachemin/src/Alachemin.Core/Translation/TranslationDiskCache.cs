using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Alachemin.Core.Pipeline;

namespace Alachemin.Core.Translation;

/// <summary>
/// Kalıcı çeviri önbelleği (spec §6.1): motor başına bir JSONL dosyası, açılışta (motorun ilk kullanımında) okunur,
/// yalnız sona eklenir. Dosya <see cref="MaxLines"/> satırı aşarsa yüklemede en eski satırlar atılıp dosya sıkıştırılır.
/// Anahtar motor + dil + konuşmacı + metin yanında OYUN adını, hitap/ek talimat durumunu ve metindeki sözlük terimlerini içerir;
/// böylece sözlük ya da oyun değişince eski çeviri yanlışlıkla gelmez (bellek önbelleği gibi temizlemeye gerek kalmaz).
/// Anahtar/sır yazılmaz; yalnız altyazı metni ve çevirisi.
/// </summary>
public sealed class TranslationDiskCache(string folder, int maxLines = 20_000)
{
    public const int DefaultMaxLines = 20_000;

    private sealed record Line(string K, string V);

    private readonly Dictionary<string, Dictionary<string, string>> _engines = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    public int MaxLines { get; } = Math.Max(10, maxLines);

    public static string KeyOf(string engine, TranslationRequest r)
    {
        var terms = string.Join(";", r.Glossary.OrderBy(t => t.Source, StringComparer.Ordinal).Select(t => t.Source + "=" + t.Target));
        var scope = $"{TextTools.Fold(r.GameName ?? "")}|{(r.Informal ? 1 : 0)}|{Hash(r.ExtraInstruction)}|{Hash(terms)}";
        return $"{TranslationCache.KeyOf(engine, r)}\u001f{scope}";
    }

    private static string Hash(string s) =>
        s.Length == 0 ? "" : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..12];

    public bool TryGet(string engine, string key, out string value)
    {
        lock (_lock)
        {
            if (Load(engine).TryGetValue(key, out var v)) { value = v; return true; }
        }
        value = "";
        return false;
    }

    public void Set(string engine, string key, string value)
    {
        lock (_lock)
        {
            var map = Load(engine);
            if (map.TryGetValue(key, out var old) && old == value) return;
            map[key] = value;
            try
            {
                Directory.CreateDirectory(folder);
                File.AppendAllText(PathOf(engine), JsonSerializer.Serialize(new Line(key, value)) + "\n");
            }
            catch (IOException) { /* Disk yazılamazsa bellek önbelleği yine çalışır. */ }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Tüm kalıcı önbellek dosyalarını siler (arayüzden "önbelleği temizle" için).</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _engines.Clear();
            try
            {
                if (Directory.Exists(folder))
                    foreach (var f in Directory.EnumerateFiles(folder, "cache-*.jsonl")) File.Delete(f);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private string PathOf(string engine) => Path.Combine(folder, "cache-" + Slug(engine) + ".jsonl");

    private static string Slug(string engine)
    {
        var sb = new StringBuilder();
        foreach (var ch in engine) sb.Append(char.IsLetterOrDigit(ch) || ch is '-' or '.' ? ch : '_');
        return sb.ToString();
    }

    private Dictionary<string, string> Load(string engine)
    {
        if (_engines.TryGetValue(engine, out var loaded)) return loaded;
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        _engines[engine] = map;
        var path = PathOf(engine);
        try
        {
            if (!File.Exists(path)) return map;
            // Sonraki satır öncekini ezer; sıra korunur (en eski başta).
            var order = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var count = 0;
            foreach (var raw in File.ReadLines(path))
            {
                count++;
                Line? line;
                try { line = JsonSerializer.Deserialize<Line>(raw); }
                catch (JsonException) { continue; } // yarım yazılmış son satır
                if (line is null || string.IsNullOrEmpty(line.K)) continue;
                if (!seen.Add(line.K)) order.Remove(line.K);
                order.Add(line.K);
                map[line.K] = line.V;
            }
            if (order.Count > MaxLines)
            {
                foreach (var k in order.Take(order.Count - MaxLines)) map.Remove(k);
                order.RemoveRange(0, order.Count - MaxLines);
            }
            // Fazla/yinelenen satır varsa dosyayı sıkıştır.
            if (count > order.Count)
            {
                var tmp = path + ".tmp";
                File.WriteAllLines(tmp, order.Select(k => JsonSerializer.Serialize(new Line(k, map[k]))));
                File.Move(tmp, path, overwrite: true);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return map;
    }
}

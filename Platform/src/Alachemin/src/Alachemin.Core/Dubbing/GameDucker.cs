using System.Text.Json;

namespace Alachemin.Core.Dubbing;

/// <summary>Bir uygulama ses oturumunun (örn. oyun) anlık ses seviyesi, 0–1.</summary>
public readonly record struct SessionVolume(string Id, float Volume);

/// <summary>Oyun uygulamasının ses oturumlarını okuyup yazan katman (Windows'ta Core Audio; testlerde sahte).</summary>
public interface IVolumeSessions
{
    /// <summary>Şu an bulunan oyun oturumları (ses çıkaran süreç yoksa boş).</summary>
    IReadOnlyList<SessionVolume> Find();

    /// <summary>Hangi uygulamaya ait olursa olsun bütün oturumlar. Geri yükleme bununla yapılır: kısıldıktan sonra kaynak pencere değişmiş olabilir.</summary>
    IReadOnlyList<SessionVolume> FindAll() => Find();

    void Set(string id, float volume);
}

/// <summary>Kısılan oturumun özgün ve kısılmış seviyesi (çökmeden sonra geri yüklemek için diske yazılır).</summary>
public sealed record DuckRecord(string Id, float Original, float Ducked);

/// <summary>
/// Dublaj konuşurken oyunun ses oturumunu kısar, bitince geri açar (arayüz envanteri §2.8, "diyalog sesini kıs").
/// Kısma, mevcut sesin yüzdesidir (asla yükseltmez). Geri yüklerken kullanıcı bu arada sesi kendisi değiştirdiyse
/// (seviye artık kısılmış değerde değilse) dokunulmaz. Kısılmış durum <paramref name="statePath"/> dosyasında tutulur:
/// uygulama çökerse ya da kapanırsa bir sonraki açılışta <see cref="RecoverFromDisk"/> oyunu eski sesine döndürür.
/// İş parçacığı güvenlidir.
/// </summary>
public sealed class GameDucker(IVolumeSessions sessions, string? statePath = null, Action<string>? log = null)
{
    /// <summary>Kısılmış seviyenin "hâlâ bizim kıstığımız değer" sayılması için tolerans.</summary>
    public const float Tolerance = 0.02f;

    private readonly Lock _lock = new();
    private List<DuckRecord> _records = [];

    public bool IsDucked { get { lock (_lock) return _records.Count > 0; } }

    /// <summary>Oyun oturumlarını mevcut seviyelerinin <paramref name="percent"/> yüzdesine indirir. Zaten kısıksa bir şey yapmaz;
    /// oturum bulunamazsa (oyun henüz ses çıkarmıyor) kısılmış sayılmaz, sonraki çağrıda yeniden denenir.</summary>
    public void Duck(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        lock (_lock)
        {
            if (_records.Count > 0 || percent >= 100) return;
            var made = new List<DuckRecord>();
            foreach (var s in sessions.Find())
            {
                var ducked = Math.Clamp(s.Volume * percent / 100f, 0f, 1f);
                try { sessions.Set(s.Id, ducked); }
                catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException)
                {
                    log?.Invoke("Oyun sesi kısılamadı: " + e.Message);
                    continue;
                }
                made.Add(new DuckRecord(s.Id, s.Volume, ducked));
            }
            _records = made;
            Save();
        }
    }

    /// <summary>Kısılan oturumları eski seviyesine döndürür (kullanıcı değiştirmişse dokunmaz). Kısık değilse bir şey yapmaz.</summary>
    public void Restore()
    {
        lock (_lock)
        {
            if (_records.Count == 0) return;
            if (!RestoreRecords(_records)) return; // oturumlar okunamadı: kayıt durur, sonraki çağrıda yeniden denenir
            _records = [];
            Save();
        }
    }

    /// <summary>Önceki çalışmadan kalan kayıt varsa (çökme, zorla kapanma) oyun sesini geri yükler.</summary>
    public void RecoverFromDisk()
    {
        if (statePath is null || !File.Exists(statePath)) return;
        lock (_lock)
        {
            try
            {
                var left = JsonSerializer.Deserialize<List<DuckRecord>>(File.ReadAllText(statePath)) ?? [];
                if (left.Count > 0) log?.Invoke($"Önceki çalışmadan kalan kısılmış oyun sesi geri yükleniyor ({left.Count} oturum).");
                if (!RestoreRecords(left)) return; // dosya kalır, sonraki açılışta yeniden denenir
            }
            catch (Exception e) when (e is JsonException or IOException) { log?.Invoke("Oyun sesi durum dosyası okunamadı: " + e.Message); }
            _records = [];
            Save();
        }
    }

    /// <returns>false: ses oturumları okunamadı, hiçbir şey yapılmadı.</returns>
    private bool RestoreRecords(List<DuckRecord> records)
    {
        IReadOnlyList<SessionVolume> now;
        try { now = sessions.FindAll(); }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            log?.Invoke("Oyun sesi geri yüklenemedi: " + e.Message);
            return false;
        }
        foreach (var r in records)
        {
            var current = now.Where(s => s.Id == r.Id).Select(s => (float?)s.Volume).FirstOrDefault();
            if (current is null || Math.Abs(current.Value - r.Ducked) > Tolerance) continue; // oturum kapanmış ya da kullanıcı sesi değiştirmiş
            try { sessions.Set(r.Id, r.Original); }
            catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                log?.Invoke("Oyun sesi geri yüklenemedi: " + e.Message);
            }
        }
        return true;
    }

    private void Save()
    {
        if (statePath is null) return;
        try
        {
            if (_records.Count == 0) { File.Delete(statePath); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(statePath))!);
            File.WriteAllText(statePath, JsonSerializer.Serialize(_records));
        }
        catch (IOException e) { log?.Invoke("Oyun sesi durum dosyası yazılamadı: " + e.Message); }
    }
}

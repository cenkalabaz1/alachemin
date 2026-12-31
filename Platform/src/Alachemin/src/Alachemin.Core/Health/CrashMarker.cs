namespace Alachemin.Core.Health;

/// <summary>
/// Beklenmedik kapanma tespiti (spec §15, R3): açılışta "çalışıyor" işaret dosyası yazılır,
/// temiz kapanışta silinir. Açılışta dosya zaten varsa önceki oturum çökmüş demektir.
/// </summary>
public sealed class CrashMarker(string path)
{
    /// <summary>İşareti yazar. Önceki çalışmadan kalmışsa true döner.</summary>
    public bool Begin()
    {
        var left = File.Exists(path);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, DateTime.Now.ToString("O"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* işaret yazılamazsa uygulama durmaz */ }
        return left;
    }

    /// <summary>Temiz kapanış: işareti siler.</summary>
    public void End()
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

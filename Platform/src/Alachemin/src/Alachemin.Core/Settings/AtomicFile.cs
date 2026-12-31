namespace Alachemin.Core.Settings;

/// <summary>
/// Kullanıcı dosyasını bütün olarak değiştirir: yazma yarıda kesilirse (elektrik, çökme) eski dosya sağlam kalır.
/// Dosyayı o an virüs tarayıcı ya da yedekleme tutuyorsa kısa süre yeniden denenir.
/// </summary>
public static class AtomicFile
{
    private static readonly Lock Gate = new();   // aynı anda iki kayıt aynı .tmp dosyasına yazmasın

    public static void Write(string path, byte[] data)
    {
        lock (Gate)
        {
            var temp = path + ".tmp";
            Retry(() =>
            {
                using var f = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None);
                f.Write(data);
                f.Flush(flushToDisk: true);   // yoksa elektrik kesilince ad değişmiş ama içi boş dosya kalabilir
                return true;
            });
            Retry(() => { File.Move(temp, path, overwrite: true); return true; });
        }
    }

    public static void Write(string path, string text) => Write(path, System.Text.Encoding.UTF8.GetBytes(text));

    public static byte[] Read(string path) => Retry(() => File.ReadAllBytes(path));

    private static T Retry<T>(Func<T> action)
    {
        for (var i = 0; ; i++)
        {
            try { return action(); }
            catch (Exception e) when (i < 5 && e is (IOException or UnauthorizedAccessException) and not (FileNotFoundException or DirectoryNotFoundException)) { Thread.Sleep(40); }
        }
    }
}

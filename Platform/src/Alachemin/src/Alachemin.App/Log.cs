using Alachemin.Core.Settings;
using Alachemin.Windows;

namespace Alachemin.App;

/// <summary>Basit dosya günlüğü: logs\alachemin.log, 1 MB'ta döner, 2 eski dosya (.1, .2) tutulur. Sır değerleri buraya yazılmaz: anahtar benzeri her şey <see cref="SecretMasker"/> ile maskelenir.</summary>
public static class Log
{
    private const long MaxBytes = 1024 * 1024;
    private static readonly object Gate = new();

    public static string FilePath { get; } = Path.Combine(AppPaths.Logs, "alachemin.log");

    public static void Info(string message) => Write("BİLGİ", message, null);
    public static void Warn(string message) => Write("UYARI", message, null);
    public static void Error(string message, Exception? error) => Write("HATA", message, error);

    private static void Write(string level, string message, Exception? error)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.Logs);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxBytes)
                {
                    if (File.Exists(FilePath + ".1")) File.Move(FilePath + ".1", FilePath + ".2", overwrite: true);
                    File.Move(FilePath, FilePath + ".1", overwrite: true);
                }
                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {SecretMasker.Mask(message)}";
                if (error is not null) line += Environment.NewLine + SecretMasker.Mask(error.ToString());
                File.AppendAllText(FilePath, line + Environment.NewLine);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Günlük yazılamazsa uygulama durmaz. */ }
    }
}

namespace Alachemin.Windows;

/// <summary>Uygulamanın kullanıcı verisi: %LOCALAPPDATA%\Alachemin. Test/taşınabilir kullanım için ALACHEMIN_DATA ile değişir.</summary>
public static class AppPaths
{
    public static string Root { get; } = Resolve();

    public static string Settings => Path.Combine(Root, "settings.json");
    public static string Secrets => Path.Combine(Root, "secure");
    public static string Logs => Path.Combine(Root, "logs");
    public static string WebViewData => Path.Combine(Root, "webview");
    public static string Glossaries => Path.Combine(Root, "glossaries");
    /// <summary>Dışarıdan eklenen oyun sözlüğü kütüphaneleri.</summary>
    public static string Libraries => Path.Combine(Root, "libraries");
    /// <summary>Setup'ın kurduğu kopyada kaldırıcı programın yanındadır; modelleri o yerleştirir (yönetici izniyle).</summary>
    public static string? Setup { get; } = Path.Combine(AppContext.BaseDirectory, "Alachemin.Kur.exe") is var s && File.Exists(s) ? s : null;
    /// <summary>Çeviri modelleri programın yanında, "motor" klasöründedir ve salt okunur kullanılır. Kurulmamış (geliştirme) kopyada veri klasöründe.</summary>
    public static string Models => Setup is null ? ModelDownloads : Path.Combine(AppContext.BaseDirectory, "motor");
    /// <summary>İnen model yerleştirilene kadar burada durur; 1.0.6 ve öncesinin model klasörü de burasıdır.</summary>
    public static string ModelDownloads => Path.Combine(Root, "models");
    public static string Cache => Path.Combine(Root, "cache");
    public static string History => Path.Combine(Root, "history.json");

    private static string Resolve()
    {
        var overridden = Environment.GetEnvironmentVariable("ALACHEMIN_DATA");
        var root = string.IsNullOrWhiteSpace(overridden)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Alachemin")
            : overridden;
        Directory.CreateDirectory(root);
        return root;
    }
}

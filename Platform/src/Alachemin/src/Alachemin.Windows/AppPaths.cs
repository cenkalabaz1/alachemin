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
    public static string Models => Path.Combine(Root, "models");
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

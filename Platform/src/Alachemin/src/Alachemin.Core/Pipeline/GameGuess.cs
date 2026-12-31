using System.Text.RegularExpressions;

namespace Alachemin.Core.Pipeline;

/// <summary>
/// Kaynak pencereden oyun adı tahmini (ana sayfadaki "Oyun: X — Kaydet / Değiştir" çubuğu). Asla kendiliğinden kaydedilmez;
/// yalnızca öneri üretir. Tarayıcı, yayın ve oynatıcı uygulamaları oyun sayılmaz (öneri yok).
/// </summary>
public static partial class GameGuess
{
    public const int MaxLength = 80;

    /// <summary>Oyun olmayan, sık seçilen kaynak uygulamalar (işlem adı, küçük harf, ".exe" yok).</summary>
    private static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "msedge", "chrome", "firefox", "brave", "opera", "vivaldi", "iexplore",
        "obs64", "obs32", "obs", "streamlabs obs", "remoteplay", "ps remote play", "xboxapp", "gamingapp",
        "explorer", "vlc", "mpc-hc64", "mpc-hc", "potplayermini64", "potplayer", "spotify", "discord",
        "applicationframehost", "textinputhost", "steam", "steamwebhelper", "epicgameslauncher", "alachemin",
        // Konsol/bulut akış istemcileri: pencere oyun değil, oyunu gösteren uygulama.
        "veyra", "chiaki", "chiaki-ng", "moonlight", "parsec", "steamlink", "greenlight", "xcloud", "geforcenow", "couchsubs",
    };

    /// <summary>Önerilen oyun adı; uygun bir ad yoksa null.</summary>
    public static string? Suggest(string? windowTitle, string? process)
    {
        var proc = StripExe((process ?? "").Trim());
        if (proc.Length > 0 && NotGames.Contains(proc)) return null;

        var title = Clean(windowTitle);
        if (title.Length >= 2 && !title.Equals(proc, StringComparison.OrdinalIgnoreCase) && !LooksLikePath(title)) return Cut(title);

        var fromProcess = Prettify(proc);
        return fromProcess.Length >= 2 ? Cut(fromProcess) : null;
    }

    private static string Cut(string s) => s.Length > MaxLength ? s[..MaxLength].TrimEnd() : s;

    private static string StripExe(string s) => s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s[..^4] : s;

    private static bool LooksLikePath(string s) => s.Contains('\\') || s.Contains(":/") || s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>Ticari işaretleri ve fazla boşluğu atar.</summary>
    private static string Clean(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "";
        var t = title.Replace("™", "").Replace("®", "").Replace("©", "");
        return Spaces().Replace(t, " ").Trim();
    }

    /// <summary>"ForzaHorizon5-Win64-Shipping" → "Forza Horizon 5".</summary>
    public static string Prettify(string process)
    {
        var p = StripExe(process.Trim());
        p = Suffix().Replace(p, "");
        p = p.Replace('_', ' ').Replace('-', ' ');
        p = CamelBoundary().Replace(p, " ");
        return Spaces().Replace(p, " ").Trim();
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"([-_ ]?(win64|win32|x64|x86|shipping|game|release|dx11|dx12))+$", RegexOptions.IgnoreCase)]
    private static partial Regex Suffix();

    /// <summary>Küçük→BÜYÜK harf geçişi ve harf→rakam geçişinde boşluk: "ForzaHorizon5" → "Forza Horizon 5".</summary>
    [GeneratedRegex(@"(?<=[a-zçğıöşü])(?=[A-ZÇĞİÖŞÜ0-9])|(?<=[0-9])(?=[A-Za-zÇĞİÖŞÜçğıöşü])")]
    private static partial Regex CamelBoundary();
}

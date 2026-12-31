using System.Text;

namespace Alachemin.Core.Support;

/// <summary>Hata bildirim formu (Ayarlar → Hata bildir).</summary>
public sealed record BugReportForm(
    string Category,
    string Title,
    string Description,
    string? Steps = null,
    string? Expected = null,
    string? WrongText = null,
    string? BetterText = null,
    string? Contact = null,
    bool IncludeRecentLines = true,
    bool IncludeLog = true,
    bool SaveFile = true);

/// <summary>Raporu oluştururken uygulamanın verdiği ortam bilgisi.</summary>
public sealed record BugReportContext(string AppVersion, string Os, string Game, string Engine, string Source, IReadOnlyList<string> RecentLines, string LogTail);

/// <summary>
/// Hata raporu metni. Uygulamanın GitHub sayfasında yeni bildirim taslağı açılır; gönderen kullanıcıdır.
/// Sayfa herkese açıktır: iletişim adresi, günlük, son çeviriler ve oyun adı taslağa konmaz, yalnız masaüstündeki dosyada durur.
/// </summary>
public static class BugReport
{
    public const string Page = "https://github.com/cenkalabaz1/alachemin/issues/new";
    public const int BodyMax = 1200;

    public static readonly string[] Categories =
        ["Çeviri yanlış / anlamsız", "Yazı yanlış okundu (OCR)", "Altyazı görünmüyor / geç geliyor", "Arayüz", "Çökme / donma", "Performans", "Öneri", "Görüş", "Diğer"];

    public static string Subject(BugReportForm f) => $"[Alachemin] {Clip(f.Category, 40)}: {Clip(f.Title, 80)}";

    /// <summary>Tam rapor (dosyaya yazılır).</summary>
    public static string Full(BugReportForm f, BugReportContext c)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ALACHEMIN HATA RAPORU");
        sb.AppendLine($"Tarih: {DateTime.Now:dd.MM.yyyy HH:mm}");
        sb.AppendLine($"Kategori: {f.Category}");
        sb.AppendLine($"Başlık: {f.Title}");
        if (!string.IsNullOrWhiteSpace(f.Contact)) sb.AppendLine($"İletişim: {f.Contact}");
        sb.AppendLine();
        Section(sb, "Açıklama", f.Description);
        Section(sb, "Nasıl oldu (adımlar)", f.Steps);
        Section(sb, "Ne bekliyordum", f.Expected);
        Section(sb, "Yanlış metin", f.WrongText);
        Section(sb, "Doğrusu olmalı", f.BetterText);
        sb.AppendLine("— Ortam —");
        sb.AppendLine($"Sürüm: {c.AppVersion}");
        sb.AppendLine($"Sistem: {c.Os}");
        sb.AppendLine($"Oyun: {(c.Game.Length > 0 ? c.Game : "(yok)")}");
        sb.AppendLine($"Motor: {c.Engine}");
        sb.AppendLine($"Kaynak pencere: {(c.Source.Length > 0 ? c.Source : "(seçilmedi)")}");
        if (f.IncludeRecentLines && c.RecentLines.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("— Son çeviriler —");
            foreach (var l in c.RecentLines) sb.AppendLine(l);
        }
        if (f.IncludeLog && c.LogTail.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine("— Günlük (son satırlar) —");
            sb.AppendLine(c.LogTail);
        }
        return sb.ToString();
    }

    /// <summary>Taslak gövdesi: herkese açık sayfaya uygun kısa özet (adres uzunluğu sınırlı).</summary>
    public static string Body(BugReportForm f, BugReportContext c)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Kategori: {f.Category}");
        sb.AppendLine($"Sürüm: {c.AppVersion} · Sistem: {c.Os} · Motor: {c.Engine}");
        sb.AppendLine();
        sb.AppendLine(f.Description.Trim());
        if (!string.IsNullOrWhiteSpace(f.Steps)) { sb.AppendLine(); sb.AppendLine("Adımlar: " + f.Steps.Trim()); }
        if (!string.IsNullOrWhiteSpace(f.WrongText)) { sb.AppendLine(); sb.AppendLine("Yanlış: " + f.WrongText.Trim()); }
        if (!string.IsNullOrWhiteSpace(f.BetterText)) sb.AppendLine("Doğrusu: " + f.BetterText.Trim());
        var body = sb.ToString();
        return body.Length > BodyMax ? body[..BodyMax] + "…" : body;
    }

    /// <summary>Yeni bildirim taslağının adresi (başlık ve gövde kodlanmış).</summary>
    public static string Draft(BugReportForm f, BugReportContext c) =>
        $"{Page}?title={Uri.EscapeDataString(Subject(f))}&body={Uri.EscapeDataString(Body(f, c))}";

    /// <summary>Form doğrulaması; sorun yoksa null.</summary>
    public static string? Validate(BugReportForm f)
    {
        if (string.IsNullOrWhiteSpace(f.Category) || !Categories.Contains(f.Category)) return "Kategori seç.";
        if (string.IsNullOrWhiteSpace(f.Title) || f.Title.Trim().Length < 4) return "Kısa bir başlık yaz (en az 4 harf).";
        if (string.IsNullOrWhiteSpace(f.Description) || f.Description.Trim().Length < 10) return "Ne olduğunu biraz anlat (en az 10 harf).";
        if (f.Contact is { Length: > 0 } mail && (!mail.Contains('@') || mail.Length > 120)) return "İletişim adresi geçerli bir e-posta olmalı (ya da boş bırak).";
        return null;
    }

    private static void Section(StringBuilder sb, string title, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        sb.AppendLine($"— {title} —");
        sb.AppendLine(text.Trim());
        sb.AppendLine();
    }

    private static string Clip(string s, int max) => (s ?? "").Trim() is var t && t.Length > max ? t[..max] : (s ?? "").Trim();
}

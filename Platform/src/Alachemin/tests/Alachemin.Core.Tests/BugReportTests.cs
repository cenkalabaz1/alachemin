using Alachemin.Core.Support;
using Xunit;

namespace Alachemin.Core.Tests;

/// <summary>Hata bildirim formu (01.12.2026).</summary>
public class BugReportTests
{
    private static readonly BugReportContext Ctx = new("1.2.3", "Windows 11", "GTA 6", "TranslateGemma", "GTA VI",
        ["10:00:00 Lucia: Hey  →  Selam"], "2026-12-01 [BİLGİ] başladı");

    private static BugReportForm Form(string desc = "Çeviri tamamen ters anlam verdi.") =>
        new(BugReport.Categories[0], "Ters çeviri", desc, WrongText: "Selam dostum", BetterText: "Merhaba kanka");

    [Fact]
    public void Validate_rejects_missing_fields()
    {
        Assert.NotNull(BugReport.Validate(Form("kısa")));
        Assert.NotNull(BugReport.Validate(Form() with { Category = "yok" }));
        Assert.NotNull(BugReport.Validate(Form() with { Contact = "adres-degil" }));
        Assert.Null(BugReport.Validate(Form()));
    }

    [Fact]
    public void Full_report_contains_form_and_environment()
    {
        var text = BugReport.Full(Form(), Ctx);
        Assert.Contains("Ters çeviri", text);
        Assert.Contains("Merhaba kanka", text);
        Assert.Contains("TranslateGemma", text);
        Assert.Contains("Lucia: Hey", text);
        Assert.Contains("başladı", text);
        var bare = BugReport.Full(Form() with { IncludeLog = false, IncludeRecentLines = false }, Ctx);
        Assert.DoesNotContain("Lucia: Hey", bare);
        Assert.DoesNotContain("başladı", bare);
    }

    [Fact]
    public void Draft_targets_public_page_stays_short_and_has_no_private_data()
    {
        var url = BugReport.Draft(Form(new string('x', 5000)) with { Contact = "ben@ornek.test" }, Ctx);
        Assert.StartsWith(BugReport.Page + "?title=", url);
        Assert.True(Uri.UnescapeDataString(url).Length < BugReport.BodyMax + 400);
        foreach (var gizli in new[] { "ben@ornek.test", "GTA 6", "Lucia: Hey", "başladı" }) Assert.DoesNotContain(gizli, Uri.UnescapeDataString(url));
    }
}

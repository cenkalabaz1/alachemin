using Alachemin.Core.Packs;
using Alachemin.Core.Settings;
using Alachemin.Core.Translation;
using Xunit;

namespace Alachemin.Core.Tests;

/// <summary>Kütüphane (01.12.2026): hazır oyun sözlükleri ve oyun profilleri.</summary>
public class LibraryTests
{
    [Fact]
    public void Gta6_glossary_is_embedded_and_valid()
    {
        var g = BuiltInGlossaries.Find("gta6");
        Assert.NotNull(g);
        Assert.True(g!.Terms.Count >= 20);
        Assert.Contains(g.Terms, t => t.Source == "Vice City" && t.Target == "");
        Assert.Contains(g.Terms, t => t.Source == "Mission Passed" && t.Target.Length > 0);
        Assert.Equal(g.Terms.Count, g.Terms.Select(t => t.Source.ToLowerInvariant()).Distinct().Count());
    }

    [Theory]
    [InlineData("GTA 6", true)]
    [InlineData("gta vi", true)]
    [InlineData("Grand Theft Auto VI", true)]
    [InlineData("GTA6", true)]
    [InlineData("GTA 5", false)]
    [InlineData("", false)]
    public void Matches_aliases(string game, bool expected) => Assert.Equal(expected, BuiltInGlossaries.Find("gta6")!.Matches(game));

    [Fact]
    public void Merge_keeps_user_terms_and_adds_missing()
    {
        var pack = BuiltInGlossaries.Find("gta6")!;
        var user = new Glossary([new GlossaryTerm("Heist", "Vurgun"), new GlossaryTerm("Kyle", "")]);
        var merged = BuiltInGlossaries.Merge(user, pack);
        Assert.Contains(merged.Terms, t => t.Source == "Heist" && t.Target == "Vurgun"); // kullanıcınınki kazanır
        Assert.Contains(merged.Terms, t => t.Source == "Kyle");
        Assert.Equal(pack.Terms.Count, BuiltInGlossaries.InstalledCount(merged, pack));
        Assert.Equal(merged.Terms.Count, BuiltInGlossaries.Merge(merged, pack).Terms.Count); // ikinci kurulum bir şey eklemez
    }

    [Fact]
    public void Profile_keeps_display_name_and_can_be_deleted()
    {
        var s = new AppSettings { GameName = "GTA 6" }.WithProfileSaved("GTA 6");
        var p = s.Profiles[AppSettings.ProfileKey("GTA 6")];
        Assert.Equal("GTA 6", p.Name);
        Assert.NotNull(p.LastUsedUtc);
        Assert.False(s.WithoutProfile("gta 6").Profiles.ContainsKey("gta 6"));
        var general = s.WithProfileSaved("");
        Assert.True(general.WithoutProfile("").Profiles.ContainsKey("")); // genel profil silinmez
    }
}

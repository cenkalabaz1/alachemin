using Alachemin.Core.Packs;
using Xunit;

namespace Alachemin.Core.Tests;

/// <summary>Dışarıdan kütüphane ekleme (01.12.2026).</summary>
public class ExternalLibraryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "alachemin-lib-" + Guid.NewGuid().ToString("N"));

    public ExternalLibraryTests() => BuiltInGlossaries.UserFolder = _dir;

    public void Dispose()
    {
        BuiltInGlossaries.UserFolder = null;
        BuiltInGlossaries.Refresh();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void Parses_library_format()
    {
        var lib = BuiltInGlossaries.Parse("""{"id":"rdr2","name":"RDR2 sözlüğü","game":"Red Dead Redemption 2","aliases":["RDR2"],"version":"1.0","terms":[{"source":"Arthur","target":""},{"source":"Dead Eye","target":"Ölü Göz"}]}""", "https://example.org/rdr2.json");
        Assert.Equal("rdr2", lib.Id);
        Assert.True(lib.Matches("rdr 2") || lib.Matches("RDR2"));
        Assert.Equal(2, lib.Terms.Count);
        Assert.True(lib.IsUser);
    }

    [Fact]
    public void Parses_app_glossary_export()
    {
        var lib = BuiltInGlossaries.Parse("""{"version":1,"game":"Hades II","terms":[{"source":"Melinoë","target":""}]}""", "Dosya");
        Assert.Equal("hades-ii", lib.Id);
        Assert.Equal("Hades II sözlüğü", lib.Name);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"terms":[{"source":"A","target":""}]}""")]
    [InlineData("""{"game":"X","terms":[]}""")]
    public void Rejects_bad_files(string json) => Assert.Throws<LibraryFormatException>(() => BuiltInGlossaries.Parse(json, "Dosya"));

    [Fact]
    public void Saved_library_appears_and_can_be_removed()
    {
        var lib = BuiltInGlossaries.Parse("""{"game":"Test Game","terms":[{"source":"Zorbax","target":""}]}""", "Dosya");
        BuiltInGlossaries.SaveUser(lib);
        Assert.Contains(BuiltInGlossaries.All, g => g.Id == "test-game" && g.IsUser);
        Assert.Contains(BuiltInGlossaries.All, g => g.Id == "gta6" && !g.IsUser);
        Assert.True(BuiltInGlossaries.RemoveUser("test-game"));
        Assert.DoesNotContain(BuiltInGlossaries.All, g => g.Id == "test-game");
        Assert.False(BuiltInGlossaries.RemoveUser("gta6"));
    }
}

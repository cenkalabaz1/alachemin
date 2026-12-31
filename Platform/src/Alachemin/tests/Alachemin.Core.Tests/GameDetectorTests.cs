using Alachemin.Core.Packs;
using Xunit;

namespace Alachemin.Core.Tests;

/// <summary>Kütüphane otomatik tanı (01.12.2026).</summary>
public class GameDetectorTests
{
    private static GameDetector New() => new(BuiltInGlossaries.All);

    [Theory]
    [InlineData("Grand Theft Auto VI", "GTA6")]
    [InlineData("GTA VI", "")]
    [InlineData("", "GTA6.exe")]
    public void Window_name_detects_game(string title, string process) => Assert.Equal("gta6", New().FromWindow(title, process)?.Id);

    [Theory]
    [InlineData("Veyra 2.2.2", "veyra_qml_ui")]
    [InlineData("Untitled - Notepad", "notepad")]
    public void Stream_or_other_windows_do_not_detect(string title, string process) => Assert.Null(New().FromWindow(title, process));

    [Fact]
    public void Three_distinct_names_in_subtitles_detect_game()
    {
        var d = New();
        Assert.Null(d.Observe("Lucia, get in the car."));
        Assert.Null(d.Observe("We have to get out of Vice City tonight."));
        Assert.Null(d.Observe("Lucia! Hurry up!")); // aynı ad tekrarı sayılmaz
        Assert.Equal("gta6", d.Observe("Nobody leaves Leonida that easy.")?.Id);
        Assert.Null(d.Observe("Lucia")); // tanındıktan sonra sayaç sıfırlanır
    }

    [Fact]
    public void Common_words_and_short_names_do_not_trigger()
    {
        var d = New();
        foreach (var line in new[] { "Hey Cal, what's up?", "Wasted again.", "Mission Passed", "The heist is on.", "I love this city." })
            Assert.Null(d.Observe(line));
    }

    [Fact]
    public void Names_far_apart_expire()
    {
        var d = New();
        d.Observe("Lucia");
        d.Observe("Vice City");
        for (var i = 0; i < GameDetector.Window; i++) d.Observe("Keep driving.");
        Assert.Null(d.Observe("Leonida")); // ilk iki ad pencereden çıktı
        d.Observe("Lucia");
        Assert.Equal("gta6", d.Observe("Vice City")?.Id);
    }
}

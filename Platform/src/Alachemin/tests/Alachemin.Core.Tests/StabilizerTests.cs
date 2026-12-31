using Alachemin.Core.Pipeline;

namespace Alachemin.Core.Tests;

public class TextToolsTests
{
    [Theory]
    [InlineData("I told you, the bridge is out!", "I told you the bridge is out", 0.95)]
    [InlineData("We have to leave now.", "Grab your gear.", 0.0)]
    public void Similarity(string a, string b, double atLeast)
    {
        var s = TextTools.Similarity(a, b);
        if (atLeast > 0) Assert.True(s >= atLeast, $"{s}");
        else Assert.True(s < 0.5, $"{s}");
    }

    [Fact]
    public void SplitSpeaker_FindsUppercaseLabel()
    {
        Assert.Equal(("MARCUS", "Get down!"), TextTools.SplitSpeaker("MARCUS: Get down!"));
        Assert.Equal(((string?)null, "It is 10:30 now."), TextTools.SplitSpeaker("It is 10:30 now."));
        Assert.Null(TextTools.SplitSpeaker("Note: something").Speaker); // küçük harfli etiket sayılmaz
    }

    [Theory]
    [InlineData("Grab your gear and meet me at the docks.", false)]
    [InlineData("Reach the 2nd floor in 10m.", false)]
    [InlineData("l7#x ~~ qrst b4d8", true)]
    [InlineData("Wh3re d1d th3y g0", true)]
    public void LooksGarbled(string text, bool expected) => Assert.Equal(expected, TextTools.LooksGarbled(text));
}

public class StabilizerTests
{
    private static readonly DateTime T0 = new(2026, 11, 30, 20, 0, 0, DateTimeKind.Utc);
    private static DateTime At(int ms) => T0.AddMilliseconds(ms);

    [Fact]
    public void CleanSentence_ShownOnFirstRead_NotRepeated()
    {
        var s = new SubtitleStabilizer();
        var e = s.Observe("We have to leave before the storm hits.", At(0), true);
        Assert.Single(e);
        Assert.Equal(StabilizerEventKind.Shown, e[0].Kind);
        Assert.Empty(s.Observe("We have to leave before the storm hits.", At(100), false));
        Assert.Empty(s.Observe("We have to leave before the storm hits", At(200), false)); // OCR nokta kaçırdı
    }

    [Fact]
    public void UnfinishedText_NeedsTwoReads()
    {
        var s = new SubtitleStabilizer();
        Assert.Empty(s.Observe("We have to leave before the", At(0), true));
        var e = s.Observe("We have to leave before the", At(100), false);
        Assert.Equal(StabilizerEventKind.Shown, Assert.Single(e).Kind);
    }

    [Fact]
    public void Empty_ClearsAfter800ms_WhenRegionChanged()
    {
        var s = new SubtitleStabilizer();
        s.Observe("Hello there.", At(0), true);
        Assert.Empty(s.Observe("", At(100), true));
        Assert.Empty(s.Observe("", At(500), false));
        Assert.Equal(StabilizerEventKind.Cleared, Assert.Single(s.Observe("", At(900), false)).Kind);
    }

    [Fact]
    public void Empty_HeldUpTo4s_WhenImageUnchanged()
    {
        var s = new SubtitleStabilizer();
        s.Observe("Hello there.", At(0), true);
        Assert.Empty(s.Observe("", At(100), false));
        Assert.Empty(s.Observe("", At(2000), false));
        Assert.Equal(StabilizerEventKind.Cleared, Assert.Single(s.Observe("", At(4200), false)).Kind);
    }

    [Fact]
    public void NewLine_ClearsOldThenShowsNew_WithNewId()
    {
        var s = new SubtitleStabilizer();
        var first = s.Observe("Hello there.", At(0), true)[0];
        var e = s.Observe("General Kenobi!", At(300), true);
        Assert.Equal([StabilizerEventKind.Cleared, StabilizerEventKind.Shown], e.Select(x => x.Kind));
        Assert.NotEqual(first.Id, e[1].Id);
    }

    [Fact]
    public void ReturningLine_IsRestored_NotRetranslated()
    {
        var s = new SubtitleStabilizer();
        var shown = s.Observe("Hello there.", At(0), true)[0];
        s.Observe("", At(100), true);
        s.Observe("", At(1000), true); // silindi
        var back = s.Observe("Hello there.", At(1800), true);
        var restored = Assert.Single(back);
        Assert.Equal(StabilizerEventKind.Restored, restored.Kind);
        Assert.Equal(shown.Id, restored.Id);
    }

    [Fact]
    public void Garbled_WaitsUntilStableFor700ms()
    {
        var s = new SubtitleStabilizer();
        const string junk = "Wh3re d1d th3y g0";
        Assert.Empty(s.Observe(junk, At(0), true));
        Assert.Empty(s.Observe(junk, At(300), false));
        Assert.Equal(StabilizerEventKind.Shown, Assert.Single(s.Observe(junk, At(800), false)).Kind);
    }

    [Fact]
    public void Speaker_IsSeparated()
    {
        var s = new SubtitleStabilizer();
        var e = Assert.Single(s.Observe("MARCUS: Get down!", At(0), true));
        Assert.Equal("MARCUS", e.Speaker);
        Assert.Equal("Get down!", e.Text);
    }

    [Fact]
    public void Speaker_CarriesToFollowingUnlabeledLines()
    {
        var s = new SubtitleStabilizer();
        Assert.Equal("MARCUS", s.Observe("MARCUS: Get down!", At(0), true)[0].Speaker);
        var next = s.Observe("They are flanking us.", At(2000), true);
        Assert.Equal([StabilizerEventKind.Cleared, StabilizerEventKind.Shown], next.Select(e => e.Kind));
        Assert.Equal("MARCUS", next[1].Speaker);
        Assert.Empty(s.Observe("They are flanking us.", At(2100), false)); // aynı satır tekrar çıkmaz
        var third = s.Observe("ANYA: Cover me.", At(4000), true);
        Assert.Equal("ANYA", third[^1].Speaker); // yeni ad gelince o geçerli
    }

    [Fact]
    public void Speaker_NotCarriedAfterLongPause_OrReset()
    {
        var s = new SubtitleStabilizer();
        s.Observe("MARCUS: Get down!", At(0), true);
        s.Observe("", At(500), true);
        s.Observe("", At(1400), true); // silindi
        Assert.Null(s.Observe("Much later.", At(9000), true)[^1].Speaker);
        s.Reset();
        s.Observe("MARCUS: Again.", At(10000), true);
        s.Reset();
        Assert.Null(s.Observe("Other game.", At(10500), true)[^1].Speaker);
    }

    [Fact]
    public void TypewriterText_KeepsLongestVersion()
    {
        var s = new SubtitleStabilizer();
        Assert.Empty(s.Observe("I told you the brid", At(0), true));
        var e = s.Observe("I told you the bridg", At(100), true);
        var shown = Assert.Single(e);
        Assert.Equal("I told you the bridg", shown.Text);
        var revised = Assert.Single(s.Observe("I told you the bridge is out!", At(300), true));
        Assert.Equal(StabilizerEventKind.Revised, revised.Kind);
        Assert.Equal(shown.Id, revised.Id);
        Assert.Empty(s.Observe("I told you the bridge is out!", At(400), false));
    }
}

public class SourceGeometryTests
{
    [Fact]
    public void From_MapsCropBoxesToWindow_AndUsesMedianHeight()
    {
        var area = new Alachemin.Core.Geometry.NormRect(0.1, 0.6, 0.9, 1.0); // genişlik 0.8, yükseklik 0.4
        var lines = new[]
        {
            new Alachemin.Core.Reading.OcrLine("Hello there,", 0.25, 0.25, 0.5, 0.2),
            new Alachemin.Core.Reading.OcrLine("general.", 0.35, 0.5, 0.3, 0.2),
            new Alachemin.Core.Reading.OcrLine("", 0, 0, 0, 0),
        };
        var g = Alachemin.Core.Pipeline.SourceGeometry.From(lines, area)!;
        Assert.Equal(2, g.LineCount);
        Assert.Equal(0.08, g.LineHeight, 3);           // 0.2 × 0.4
        Assert.Equal(0.3, g.Box.Left, 3);              // 0.1 + 0.25 × 0.8
        Assert.Equal(0.7, g.Box.Top, 3);               // 0.6 + 0.25 × 0.4
        Assert.Equal(0.88, g.Box.Bottom, 3);           // 0.6 + 0.7 × 0.4
        Assert.Null(Alachemin.Core.Pipeline.SourceGeometry.From([], area));
    }
}

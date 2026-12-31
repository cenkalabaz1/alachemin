using Alachemin.Core.Pipeline;
using Xunit;

namespace Alachemin.Core.Tests;

/// <summary>İki kişi aynı anda konuşunca ikinci konuşmacı kaybolmasın (01.12.2026).</summary>
public class TwoSpeakerTests
{
    [Fact]
    public void Splits_second_speaker()
    {
        var parts = TextTools.SplitSpeakers("Get in the car. Jason: Where are we going?");
        Assert.Equal(2, parts.Count);
        Assert.Equal((null, "Get in the car."), parts[0]);
        Assert.Equal(("Jason", "Where are we going?"), parts[1]);
    }

    [Fact]
    public void Splits_three_speakers()
    {
        var parts = TextTools.SplitSpeakers("Move! Lucia: Okay! Old Man: Hey, my car!");
        Assert.Equal(new[] { (string?)null, "Lucia", "Old Man" }, parts.Select(p => p.Speaker));
    }

    [Theory]
    [InlineData("We need to go. Objective: Reach the marker.")]
    [InlineData("Come on. Follow Mutandis: the agent")]
    [InlineData("Time: 10:30 and counting.")]
    [InlineData("I told you, didn't I?")]
    public void Does_not_split_on_hints_or_plain_text(string text) => Assert.Single(TextTools.SplitSpeakers(text));

    [Fact]
    public void Default_speaker_style_is_inline_and_gold()
    {
        Assert.True(new Alachemin.Core.Settings.SubtitleStyle().SpeakerInline);
        Assert.Equal("#7FD4E6", SpeakerPalette.Default);
    }
}

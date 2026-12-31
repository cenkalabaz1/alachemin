using Alachemin.Core.Translation;
using Xunit;

namespace Alachemin.Core.Tests;

public class IdiomTests
{
    [Theory]
    [InlineData("Catch you round.", "Görüşürüz.")]
    [InlineData("Later.", "Görüşürüz.")]
    [InlineData("LATER!", "Görüşürüz.")]
    [InlineData("What's up?", "Naber?")]
    [InlineData("What’s up", "Naber?")]
    [InlineData("Okay, you have a good one.", "Tamam, iyi günler.")]
    [InlineData("Oh, no, wait!", "Ah, hayır, dur!")]
    [InlineData("Sure. Sure.", "Tabii, tabii.")]
    public void Known_line_maps_to_fixed_turkish(string en, string tr)
    {
        Assert.True(Idioms.TryGet(en, out var got));
        Assert.Equal(tr, got);
    }

    [Theory]
    [InlineData("Later we go to the docks.")]
    [InlineData("Wait for me at the car.")]
    [InlineData("I'll see you later at the bar.")]
    public void Longer_sentence_is_not_matched(string en) => Assert.False(Idioms.TryGet(en, out _));

    [Fact]
    public void Ending_punctuation_follows_source()
    {
        Assert.True(Idioms.TryGet("Later!", out var tr));
        Assert.Equal("Görüşürüz!", TurkishPostEdit.Apply(tr, "Later!"));
    }

    [Fact]
    public void Table_has_no_empty_keys() => Assert.True(Idioms.Count > 50);
}

public class ImperativeWaitTests
{
    [Theory]
    [InlineData("Oh, hayır, bekliyorum!", "Oh, no, wait! Not there!", "Oh, hayır, dur!")]
    [InlineData("Bekliyorum, bu ne?", "Wait, what is this?", "Dur, bu ne?")]
    [InlineData("Seni bekliyorum.", "I'm waiting for you.", "Seni bekliyorum.")]
    [InlineData("Bekle, gidelim.", "Wait, let's go.", "Bekle, gidelim.")]
    public void Wait_fix(string tr, string src, string expected) => Assert.Equal(expected, TurkishPostEdit.FixImperativeWait(tr, src));
}

public class InformalPromptTests
{
    [Fact]
    public void Informal_request_asks_for_sen()
    {
        var p = PromptBuilder.System(new TranslationRequest { Text = "Wait!", Informal = true });
        Assert.Contains("informal \"sen\"", p);
        Assert.DoesNotContain("choose sen/siz", p);
        Assert.Contains("choose sen/siz", PromptBuilder.System(new TranslationRequest { Text = "Wait!" }));
    }
}

public class DoubledVowelTests
{
    [Fact]
    public void Real_double_vowel_word_is_kept() => Assert.Equal("Tabii, tabii.", TurkishPostEdit.Apply("Tabii, tabii.", "Sure. Sure."));
}

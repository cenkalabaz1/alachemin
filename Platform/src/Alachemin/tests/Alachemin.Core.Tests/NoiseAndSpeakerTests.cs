using Alachemin.Core.Pipeline;
using Xunit;

namespace Alachemin.Core.Tests;

public class NoiseAndSpeakerTests
{
    [Theory]
    [InlineData("00", true)]
    [InlineData("oo", true)]
    [InlineData("Va", true)]
    [InlineData("PHOT(", true)]
    [InlineData("Contacts", true)]
    [InlineData("WhatUp )", true)]
    [InlineData("O call O Open WhatUp", true)]
    [InlineData("Run!", false)]
    [InlineData("Slow down!", false)]
    [InlineData("Andy: I love you. Bye.", false)]
    [InlineData("I told you, didn't I?", false)]
    public void Noise(string text, bool noise) => Assert.Equal(noise, TextTools.IsNoise(text));

    [Theory]
    [InlineData("Andy: I love you. Bye.", "Andy", "I love you. Bye.")]
    [InlineData("KRATOS: Boy, listen.", "KRATOS", "Boy, listen.")]
    [InlineData("oo Locals: Shit no!", "Locals", "Shit no!")]
    [InlineData("Old Man: Sit down.", "Old Man", "Sit down.")]
    [InlineData("Andrés: You want some more?", "Andrés", "You want some more?")]
    public void Speaker(string text, string name, string rest)
    {
        var (sp, body) = TextTools.SplitSpeaker(text);
        Assert.Equal(name, sp);
        Assert.Equal(rest, body);
    }

    [Fact]
    public void Time_is_not_a_speaker() => Assert.Null(TextTools.SplitSpeaker("10:30 tomorrow").Speaker);
}

public class CommentaryTests
{
    [Fact]
    public void Detects_model_commentary()
    {
        Assert.True(Alachemin.Core.Translation.TranslationService.TranslatorCommentary("Bu, \"O call\" ve \"O Open WhatUp\" ifadelerinin Türkçe karşılıklarıdır.", "O call O Open WhatUp"));
        Assert.False(Alachemin.Core.Translation.TranslationService.TranslatorCommentary("Seni seviyorum. Güle güle.", "I love you. Bye."));
        Assert.False(Alachemin.Core.Translation.TranslationService.TranslatorCommentary("Türkçe biliyor musun?", "Do you speak Turkish?"));
    }
}

public class SimilarityAndPrefixTests
{
    [Fact]
    public void Ocr_variants_are_similar()
    {
        Assert.True(TextTools.Similarity("Okay, kinda freaking me out now. My crypto wallet is highly secure, if. you're thinking of trying anything.",
            "Okay, kinda;freakihg me@ut now. Vecrypto wallet is highly secure, if you're thinking of trying anything.") >= 0.85);
        Assert.True(TextTools.Similarity("I love you. Bye.", "Yeah, love you too. Bye.") < 0.85);
    }

    [Theory]
    [InlineData("= Eddie: Yes. Yes!", "Eddie")]
    [InlineData("• Eddie: Get in now!", "Eddie")]
    public void Junk_before_name_is_skipped(string text, string name) => Assert.Equal(name, TextTools.SplitSpeaker(text).Speaker);

    [Fact]
    public void Apostrophe_continuation_joins() =>
        Assert.True(SentenceJoiner.LooksLikeContinuation("Champagne, caviar, and half-naked models,", "'cause that's what's gonna be in your house!"));
}

public class LiveRound3Tests
{
    [Theory]
    [InlineData("HAND MODS", true)]
    [InlineData("TERADA TIRES", true)]
    [InlineData("GET DOWN!", false)]
    [InlineData("PHOT(", true)]
    public void Hud_labels(string text, bool noise) => Assert.Equal(noise, TextTools.IsNoise(text));

    [Fact]
    public void Digit_junk_before_name() => Assert.Equal("Eddie", TextTools.SplitSpeaker("226 prn Eddie: Just invest in the art!").Speaker);

    [Theory]
    [InlineData("Don't let those doubts lead you to violence, brol", "Don't let those doubts lead you to violence, bro!")]
    [InlineData("Come on, manl Let's go.", "Come on, man! Let's go.")]
    [InlineData("The control panel is here.", "The control panel is here.")]
    public void Repair(string input, string expected) => Assert.Equal(expected, TextTools.RepairOcr(input));
}

public class LiveRound4Tests
{
    [Fact]
    public void Ocr_broken_names_snap_to_known()
    {
        var n = new SpeakerNames();
        n.Snap("Lucia"); n.Snap("Lucia");
        n.Snap("Staff Member"); n.Snap("Staff Member");
        Assert.Equal("Lucia", n.Snap("VLucia"));
        Assert.Equal("Lucia", n.Snap("Wcia"));
        Assert.Equal("Staff Member", n.Snap("Staff Memper"));
        Assert.Equal("Jason", n.Snap("Jason"));
    }

    [Fact]
    public void Name_only_line_is_detected()
    {
        var n = new SpeakerNames();
        Assert.True(n.IsNameOnly("Jason•.", "Jason"));
        Assert.False(n.IsNameOnly("All good!", "Jason"));
    }

    [Fact]
    public void Two_speakers_get_separate_lines() =>
        Assert.Equal("Hey, ne oldu sana?\nLucia: Buraya oynamaya gelmişsin, değil mi?",
            TextTools.BreakInnerSpeakers("Hey, ne oldu sana? Lucia: Buraya oynamaya gelmişsin, değil mi?",
                "Yo, what's going on with you? Lucia: Damn girl you are here to play, huh?"));

    [Theory]
    [InlineData("Her şey yolundaa?", "Her şey yolunda?")]
    [InlineData("Arabaa bin.", "Araba bin.")] // "Arabaya" çıkarılamaz; en azından yazım hatası gider
    [InlineData("Saat kaç?", "Saat kaç?")]
    public void Doubled_vowel(string input, string expected) =>
        Assert.Equal(expected, Alachemin.Core.Translation.TurkishPostEdit.Apply(input, "x"));
}

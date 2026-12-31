using Alachemin.Core.Pipeline;
using Xunit;

namespace Alachemin.Core.Tests;

public class SentenceJoinerTests
{
    private static readonly DateTime T0 = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Split_sentence_is_joined_with_previous_card()
    {
        var j = new SentenceJoiner();
        Assert.Equal("If we don't leave now,", j.Prepare(1, "If we don't leave now,", "MARCUS", T0));
        Assert.Equal("If we don't leave now, the storm will catch us.", j.Prepare(2, "the storm will catch us.", "MARCUS", T0.AddSeconds(2)));
    }

    [Fact]
    public void Complete_previous_line_is_not_joined()
    {
        var j = new SentenceJoiner();
        j.Prepare(1, "We have to go.", null, T0);
        Assert.Equal("Now.", j.Prepare(2, "Now.", null, T0.AddSeconds(1)));
    }

    [Fact]
    public void Different_speaker_or_late_line_is_not_joined()
    {
        var j = new SentenceJoiner();
        j.Prepare(1, "Wait, I think", "ANYA", T0);
        Assert.Equal("you should go.", j.Prepare(2, "you should go.", "MARCUS", T0.AddSeconds(1)));
        j.Prepare(3, "And then", "ANYA", T0.AddSeconds(2));
        Assert.Equal("we ran.", j.Prepare(4, "we ran.", "ANYA", T0.AddSeconds(20)));
    }

    [Fact]
    public void Rolling_caption_overlap_is_written_once()
    {
        Assert.Equal("organize these pieces. The bubble turrets, I got to say, they look real.",
            SentenceJoiner.Join("organize these pieces. The bubble turrets, I got to", "turrets, I got to say, they look real."));
    }

    [Fact]
    public void Ellipsis_continuation_drops_dots()
    {
        Assert.Equal("I was going to tell you", SentenceJoiner.Join("I was going to...", "...tell you"));
    }

    [Fact]
    public void Revision_of_same_line_keeps_prefix()
    {
        var j = new SentenceJoiner();
        j.Prepare(1, "When we get there,", null, T0);
        j.Prepare(2, "we", null, T0.AddSeconds(1));
        Assert.Equal("When we get there, we split up.", j.Prepare(2, "we split up.", null, T0.AddSeconds(1.5)));
    }

    [Theory]
    [InlineData("Hello.", false)]
    [InlineData("Really?!", false)]
    [InlineData("\"Run!\"", false)]
    [InlineData("I think", true)]
    [InlineData("Wait,", true)]
    [InlineData("So...", true)]
    [InlineData("You--", true)]
    public void Incomplete_detection(string text, bool incomplete) => Assert.Equal(incomplete, SentenceJoiner.IsIncomplete(text));

    [Fact]
    public void Long_chain_is_capped()
    {
        var j = new SentenceJoiner { MaxChars = 40 };
        j.Prepare(1, "one two three four five six seven", null, T0);
        Assert.Equal("eight nine ten eleven", j.Prepare(2, "eight nine ten eleven", null, T0.AddSeconds(1)));
    }
}

public class SentenceJoinerContinuationTests
{
    [Theory]
    [InlineData("Was she acting weird, or...", "No more than usual. Why?", false)]
    [InlineData("So I was going to...", "...tell you about it.", true)]
    [InlineData("Keep your head down and", "follow the river.", true)]
    [InlineData("Go on ahead,", "I'll catch up with you.", true)]
    [InlineData("Wait", "Who are you?", false)]
    public void Continuation(string prev, string next, bool expected) => Assert.Equal(expected, SentenceJoiner.LooksLikeContinuation(prev, next));
}

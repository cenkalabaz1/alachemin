using Alachemin.Core.Pipeline;
using Xunit;

namespace Alachemin.Core.Tests;

/// <summary>Mantıksız metin süzgeci ve adsız satır kapısı (01.12.2026).</summary>
public class JunkFilterTests
{
    [Theory]
    [InlineData("GPU stages • 1 s average Budget 16.7 ms / frame Frame rate and pacing Input 0.4 ms Not measured 1920x1080 60 Hz • 99% re-timed")]
    [InlineData("FPS 60 • CPU 12% • GPU 87% • 16.6 ms")]
    [InlineData("Input 0.4 ms Present 0.5 ms Latency 21.0 ms")]
    [InlineData("1920x1080 60 Hz HDR 10 bit 4:4:4")]
    [InlineData("00:12:45 / 01:30:00 1234 5678")]
    public void Stats_and_panels_are_junk(string text)
    {
        Assert.True(TextTools.IsJunk(text));
        Assert.True(TextTools.IsNoise(text));
    }

    [Theory]
    [InlineData("Lucia: We have to get out of here before the cops show up.")]
    [InlineData("I'll give you 50% of the cut, take it or leave it.")]
    [InlineData("Meet me at 5 o'clock by the docks.")]
    [InlineData("Agent: We have a cash settlement ready for you, Kyle.")]
    [InlineData("Stop! Turn around! This whole area is off-limits!")]
    public void Real_subtitles_are_not_junk(string text) => Assert.False(TextTools.IsJunk(text));

    [Fact]
    public void Auto_gate_learns_named_game_and_skips_nameless()
    {
        var g = new SpeakerGate();
        for (var i = 0; i < SpeakerGate.MinSamples; i++) Assert.True(g.Allow("Lucia", "Hey.", NamelessLines.Auto));
        Assert.False(g.Allow(null, "Retry Checkpoint Restart Mission", NamelessLines.Auto));
        Assert.True(g.Allow(null, "Follow the Mutandis agent", NamelessLines.Auto)); // görev ipucu
        Assert.True(g.Allow("Jason", "Let's go.", NamelessLines.Auto));
    }

    [Fact]
    public void Auto_gate_stays_open_for_games_without_names()
    {
        var g = new SpeakerGate();
        for (var i = 0; i < 15; i++) Assert.True(g.Allow(null, "Where were you last night?", NamelessLines.Auto));
    }

    [Fact]
    public void Auto_gate_reopens_when_game_stops_using_names()
    {
        var g = new SpeakerGate();
        for (var i = 0; i < SpeakerGate.Window; i++) g.Allow("Lucia", "Hey.", NamelessLines.Auto);
        var allowed = 0;
        for (var i = 0; i < SpeakerGate.Window; i++) if (g.Allow(null, "Where were you?", NamelessLines.Auto)) allowed++;
        Assert.True(allowed > 0);
    }

    [Fact]
    public void Modes_translate_and_skip()
    {
        var g = new SpeakerGate();
        Assert.True(g.Allow(null, "Where were you?", NamelessLines.Translate));
        Assert.False(g.Allow(null, "Where were you?", NamelessLines.Skip));
        Assert.True(g.Allow(null, "Go to the marker.", NamelessLines.Skip));
    }
}

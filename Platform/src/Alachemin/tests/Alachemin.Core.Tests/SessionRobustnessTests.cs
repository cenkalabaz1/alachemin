using Alachemin.Core.Pipeline;
using Alachemin.Core.Reading;

namespace Alachemin.Core.Tests;

public class FrameGateTests
{
    private static readonly DateTime T0 = new(2026, 11, 30, 21, 0, 0, DateTimeKind.Utc);
    private static DateTime At(double sec) => T0.AddSeconds(sec);

    [Fact]
    public void OnlyOneInFlight_LastSkippedFrameReadAfterFinish()
    {
        var g = new FrameGate<string>();
        var t1 = g.TryBegin("a", At(0));
        Assert.True(t1 > 0);
        Assert.Equal(0, g.TryBegin("b", At(1)));
        Assert.Equal(0, g.TryBegin("c", At(2)));

        Assert.True(g.Finish(t1, At(3), out var next, out var t2));
        Assert.Equal("c", next); // yalnız SON atlanan
        Assert.True(t2 > t1);

        Assert.True(g.Finish(t2, At(4), out next, out _));
        Assert.Null(next);
        Assert.False(g.IsBusy);
    }

    [Fact]
    public void NoSkippedFrame_FinishOpensGate()
    {
        var g = new FrameGate<string>();
        var t = g.TryBegin("a", At(0));
        Assert.True(g.Finish(t, At(1), out var next, out _));
        Assert.Null(next);
        Assert.True(g.TryBegin("b", At(2)) > 0);
    }

    [Fact]
    public void Watchdog_AbandonsReadStuckOver15s_LateResultIgnored()
    {
        var g = new FrameGate<string>();
        var old = g.TryBegin("a", At(0));
        Assert.False(g.AbandonIfStuck(At(14.9)));
        Assert.Equal(0, g.TryBegin("b", At(14.9)));

        Assert.True(g.AbandonIfStuck(At(15.1)));
        Assert.False(g.IsCurrent(old));
        var fresh = g.TryBegin("c", At(15.2));
        Assert.True(fresh > 0);

        // Eski okuma sonunda biter: yeni okumayı bozmamalı.
        Assert.False(g.Finish(old, At(20), out var next, out _));
        Assert.Null(next);
        Assert.True(g.IsCurrent(fresh));
    }

    [Fact]
    public void Reset_InvalidatesRunningTicket()
    {
        var g = new FrameGate<string>();
        var t = g.TryBegin("a", At(0));
        g.Reset();
        Assert.False(g.IsCurrent(t));
        Assert.True(g.TryBegin("b", At(1)) > 0);
    }
}

public class DeepReadPolicyTests
{
    [Fact]
    public void EveryThirdConsecutiveEmptyChangedRead_TriggersDeepRead()
    {
        var p = new DeepReadPolicy();
        Assert.False(p.Record(true, true));
        Assert.False(p.Record(true, true));
        Assert.True(p.Record(true, true));
        Assert.False(p.Record(true, true));
        Assert.False(p.Record(true, true));
        Assert.True(p.Record(true, true));
    }

    [Fact]
    public void NonEmptyRead_ResetsCount_UnchangedFrameIgnored()
    {
        var p = new DeepReadPolicy();
        p.Record(true, true);
        p.Record(true, true);
        Assert.False(p.Record(false, true)); // görüntü değişmedi: sayılmaz
        Assert.False(p.Record(true, false)); // dolu okuma sayacı sıfırlar
        Assert.False(p.Record(true, true));
        Assert.False(p.Record(true, true));
        Assert.True(p.Record(true, true));
    }
}

public class SettledTextTests
{
    private static readonly DateTime T0 = new(2026, 11, 30, 21, 0, 0, DateTimeKind.Utc);
    private static DateTime At(int ms) => T0.AddMilliseconds(ms);

    [Fact]
    public void DecidedLine_NotReprocessed_WhileOnScreen()
    {
        var s = new SettledText();
        s.Remember("We have to leave before the storm hits.", At(0));
        Assert.True(s.IsSettled("We have to leave before the storm hits.", At(500)));
        Assert.True(s.IsSettled("We have to leave before the storm hits", At(1500))); // OCR varyantı
        Assert.True(s.IsSettled("We have to leave before the storm hits.", At(2800))); // sürekli görüldükçe unutulmaz
    }

    [Fact]
    public void ForgottenAfter1500msOfAbsence()
    {
        var s = new SettledText();
        s.Remember("We have to leave before the storm hits.", At(0));
        Assert.False(s.IsSettled("We have to leave before the storm hits.", At(1600)));
        Assert.Equal(0, s.Count);
    }

    [Fact]
    public void GrownLine_IsNotSettled()
    {
        var s = new SettledText();
        s.Remember("We have to leave before the", At(0));
        Assert.False(s.IsSettled("We have to leave before the storm hits", At(100)));
    }

    [Fact]
    public void IgnoresSpeakerLabel_AndForgetWorks()
    {
        var s = new SettledText();
        s.Remember("Hi there.", At(0));
        Assert.True(s.IsSettled("ANYA: Hi there.", At(100)));
        s.Forget("Hi there.");
        Assert.False(s.IsSettled("Hi there.", At(200)));
    }
}

public class StaleTrackerTests
{
    private static readonly DateTime T0 = new(2026, 11, 30, 21, 0, 0, DateTimeKind.Utc);
    private static DateTime At(int ms) => T0.AddMilliseconds(ms);

    [Fact]
    public void StaleOnlyAfter2500msOffScreen()
    {
        var t = new StaleTracker();
        Assert.False(t.IsStale(1, At(0))); // hiç kalkmadı
        t.Gone(1, At(0));
        Assert.False(t.IsStale(1, At(2400)));
        Assert.True(t.IsStale(1, At(2600)));
    }

    [Fact]
    public void LineComingBack_ClearsStaleness()
    {
        var t = new StaleTracker();
        t.Gone(1, At(0));
        t.Back(1);
        Assert.False(t.IsStale(1, At(9000)));
    }
}

public class SilenceWatchTests
{
    private static readonly DateTime T0 = new(2026, 11, 30, 21, 0, 0, DateTimeKind.Utc);
    private static DateTime At(int ms) => T0.AddMilliseconds(ms);

    [Fact]
    public void StableUnshownText_ForcedOnceAfter10s()
    {
        var w = new SilenceWatch();
        Assert.False(w.Feed("lets go to the old bridge", At(0)));
        Assert.False(w.Feed("lets go to the old bridge", At(9000)));
        Assert.True(w.Feed("lets go to the old bridge", At(10100)));
        Assert.False(w.Feed("lets go to the old bridge", At(12000))); // yalnız bir kez
    }

    [Fact]
    public void ShownText_NeverForced_ChangedTextRestartsClock()
    {
        var w = new SilenceWatch();
        w.Feed("first line here", At(0));
        w.NoteShown();
        Assert.False(w.Feed("first line here", At(11000)));

        w.Feed("a completely different line", At(11500));
        Assert.False(w.Feed("a completely different line", At(20000)));
        Assert.True(w.Feed("a completely different line", At(21600)));
    }

    [Fact]
    public void EmptyRead_ResetsClock()
    {
        var w = new SilenceWatch();
        w.Feed("some text on screen", At(0));
        w.Feed("", At(5000));
        Assert.False(w.Feed("some text on screen", At(10500)));
    }
}

public class ClipGuardTests
{
    private static readonly DateTime T0 = new(2026, 11, 30, 21, 0, 0, DateTimeKind.Utc);
    private static DateTime At(int ms) => T0.AddMilliseconds(ms);

    private static IReadOnlyList<OcrLine> Mid() => [new("Hello there", 0.1, 0.3, 0.5, 0.3)];
    private static IReadOnlyList<OcrLine> TouchingBottom() => [new("Hello there", 0.1, 0.7, 0.5, 0.29)];
    private static IReadOnlyList<OcrLine> TouchingTop() => [new("Hello there", 0.1, 0.01, 0.5, 0.3)];

    [Fact]
    public void MiddleLine_NeverHeld()
    {
        var g = new ClipGuard();
        Assert.False(g.ShouldHold(Mid(), At(0)));
        Assert.False(g.IsHolding);
    }

    [Fact]
    public void EdgeTouchingLine_HeldUpTo600ms_ThenAccepted()
    {
        var g = new ClipGuard();
        Assert.True(g.ShouldHold(TouchingBottom(), At(0)));
        Assert.True(g.ShouldHold(TouchingBottom(), At(500)));
        Assert.False(g.HoldExpired(At(500)));
        Assert.True(g.HoldExpired(At(600)));
        Assert.False(g.ShouldHold(TouchingBottom(), At(650)));
    }

    [Fact]
    public void NonTouchingRead_EndsHold()
    {
        var g = new ClipGuard();
        Assert.True(g.ShouldHold(TouchingTop(), At(0)));
        Assert.False(g.ShouldHold(Mid(), At(200)));
        Assert.False(g.IsHolding);
        Assert.True(g.ShouldHold(TouchingTop(), At(300))); // yeni bekleme yeniden başlar
    }

    [Fact]
    public void Touches_IgnoresEmptyOrZeroSizedLines()
    {
        Assert.False(ClipGuard.Touches([new OcrLine("x", 0, 0, 0, 0)]));
        Assert.False(ClipGuard.Touches([new OcrLine("  ", 0, 0, 1, 1)]));
    }
}

public class SpeakerLabelFlipTests
{
    private static readonly DateTime T0 = new(2026, 11, 30, 21, 0, 0, DateTimeKind.Utc);
    private static DateTime At(int ms) => T0.AddMilliseconds(ms);

    [Fact]
    public void LabelDisappears_NoClearNoReshow()
    {
        var s = new SubtitleStabilizer();
        var first = s.Observe("ANYA: Hi there.", At(0), true);
        Assert.Single(first);
        Assert.Equal(StabilizerEventKind.Shown, first[0].Kind);
        Assert.Equal("ANYA", first[0].Speaker);

        for (var i = 1; i <= 5; i++)
            Assert.Empty(s.Observe("Hi there.", At(i * 150), false));
        Assert.Equal(first[0].Id, s.CurrentId);
    }

    [Fact]
    public void LabelAppears_NoClearNoReshow()
    {
        var s = new SubtitleStabilizer();
        var first = s.Observe("Hi there.", At(0), true);
        Assert.Single(first);

        for (var i = 1; i <= 5; i++)
            Assert.Empty(s.Observe("ANYA: Hi there.", At(i * 150), false));
        Assert.Equal(first[0].Id, s.CurrentId);
    }

    [Fact]
    public void FlipFlop_AcrossReads_StaysSingleLine()
    {
        var s = new SubtitleStabilizer();
        var events = new List<StabilizerEvent>();
        string[] reads = ["ANYA: Hi there.", "Hi there.", "ANYA: Hi there.", "Hi there.", "ANYA: Hi there."];
        for (var i = 0; i < reads.Length; i++) events.AddRange(s.Observe(reads[i], At(i * 200), i == 0));
        Assert.Single(events);
    }

    [Fact]
    public void ForceAccept_ShowsPendingCandidate()
    {
        var s = new SubtitleStabilizer();
        Assert.Empty(s.Observe("so we should probably head over", At(0), true)); // noktasız: 2. okuma gerekir
        var e = s.ForceAccept(At(100));
        Assert.Single(e);
        Assert.Equal(StabilizerEventKind.Shown, e[0].Kind);
        Assert.Empty(s.ForceAccept(At(200)));
    }

    [Fact]
    public void NoteSeen_PreventsInstantClearAfterSkippedReads()
    {
        var s = new SubtitleStabilizer();
        s.Observe("We have to leave before the storm hits.", At(0), true);
        s.Observe("", At(100), true);      // OCR kaçırdı
        s.NoteSeen();                       // sonra oturmuş okuma görüldü
        Assert.Empty(s.Observe("", At(1000), true)); // sayaç yeniden başladı: 800 ms dolmadı
    }
}

using Alachemin.Core.Dubbing;
using Alachemin.Core.Settings;

namespace Alachemin.Core.Tests;

public class TurkishNumbersTests
{
    [Theory]
    [InlineData(0, "sıfır")]
    [InlineData(1, "bir")]
    [InlineData(3, "üç")]
    [InlineData(10, "on")]
    [InlineData(11, "on bir")]
    [InlineData(25, "yirmi beş")]
    [InlineData(99, "doksan dokuz")]
    [InlineData(100, "yüz")]
    [InlineData(101, "yüz bir")]
    [InlineData(200, "iki yüz")]
    [InlineData(999, "dokuz yüz doksan dokuz")]
    [InlineData(1000, "bin")]
    [InlineData(1001, "bin bir")]
    [InlineData(1990, "bin dokuz yüz doksan")]
    [InlineData(2000, "iki bin")]
    [InlineData(2026, "iki bin yirmi altı")]
    [InlineData(10000, "on bin")]
    [InlineData(100000, "yüz bin")]
    [InlineData(123456, "yüz yirmi üç bin dört yüz elli altı")]
    [InlineData(999999, "dokuz yüz doksan dokuz bin dokuz yüz doksan dokuz")]
    public void ToWords_ReadsTurkishNumbers(int n, string expected) => Assert.Equal(expected, TurkishNumbers.ToWords(n));

    [Theory]
    [InlineData(-1)]
    [InlineData(1_000_000)]
    public void ToWords_OutOfRange_Throws(int n) => Assert.Throws<ArgumentOutOfRangeException>(() => TurkishNumbers.ToWords(n));

    [Theory]
    [InlineData("3 kapı", "üç kapı")]
    [InlineData("25 yıl önce", "yirmi beş yıl önce")]
    [InlineData("Yıl 1990.", "Yıl bin dokuz yüz doksan.")]
    [InlineData("%50 indirim", "yüzde elli indirim")]
    [InlineData("50% indirim", "yüzde elli indirim")]
    [InlineData("%12,5", "yüzde on iki virgül beş")]
    [InlineData("3,5 saat", "üç virgül beş saat")]
    [InlineData("3.5 saat", "üç virgül beş saat")]
    [InlineData("1,25", "bir virgül yirmi beş")]
    [InlineData("2,05", "iki virgül sıfır beş")]
    [InlineData("1.000 altın", "bin altın")]
    [InlineData("12.345 can", "on iki bin üç yüz kırk beş can")]
    [InlineData("1 ile 2 arası", "bir ile iki arası")]
    [InlineData("Sayı 7!", "Sayı yedi!")]
    public void Convert_ReplacesNumbers(string input, string expected) => Assert.Equal(expected, TurkishNumbers.Convert(input));

    [Fact]
    public void Convert_LongAndZeroLeading_ReadDigitByDigit()
    {
        Assert.Equal("sıfır sıfır yedi", TurkishNumbers.Convert("007"));
        Assert.Equal("beş dört üç iki bir sıfır dokuz", TurkishNumbers.Convert("5432109"));
    }

    [Theory]
    [InlineData("M16 tüfeği")]
    [InlineData("Ses yok")]
    [InlineData("")]
    public void Convert_LeavesOthersAlone(string input) => Assert.Equal(input, TurkishNumbers.Convert(input));

    [Fact]
    public void Convert_DigitGluedToLetterAfter_GetsSpace() => Assert.Equal("üç D oyun", TurkishNumbers.Convert("3D oyun"));
}

public class SpeechTextTests
{
    [Fact]
    public void Prepare_StripsSpeakerLabelAndConvertsNumbers() =>
        Assert.Equal("üç adım geri.", SpeechText.Prepare("KRATOS: 3 adım geri."));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("...")]
    [InlineData("— !?")]
    public void Prepare_SkipsEmptyOrPunctuationOnly(string? text) => Assert.Null(SpeechText.Prepare(text));

    [Fact]
    public void Prepare_KeepsPlainLine() => Assert.Equal("Köprüye varmalıyız.", SpeechText.Prepare("  Köprüye varmalıyız.  "));
}

public class SpeechQueueTests
{
    [Fact]
    public void Interrupt_ClearsPendingAndCutsPlaying()
    {
        var q = new SpeechQueue<int>();
        q.Offer(1, false);
        q.Offer(2, false);
        var r = q.Offer(3, interrupt: true);
        Assert.Equal([1, 2], r.Dropped);
        Assert.True(r.CutPlaying);
        Assert.Equal(1, q.Count);
        Assert.True(q.TryTake(out var next));
        Assert.Equal(3, next);
    }

    [Fact]
    public void NoInterrupt_KeepsThree_DropsOldestPending()
    {
        var q = new SpeechQueue<int>();
        foreach (var i in new[] { 1, 2, 3 }) Assert.Empty(q.Offer(i, false).Dropped);
        var r = q.Offer(4, false);
        Assert.Equal([1], r.Dropped);
        Assert.False(r.CutPlaying);
        Assert.Equal(SpeechQueue<int>.Capacity, q.Count);
        var order = new List<int>();
        while (q.TryTake(out var x)) order.Add(x);
        Assert.Equal([2, 3, 4], order);
    }

    [Fact]
    public void TryTake_OnEmpty_IsFalse() => Assert.False(new SpeechQueue<int>().TryTake(out _));

    [Fact]
    public void Clear_ReturnsPending()
    {
        var q = new SpeechQueue<int>();
        q.Offer(1, false);
        q.Offer(2, false);
        Assert.Equal([1, 2], q.Clear());
        Assert.Equal(0, q.Count);
    }
}

public class VoiceChooserTests
{
    private static readonly string[] Installed = ["en1", "tr1", "tr2", "tr3"];
    private static readonly string[] Turkish = ["tr1", "tr2", "tr3"];

    [Fact]
    public void Mapping_WinsOverEverything()
    {
        var s = new DubbingSettings { VoiceId = "tr1", AutoAlternate = true, SpeakerVoices = new() { ["anya"] = "tr3" } };
        Assert.Equal("tr3", VoiceChooser.Choose(s, "  ANYA ", Installed, Turkish));
    }

    [Fact]
    public void MappedVoiceNotInstalled_FallsBack()
    {
        var s = new DubbingSettings { VoiceId = "tr2", SpeakerVoices = new() { ["anya"] = "gone" } };
        Assert.Equal("tr2", VoiceChooser.Choose(s, "Anya", Installed, Turkish));
    }

    [Fact]
    public void UnmappedSpeaker_UsesDefaultVoice()
    {
        var s = new DubbingSettings { VoiceId = "tr2" };
        Assert.Equal("tr2", VoiceChooser.Choose(s, "Bob", Installed, Turkish));
        Assert.Equal("tr2", VoiceChooser.Choose(s, null, Installed, Turkish));
    }

    [Fact]
    public void NoDefault_UsesFirstTurkish()
    {
        Assert.Equal("tr1", VoiceChooser.Choose(new DubbingSettings(), "Bob", Installed, Turkish));
        Assert.Equal("tr1", VoiceChooser.Choose(new DubbingSettings { VoiceId = "gone" }, null, Installed, Turkish));
    }

    [Fact]
    public void NoVoices_ReturnsNull() =>
        Assert.Null(VoiceChooser.Choose(new DubbingSettings(), "Bob", [], []));

    [Fact]
    public void AutoAlternate_IsStableAndSpreads()
    {
        var s = new DubbingSettings { AutoAlternate = true };
        var first = VoiceChooser.Choose(s, "Kratos", Installed, Turkish);
        for (var i = 0; i < 5; i++) Assert.Equal(first, VoiceChooser.Choose(s, "kratos", Installed, Turkish));
        var picks = Enumerable.Range(0, 30).Select(i => VoiceChooser.Choose(s, "Karakter" + i, Installed, Turkish)).Distinct().Count();
        Assert.True(picks >= 2);
    }

    [Fact]
    public void AutoAlternate_NeedsTwoTurkishVoices_AndASpeaker()
    {
        var s = new DubbingSettings { AutoAlternate = true, VoiceId = "tr2" };
        Assert.Equal("tr2", VoiceChooser.Choose(s, "Bob", ["tr1", "tr2"], ["tr1"]));
        Assert.Equal("tr2", VoiceChooser.Choose(s, null, Installed, Turkish));
    }

    [Fact]
    public void StableHash_IsDeterministic() => Assert.Equal(VoiceChooser.StableHash("anya"), VoiceChooser.StableHash("anya"));
}

public class DubbingSettingsTests
{
    [Fact]
    public void Sanitized_ClampsRanges()
    {
        var s = new DubbingSettings { Volume = 500, Rate = 9, Pitch = 0 }.Sanitized();
        Assert.Equal(100, s.Volume);
        Assert.Equal(2.0, s.Rate);
        Assert.Equal(0.5, s.Pitch);
        var low = new DubbingSettings { Volume = -4, Rate = double.NaN, Pitch = 3 }.Sanitized();
        Assert.Equal(0, low.Volume);
        Assert.Equal(1.0, low.Rate);
        Assert.Equal(1.5, low.Pitch);
    }

    [Fact]
    public void Sanitized_NormalizesSpeakerMap()
    {
        var s = new DubbingSettings { SpeakerVoices = new() { [" Anya "] = " v1 ", [""] = "x", ["bob"] = " " } }.Sanitized();
        Assert.Single(s.SpeakerVoices);
        Assert.Equal("v1", s.SpeakerVoices["anya"]);
    }

    [Fact]
    public void Defaults_KeepCurrentBehaviour()
    {
        var s = new DubbingSettings();
        Assert.True(s.InterruptOnNew);
        Assert.Equal("", s.DeviceId);
    }

    [Fact]
    public void AppSettings_Sanitized_ClampsDubbingOptions() =>
        Assert.Equal(100, (new AppSettings { DubbingOptions = new DubbingSettings { Volume = 999 } }).Sanitized().DubbingOptions.Volume);
}

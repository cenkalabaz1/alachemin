using Alachemin.Core.Capture;
using Alachemin.Core.Pipeline;
using Alachemin.Core.Reading;
using Alachemin.Core.Settings;

namespace Alachemin.Core.Tests;

/// <summary>Altyazı akışı: hızlı konuşmada satır kaybı ve sabit görüntüde yarım kalan karar.</summary>
public class AkisEk
{
    private static readonly DateTime T0 = new(2026, 12, 30, 9, 0, 0, DateTimeKind.Utc);

    private static SubtitleState Ready(long id, string text) =>
        new(id, SubtitleStatus.Ready, "x", null, text, null, "t", 1, false);

    private sealed class Rig
    {
        public DateTime Now = T0;
        public readonly List<SubtitleState> Out = [];
        public readonly DisplayGate Gate;
        public Rig() => Gate = new DisplayGate(
            () => new DisplayTiming { MinSeconds = 1.2, HoldSeconds = 0.5, MaxSeconds = 0, CharsPerSecond = 0 }, () => Now, Out.Add);
        public void After(double sec) { Now = Now.AddSeconds(sec); Gate.Tick(); }
    }

    [Fact]
    public void BekleyenKisaSatir_EkranBosalincaKaybolmaz()
    {
        var r = new Rig();
        r.Gate.Feed(Ready(1, "Birinci"));
        r.Now = r.Now.AddSeconds(0.3);
        r.Gate.Feed(Ready(2, "İkinci")); // birinci en kısa süresini doldurmadı: bekler
        r.Gate.Feed(SubtitleState.Empty); // ikinci oyunda kalktı
        r.After(1.0);
        Assert.Equal("İkinci", r.Out[^1].Target);
        r.After(1.3);
        Assert.Equal(SubtitleStatus.Empty, r.Out[^1].Status); // asılı da kalmaz
    }

    [Fact]
    public void GeriGelenSatirinUstune_BekleyenYazilmaz()
    {
        var r = new Rig();
        r.Gate.Feed(Ready(1, "Birinci"));
        r.Gate.Feed(Ready(2, "İkinci"));
        r.Gate.Feed(Ready(1, "Birinci"));
        r.After(2);
        Assert.Equal("Birinci", r.Out[^1].Target);
    }

    [Fact]
    public void Surdurunce_DuraklamadanOncekiBekleyenGosterilmez()
    {
        var r = new Rig();
        r.Gate.Feed(Ready(1, "Birinci"));
        r.Gate.Feed(Ready(2, "İkinci"));
        r.Gate.Frozen = true;
        r.Gate.Frozen = false;
        r.Gate.Feed(SubtitleState.Empty);
        r.After(3);
        Assert.DoesNotContain(r.Out, s => s.Target == "İkinci");
    }

    [Fact]
    public void KararYarimken_YenidenOkumaIstenir()
    {
        var s = new SubtitleStabilizer();
        Assert.False(s.NeedsRead);
        s.Observe("Go to the airport", T0, true); // noktasız: ikinci okuma gerekir
        Assert.True(s.NeedsRead);
        Assert.Single(s.Observe("Go to the airport", T0.AddMilliseconds(150), false));
        Assert.False(s.NeedsRead);

        s.Observe("", T0.AddSeconds(3), true); // kalktı: silinene kadar okunur
        Assert.True(s.NeedsRead);
        Assert.Single(s.Observe("", T0.AddSeconds(3.9), false));
        Assert.False(s.NeedsRead);
    }

    [Fact]
    public void SabitGoruntude_NoktasizSatir_YenilenmeyiBeklemez()
    {
        // Okuma döngüsünün kuralı: zamanlayıcı "gerek yok" dese de karar yarımsa okunur.
        var frame = RegionSignature.Of(new Frame(64, 12, 64 * 4, new byte[64 * 12 * 4], T0));
        var scheduler = new ReadScheduler();
        var s = new SubtitleStabilizer();
        for (var i = 0; ; i++)
        {
            Assert.True(i < 3, "noktasız satır sabit görüntüde gecikti");
            var reason = scheduler.Decide(frame);
            if (reason == ReadReason.None && !s.NeedsRead) continue;
            if (s.Observe("Go to the airport", T0.AddMilliseconds(100 * i), reason == ReadReason.First).Count > 0) break;
        }
    }
}

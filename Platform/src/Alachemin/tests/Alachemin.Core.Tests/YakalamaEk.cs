using Alachemin.Core.Capture;

namespace Alachemin.Core.Tests;

/// <summary>Sırası gelmeyen son karenin ne kadar bekletileceği (sahne donunca son altyazı kaybolmasın).</summary>
public class YakalamaEkTests
{
    private static readonly DateTime T0 = new(2026, 12, 30, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Bekletilen_kare_kalan_sure_dolunca_alinir()
    {
        var p = new FramePacer();
        Assert.Equal(TimeSpan.Zero, p.Remaining(T0));
        Assert.True(p.ShouldTake(T0));

        var early = T0.AddMilliseconds(40);
        Assert.False(p.ShouldTake(early));
        var wait = p.Remaining(early);
        Assert.Equal(TimeSpan.FromMilliseconds(60), wait);
        Assert.True(p.ShouldTake(early + wait));
    }

    [Fact]
    public void Saat_geri_alininca_yakalama_beklemez()
    {
        var p = new FramePacer();
        Assert.True(p.ShouldTake(T0));
        var back = T0.AddHours(-1);
        Assert.Equal(TimeSpan.Zero, p.Remaining(back));
        Assert.True(p.ShouldTake(back));
    }
}

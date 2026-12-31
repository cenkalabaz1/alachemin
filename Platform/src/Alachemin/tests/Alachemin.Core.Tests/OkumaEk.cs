using Alachemin.Core.Capture;
using Alachemin.Core.Geometry;
using Alachemin.Core.Reading;

namespace Alachemin.Core.Tests;

public class OkumaEk
{
    /// <summary>Koyu zemine ince dikey çizgilerden "yazı": A = boşluk, B = tam boy, C = alt yarı. Kalınlık boya oranlı.</summary>
    private static Frame Text(int w, int h, int top, int height, string text)
    {
        var f = Frames.Solid(w, h, 30);
        for (var i = 0; i < text.Length; i++)
            for (var y = top + (text[i] - 'A' == 2 ? height / 2 : 0); text[i] != 'A' && y < top + height; y++)
                for (var x = 100 + i * height / 2; x < 100 + i * height / 2 + height / 8; x++)
                {
                    var o = y * f.Stride + x * 4;
                    f.Bgra[o] = f.Bgra[o + 1] = f.Bgra[o + 2] = 240;
                }
        return f;
    }

    [Theory]
    [InlineData(1459, 346, 24)]  // altyazı bandı, 1080p
    [InlineData(1843, 1037, 24)] // tam ekran hazır alan, 1080p
    [InlineData(3686, 2074, 48)] // tam ekran hazır alan, 4K
    public void YeniSatir_AlanNeKadarBuyukOlsaDaKacmaz(int w, int h, int size)
    {
        // Yazının yeri hücre ve örnek sırasına denk gelmese de görülmeli.
        for (var top = 40; top < 140; top += 7)
        {
            var s = new ReadScheduler();
            s.Decide(RegionSignature.Of(Text(w, h, top, size, "")));
            Assert.Equal(ReadReason.Changed, s.Decide(RegionSignature.Of(Text(w, h, top, size, "BBCBB"))));
            Assert.Equal(ReadReason.Changed, s.Decide(RegionSignature.Of(Text(w, h, top, size, "BCABB"))));
        }
    }

    [Fact]
    public void GrenliAyniKare_YenidenOkutmaz()
    {
        var random = new Random(1);
        Frame Grain()
        {
            var f = Text(1459, 346, 200, 30, "ABCABC");
            for (var i = 0; i < f.Bgra.Length; i++) f.Bgra[i] = (byte)Math.Clamp(f.Bgra[i] + random.Next(-12, 13), 0, 255);
            return f;
        }
        Assert.InRange(RegionSignature.Of(Grain()).MaxDifference(RegionSignature.Of(Grain())), 0, ReadScheduler.ChangeThreshold);
    }

    [Fact]
    public void AlanBicimiDegisince_FarkliSayilir()
    {
        var s = new ReadScheduler();
        s.Decide(RegionSignature.Of(Frames.Solid(1459, 346, 30)));
        Assert.Equal(ReadReason.Changed, s.Decide(RegionSignature.Of(Frames.Solid(1843, 1037, 30))));
    }

    [Theory]
    [InlineData(2.0)]
    [InlineData(3.0)]
    [InlineData(0.7)]
    public void Buyutme_CiftDogrusalSonucuVerir(double factor)
    {
        // Sıkı olmayan satırlı kare: dolgu baytları sonuca karışmamalı.
        const int W = 23, H = 17, Stride = W * 4 + 12;
        var bytes = new byte[Stride * H];
        new Random(5).NextBytes(bytes);
        var src = new Frame(W, H, Stride, bytes, DateTime.UtcNow);
        var dst = ImageOps.Scale(src, factor);
        for (var y = 0; y < dst.Height; y++)
            for (var x = 0; x < dst.Width; x++)
            {
                double fx = Math.Max(0, (x + 0.5) * W / dst.Width - 0.5), fy = Math.Max(0, (y + 0.5) * H / dst.Height - 0.5);
                int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(x0 + 1, W - 1), y1 = Math.Min(y0 + 1, H - 1);
                for (var c = 0; c < 4; c++)
                {
                    double P(int px, int py) => bytes[py * Stride + px * 4 + c];
                    var top = P(x0, y0) + (P(x1, y0) - P(x0, y0)) * (fx - x0);
                    var bottom = P(x0, y1) + (P(x1, y1) - P(x0, y1)) * (fx - x0);
                    Assert.InRange(dst.Bgra[y * dst.Stride + x * 4 + c] - (top + (bottom - top) * (fy - y0)), -1, 1);
                }
            }
    }
}

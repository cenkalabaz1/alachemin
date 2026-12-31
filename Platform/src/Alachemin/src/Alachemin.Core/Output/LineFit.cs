using Alachemin.Core.Geometry;

namespace Alachemin.Core.Output;

/// <summary>Uzun çevirinin ekranda kesilmemesi için saf hesaplar (katman, yayın penceresi, çeviri kutuları).</summary>
public static class LineFit
{
    /// <summary>Yazı en çok bu orana kadar küçülür; daha küçüğü okunmaz.</summary>
    public const double MinScale = 0.6;

    /// <summary>
    /// Metnin <paramref name="maxLines"/> satıra sığdığı en büyük ölçek (1 … <see cref="MinScale"/>, %5 adımla).
    /// <paramref name="linesAt"/> verilen ölçeği uygulayıp satır sayısını ölçer; son çağrı her zaman dönen ölçekledir.
    /// </summary>
    public static double Scale(Func<double, int> linesAt, int maxLines)
    {
        for (var percent = 100; ; percent -= 5)
        {
            var k = percent / 100.0;
            if (linesAt(k) <= maxLines || k <= MinScale) return k;
        }
    }

    /// <summary>Kutuyu aşağı doğru <paramref name="height"/> yüksekliğe uzatır; ekranın altına taşacaksa yukarı kaydırır.</summary>
    public static PixelRect GrowDown(PixelRect box, int height, PixelRect screen)
    {
        height = Math.Min(height, screen.Height);
        var y = Math.Max(screen.Y, Math.Min(box.Y, screen.Y + screen.Height - height));
        return box with { Y = y, Height = height };
    }
}

using Alachemin.Core.Geometry;
using Alachemin.Core.Settings;

namespace Alachemin.Core.Pipeline;

/// <summary>Çeviri kutusunun bant içindeki dikey hizası.</summary>
public enum BandAnchor { Top, Center, Bottom }

/// <summary>
/// Katmanın kaynak penceredeki yeri, pencereye oranla (0–1). Hem katman hem de arayüzdeki önizleme
/// ("Çeviri burada" kutusu) aynı hesabı kullanır; ikisi hep aynı yeri gösterir.
/// </summary>
/// <param name="Band">Katman penceresinin kaplayacağı bant.</param>
/// <param name="LineHeight">Bir satır yazının yüksekliği (pencere yüksekliğine oranla), ölçek uygulanmış.</param>
public sealed record OverlayLayout(NormRect Band, double LineHeight, BandAnchor Anchor)
{
    /// <summary>Katman penceresinin en az genişliği (px, spesifikasyon §11).</summary>
    public const int MinWidthPx = 320;

    /// <summary>Katmanın ekranda görünür olması gereken en az boyut (px); altına düşerse varsayılan yere dönülür.</summary>
    public const int MinVisiblePx = 80;

    /// <summary>
    /// Katmanın piksel yerini düzeltir: en az <see cref="MinWidthPx"/> genişlik (ortadan genişler); ekranda
    /// <see cref="MinVisiblePx"/> pikselden az görünüyorsa kaynak pencerenin altında ortalı varsayılan yere döner
    /// ve ekrana sığdırılır. <paramref name="screen"/> sanal ekranın (tüm monitörler) sınırıdır.
    /// </summary>
    public static PixelRect FitPixels(PixelRect target, PixelRect window, PixelRect screen, int minHeight = 60)
    {
        var w = Math.Max(target.Width, MinWidthPx);
        var h = Math.Max(target.Height, minHeight);
        var r = new PixelRect(target.X - (w - target.Width) / 2, target.Y, w, h);
        if (VisibleWidth(r, screen) >= MinVisiblePx && VisibleHeight(r, screen) >= Math.Min(MinVisiblePx, h)) return r;

        w = Math.Max(MinWidthPx, Math.Min((int)(window.Width * 0.8), screen.Width));
        var x = window.X + (window.Width - w) / 2;
        var y = window.Y + window.Height - h - (int)(window.Height * 0.05);
        x = Math.Max(screen.X, Math.Min(x, screen.X + screen.Width - w));
        y = Math.Max(screen.Y, Math.Min(y, screen.Y + screen.Height - h));
        return new PixelRect(x, y, w, h);
    }

    private static int VisibleWidth(PixelRect r, PixelRect s) => Math.Max(0, Math.Min(r.X + r.Width, s.X + s.Width) - Math.Max(r.X, s.X));
    private static int VisibleHeight(PixelRect r, PixelRect s) => Math.Max(0, Math.Min(r.Y + r.Height, s.Y + s.Height) - Math.Max(r.Y, s.Y));

    /// <summary>
    /// Katmanın ekrandaki piksel yerini kaynak pencereye oranlı banda çevirir (konumlandırma modundan çıkınca kaydedilir).
    /// Pencerenin dışına taşan kısım kırpılır; en az %5'lik kenar kuralı <see cref="NormRect.Normalized"/>'dadır.
    /// </summary>
    public static NormRect ToWindowBand(PixelRect overlay, PixelRect window)
    {
        var w = Math.Max(1, window.Width);
        var h = Math.Max(1, window.Height);
        return new NormRect(
            (double)(overlay.X - window.X) / w, (double)(overlay.Y - window.Y) / h,
            (double)(overlay.X + overlay.Width - window.X) / w, (double)(overlay.Y + overlay.Height - window.Y) / h).Normalized();
    }

    /// <summary>Orijinal altyazı ölçülemediğinde varsayılan satır yüksekliği (pencerenin %4'ü).</summary>
    public const double DefaultLineHeight = 0.04;

    /// <summary>
    /// Çeviri yazısının en küçük satır yüksekliği (pencereye oranla). Görev ipucu gibi küçük oyun yazıları ölçüldüğünde
    /// çeviri de o kadar küçülüp okunmaz oluyordu (canlı denemede ~%2,3); okunur alt sınır %3,4.
    /// </summary>
    public const double MinLineHeight = 0.034;

    /// <summary>Sabit boyda kullanılan satır yüksekliği (pencerenin %3,7'si; 1080p'de ~40 px).</summary>
    public const double FixedLineHeight = 0.037;

    /// <summary>
    /// Bandın taşıması gereken yükseklik, satır yüksekliği biriminde: <paramref name="maxLines"/> satır çeviri
    /// (yazı ≈ 1,1 × satır, satır aralığı 1,3) + konuşmacı adı + kutu iç boşluğu. Band bundan küçük olunca katman
    /// yazıyı orantılı küçültüyordu; uzun satırda yazı boyu değişmesinin nedeni buydu.
    /// </summary>
    public static double NeededLines(int maxLines) => 1.43 * Math.Clamp(maxLines, 1, 3) + 1.45;

    public static OverlayLayout Compute(NormRect area, SourceGeometry? geometry, OverlayPlacement placement, int scalePercent,
        NormRect? custom = null, bool fixedSize = false, int maxLines = 2)
    {
        var k = Math.Clamp(scalePercent, 50, 200) / 100.0;
        var measured = geometry is { LineHeight: > 0 };
        var line = (fixedSize ? FixedLineHeight : Math.Max(measured ? geometry!.LineHeight : DefaultLineHeight, MinLineHeight)) * k;
        // Kaynak yazının kutusu: ölçüldüyse OCR kutusu, yoksa alanın alt kısmı.
        var src = measured
            ? geometry!.Box
            : new NormRect(area.Left, Math.Max(area.Top, area.Bottom - line * 2.2), area.Right, area.Bottom);
        // İki satır çeviri + konuşmacı adı sığacak yükseklik.
        var bandH = Math.Min(1, Math.Max(src.Height + line * 2.5, line * NeededLines(maxLines)));
        double left = area.Left, right = area.Right;
        if (right - left < 0.25) { var c = (left + right) / 2; left = c - 0.125; right = c + 0.125; }

        // Kullanıcının sürükleyip bıraktığı yer: bant olduğu gibi kullanılır (pencereye oranlı, pencereyle birlikte taşınır).
        if (placement == OverlayPlacement.Custom && custom is { } cb)
            return new OverlayLayout(cb.Normalized(), line, BandAnchor.Center);

        double top;
        BandAnchor anchor;
        switch (placement)
        {
            case OverlayPlacement.Above:
                top = src.Top - line * 0.3 - bandH;
                anchor = BandAnchor.Bottom;
                break;
            case OverlayPlacement.Bottom or OverlayPlacement.Custom: // Custom + bant yok: alta
                top = 0.97 - bandH;
                anchor = BandAnchor.Bottom;
                left = 0.1; right = 0.9;
                break;
            case OverlayPlacement.Top:
                top = 0.03;
                anchor = BandAnchor.Top;
                left = 0.1; right = 0.9;
                break;
            default: // Cover
                top = src.Top + src.Height / 2 - bandH / 2;
                anchor = BandAnchor.Center;
                break;
        }
        top = Math.Clamp(top, 0, 1 - bandH);
        return new OverlayLayout(new NormRect(Math.Max(0, left), top, Math.Min(1, right), top + bandH), line, anchor);
    }
}

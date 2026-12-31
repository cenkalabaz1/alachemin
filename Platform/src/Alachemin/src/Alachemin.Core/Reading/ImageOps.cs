using Alachemin.Core.Capture;
using Alachemin.Core.Geometry;

namespace Alachemin.Core.Reading;

/// <summary>Kare üzerinde basit, bağımlılıksız görüntü işlemleri.</summary>
public static class ImageOps
{
    /// <summary>Karenin bir dikdörtgenini sıkı satırlı (stride = genişlik×4) yeni kareye kopyalar.</summary>
    public static Frame Crop(Frame frame, PixelRect r)
    {
        var x = Math.Clamp(r.X, 0, frame.Width - 1);
        var y = Math.Clamp(r.Y, 0, frame.Height - 1);
        var w = Math.Clamp(r.Width, 1, frame.Width - x);
        var h = Math.Clamp(r.Height, 1, frame.Height - y);
        var stride = w * 4;
        var bytes = new byte[stride * h];
        for (var row = 0; row < h; row++)
            Buffer.BlockCopy(frame.Bgra, (y + row) * frame.Stride + x * 4, bytes, row * stride, stride);
        return new Frame(w, h, stride, bytes, frame.CapturedUtc);
    }

    public static Frame Crop(Frame frame, NormRect area) => Crop(frame, area.ToPixels(frame.Width, frame.Height));

    /// <summary>
    /// Çift doğrusal büyütme. OCR küçük yazıyı (≈20 px altı satır yüksekliği) kötü okur;
    /// küçük kırpıntılar okumadan önce büyütülür.
    /// </summary>
    public static Frame Scale(Frame src, double factor)
    {
        var w = Math.Max(1, (int)Math.Round(src.Width * factor));
        var h = Math.Max(1, (int)Math.Round(src.Height * factor));
        var stride = w * 4;
        var dst = new byte[stride * h];
        // Ağırlıklar 1/1024'lük tamsayı. Yatay büyütme kaynak satırı başına bir kez yapılır, komşu çıktı satırları
        // onu paylaşır: piksel başına ondalık hesap bir altyazı bandında onlarca ms tutuyordu.
        var columns = new (int Left, int Right, int Weight)[w];
        for (var x = 0; x < w; x++)
        {
            var (x0, x1, tx) = Sample(x, src.Width, w);
            columns[x] = (x0 * 4, x1 * 4, tx);
        }
        int[] upper = new int[stride], lower = new int[stride];
        int upperRow = -1, lowerRow = -1;
        for (var y = 0; y < h; y++)
        {
            var (y0, y1, ty) = Sample(y, src.Height, h);
            if (y0 == lowerRow) { (upper, lower) = (lower, upper); (upperRow, lowerRow) = (lowerRow, upperRow); }
            if (y0 != upperRow) Stretch(upperRow = y0, upper);
            if (y1 != lowerRow) Stretch(lowerRow = y1, lower);
            var line = dst.AsSpan(y * stride, stride);
            for (var i = 0; i < line.Length; i++)
                line[i] = (byte)((upper[i] * (1024 - ty) + lower[i] * ty + (1 << 19)) >> 20);
        }
        return new Frame(w, h, stride, dst, src.CapturedUtc);

        void Stretch(int y, int[] row)
        {
            var from = src.Bgra.AsSpan(y * src.Stride, src.Width * 4);
            var o = 0;
            foreach (var (l, r, tx) in columns)
                for (var c = 0; c < 4; c++)
                    row[o++] = from[l + c] * (1024 - tx) + from[r + c] * tx;
        }

        static (int First, int Second, int Weight) Sample(int i, int from, int to)
        {
            var f = Math.Max(0, (i + 0.5) * from / to - 0.5);
            var first = (int)f;
            return (first, Math.Min(first + 1, from - 1), (int)Math.Round((f - first) * 1024));
        }
    }

    /// <summary>
    /// Yalnız açık renkli (altyazı gibi beyaz/sarı) pikselleri bırakır, gerisini siyaha çeker ve tersine çevirir:
    /// sonuç beyaz zemin üstünde siyah yazı. Karmaşık oyun arka planında OCR'a yardımcı ikinci deneme.
    /// </summary>
    public static Frame BrightTextOnly(Frame src, int lumaThreshold = 170)
    {
        var dst = new byte[src.Height * src.Width * 4];
        var stride = src.Width * 4;
        for (var y = 0; y < src.Height; y++)
            for (var x = 0; x < src.Width; x++)
            {
                var v = src.Luma(x, y) >= lumaThreshold ? (byte)0 : (byte)255;
                var o = y * stride + x * 4;
                dst[o] = dst[o + 1] = dst[o + 2] = v;
                dst[o + 3] = 255;
            }
        return new Frame(src.Width, src.Height, stride, dst, src.CapturedUtc);
    }
}

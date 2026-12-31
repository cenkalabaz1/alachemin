namespace Alachemin.Core.Geometry;

/// <summary>
/// Kareye oranlı dikdörtgen: tüm kenarlar 0..1 aralığında, kaynağın çözünürlüğünden bağımsız.
/// Kullanıcının seçtiği okuma alanı bu biçimde saklanır; pencere boyutu değişse de alan doğru yere düşer.
/// </summary>
public readonly record struct NormRect(double Left, double Top, double Right, double Bottom)
{
    /// <summary>Bir kenarın en küçük oranı; daha küçük alan OCR için anlamsız.</summary>
    public const double MinSpan = 0.05;

    /// <summary>Varsayılan altyazı bandı: ekranın alt-orta kısmı.</summary>
    public static NormRect SubtitleBand { get; } = new(0.12, 0.64, 0.88, 0.96);

    /// <summary>Hazır alanlar (arayüzdeki "Alt", "Üst", "Tam ekran" düğmeleri).</summary>
    public static NormRect BottomPreset { get; } = new(0.05, 0.70, 0.95, 0.95);
    public static NormRect TopPreset { get; } = new(0.05, 0.03, 0.95, 0.25);
    public static NormRect FullPreset { get; } = new(0.02, 0.02, 0.98, 0.98);

    public static NormRect Full { get; } = new(0, 0, 1, 1);

    public double Width => Right - Left;
    public double Height => Bottom - Top;

    /// <summary>Sınırların dışına taşan, ters çevrilmiş ya da fazla küçük alanı geçerli hale getirir.</summary>
    public NormRect Normalized()
    {
        var l = Math.Clamp(Math.Min(Left, Right), 0, 1);
        var r = Math.Clamp(Math.Max(Left, Right), 0, 1);
        var t = Math.Clamp(Math.Min(Top, Bottom), 0, 1);
        var b = Math.Clamp(Math.Max(Top, Bottom), 0, 1);
        (l, r) = Grow(l, r);
        (t, b) = Grow(t, b);
        return new(l, t, r, b);

        static (double, double) Grow(double a, double b)
        {
            if (b - a >= MinSpan) return (a, b);
            var mid = (a + b) / 2;
            a = Math.Clamp(mid - MinSpan / 2, 0, 1 - MinSpan);
            return (a, a + MinSpan);
        }
    }

    /// <summary>Piksel karşılığı (en az 1×1).</summary>
    public PixelRect ToPixels(int width, int height)
    {
        var n = Normalized();
        var x = (int)Math.Floor(n.Left * width);
        var y = (int)Math.Floor(n.Top * height);
        var w = Math.Max(1, (int)Math.Ceiling(n.Right * width) - x);
        var h = Math.Max(1, (int)Math.Ceiling(n.Bottom * height) - y);
        return new(x, y, Math.Min(w, width - x), Math.Min(h, height - y));
    }
}

public readonly record struct PixelRect(int X, int Y, int Width, int Height);

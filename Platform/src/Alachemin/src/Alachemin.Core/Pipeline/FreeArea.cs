using Alachemin.Core.Geometry;

namespace Alachemin.Core.Pipeline;

/// <summary>Çeviri kutularının yazı boyu hesabı (saf; ölçüm gerçek yazı tipi olmadan, ortalama harf genişliğiyle yapılır).</summary>
public static class FitFont
{
    /// <summary>Ortalama harf genişliği / yazı boyu (Segoe UI benzeri yazı tipleri için ihtiyatlı değer).</summary>
    public const double CharWidth = 0.55;
    public const double LineHeight = 1.25;

    /// <summary>Sözcük sarmalı ile kaç satır tutar (uzun sözcük harf sayısıyla bölünür).</summary>
    public static int WrapLines(string text, int charsPerLine)
    {
        charsPerLine = Math.Max(1, charsPerLine);
        var lines = 0;
        var cur = 0;
        foreach (var word in text.Split([' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
        {
            var len = word.Length;
            if (cur > 0 && cur + 1 + len <= charsPerLine) { cur += 1 + len; continue; }
            if (cur > 0) { lines++; cur = 0; }
            while (len > charsPerLine) { lines++; len -= charsPerLine; }
            cur = len;
        }
        return cur > 0 ? lines + 1 : lines;
    }

    /// <summary>Metnin kutuya (genişlik × yükseklik, aynı birimde) sığdığı en büyük yazı boyu, [min, max] aralığında; sığmazsa min.</summary>
    public static double Fit(string text, double width, double height, double min = 9, double max = 48)
    {
        if (width <= 0 || height <= 0) return min;
        var cap = Math.Min(max, Math.Floor(height / LineHeight));
        for (var size = cap; size > min; size--)
        {
            var perLine = (int)Math.Floor(width / (size * CharWidth));
            if (perLine >= 1 && WrapLines(text, perLine) * size * LineHeight <= height) return size;
        }
        return min;
    }
}

/// <summary>Alan seçerek çeviri: sürüklemeden alan çıkarma ve sonuç kutusunun yeri.</summary>
public static class FreeArea
{
    /// <summary>Bu pikselden küçük sürükleme tıklama sayılır.</summary>
    public const int MinDragPx = 12;

    /// <summary>İki tıklama noktasından (pencere pikseli) oranlı alan; çok küçükse null.</summary>
    public static NormRect? FromDrag(double x0, double y0, double x1, double y1, double width, double height)
    {
        if (width <= 0 || height <= 0) return null;
        var l = Math.Clamp(Math.Min(x0, x1), 0, width);
        var r = Math.Clamp(Math.Max(x0, x1), 0, width);
        var t = Math.Clamp(Math.Min(y0, y1), 0, height);
        var b = Math.Clamp(Math.Max(y0, y1), 0, height);
        if (r - l < MinDragPx || b - t < MinDragPx) return null;
        return new NormRect(l / width, t / height, r / width, b / height);
    }

    /// <summary>Çevirinin kutu boyu: genişlik seçime yakın (en az 280 px, pencerenin %70'ini aşmaz), yükseklik sarmadan.</summary>
    public static (int Width, int Height) ResultSize(string text, double fontPx, int selectionWidth, int maxWidth)
    {
        var w = Math.Clamp(selectionWidth, 280, Math.Max(280, (int)(maxWidth * 0.7)));
        var perLine = Math.Max(1, (int)((w - fontPx) / (fontPx * FitFont.CharWidth)));
        var lines = Math.Max(1, FitFont.WrapLines(text, perLine));
        return (w, (int)Math.Ceiling(lines * fontPx * FitFont.LineHeight + fontPx * 0.9));
    }

    /// <summary>Sonuç kutusunun yeri: seçimin hemen altı, sığmazsa üstü, o da olmazsa sınır içine kaydırılmış; yatayda seçime ortalı.</summary>
    public static PixelRect NearSelection(PixelRect selection, int boxWidth, int boxHeight, PixelRect bounds, int gap = 8)
    {
        var x = selection.X + (selection.Width - boxWidth) / 2;
        var y = selection.Y + selection.Height + gap;
        if (y + boxHeight > bounds.Y + bounds.Height) y = selection.Y - gap - boxHeight;
        x = Math.Max(bounds.X, Math.Min(x, bounds.X + bounds.Width - boxWidth));
        y = Math.Max(bounds.Y, Math.Min(y, bounds.Y + bounds.Height - boxHeight));
        return new PixelRect(x, y, boxWidth, boxHeight);
    }
}

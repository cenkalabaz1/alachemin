namespace Alachemin.Core.Capture;

/// <summary>
/// Yakalanmış tek kare: 32 bit BGRA, satır başına <see cref="Stride"/> bayt, üstten alta.
/// Kare değişmez kabul edilir; okuyan kopyalamadan kullanabilir.
/// </summary>
public sealed class Frame
{
    public Frame(int width, int height, int stride, byte[] bgra, DateTime capturedUtc)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Kare boyutu sıfır olamaz.");
        if (stride < width * 4) throw new ArgumentOutOfRangeException(nameof(stride));
        if (bgra.Length < stride * height) throw new ArgumentException("Piksel dizisi kare boyutundan küçük.", nameof(bgra));
        Width = width;
        Height = height;
        Stride = stride;
        Bgra = bgra;
        CapturedUtc = capturedUtc;
    }

    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }
    public byte[] Bgra { get; }
    public DateTime CapturedUtc { get; }

    /// <summary>(x, y) pikselinin parlaklığı 0..255 (ITU-R BT.601 tamsayı yaklaşımı).</summary>
    public int Luma(int x, int y)
    {
        var i = y * Stride + x * 4;
        return (Bgra[i] * 29 + Bgra[i + 1] * 150 + Bgra[i + 2] * 77) >> 8;
    }
}

/// <summary>Kare veren her kaynağın (pencere yakalama, ileride başka kaynaklar) ortak yüzü.</summary>
public interface IFrameSource : IDisposable
{
    /// <summary>Yeni kare. Arka plan iş parçacığından gelir.</summary>
    event Action<Frame>? FrameArrived;

    /// <summary>Durum değişikliği (başladı, yedek yönteme geçti, pencere kapandı…).</summary>
    event Action<CaptureStatus>? StatusChanged;

    CaptureStatus Status { get; }
}

public enum CaptureState { Idle, Starting, Running, Fallback, Lost, Failed }

/// <param name="Method">"wgc" ya da "printwindow".</param>
/// <param name="Message">Kullanıcıya gösterilebilecek Türkçe açıklama (yoksa boş).</param>
public sealed record CaptureStatus(CaptureState State, string Method = "", string Message = "", int Width = 0, int Height = 0);

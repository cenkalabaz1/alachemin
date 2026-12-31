namespace Alachemin.Core.Capture;

/// <summary>
/// Kaynak penceresi sürekli simsiyah mı? (Korumalı/DRM içerik, küçültülmüş pencere ya da kapalı yayın.)
/// Kareden seyrek bir ızgara örneklenir; tüm örnekler çok koyuysa kare "siyah" sayılır.
/// <see cref="Threshold"/> boyunca kesintisiz siyah kalınca <see cref="IsBlack"/> true olur.
/// </summary>
public sealed class BlackFrameWatch(TimeSpan? threshold = null)
{
    /// <summary>Bu parlaklığın altı siyah sayılır (0..255).</summary>
    public const int DarkLuma = 12;

    /// <summary>Izgara: 16×9 örnek.</summary>
    private const int Columns = 16, Rows = 9;

    public TimeSpan Threshold { get; } = threshold ?? TimeSpan.FromSeconds(4);

    private DateTime? _blackSinceUtc;

    public bool IsBlack { get; private set; }

    /// <returns>Durum değiştiyse true.</returns>
    public bool Observe(Frame frame)
    {
        var black = LooksBlack(frame);
        var before = IsBlack;
        if (!black)
        {
            _blackSinceUtc = null;
            IsBlack = false;
        }
        else
        {
            _blackSinceUtc ??= frame.CapturedUtc;
            IsBlack = frame.CapturedUtc - _blackSinceUtc.Value >= Threshold;
        }
        return before != IsBlack;
    }

    public static bool LooksBlack(Frame frame)
    {
        for (var r = 0; r < Rows; r++)
        {
            var y = (int)((r + 0.5) * frame.Height / Rows);
            for (var c = 0; c < Columns; c++)
            {
                var x = (int)((c + 0.5) * frame.Width / Columns);
                if (frame.Luma(x, y) > DarkLuma) return false;
            }
        }
        return true;
    }
}

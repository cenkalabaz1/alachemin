using Alachemin.Core.Capture;

namespace Alachemin.Core.Reading;

/// <summary>
/// Altyazı alanının küçük gri özeti: alan <see cref="Columns"/> sütuna ve kareye yakın hücrelere bölünür,
/// her hücrenin ortalama parlaklığı tutulur. Yazı değişince bazı hücreler belirgin biçimde değişir.
/// Satır sayısı alanın biçimine uyar: sabit 12 satırda tam ekran alanın hücresi yazıdan 3 kat yüksek kalıyor,
/// yeni altyazının farkı ortalamada eriyip kaçıyordu.
/// </summary>
public sealed class RegionSignature
{
    public const int Columns = 128, MinRows = 12, MaxRows = 128;

    /// <summary>Hücre kenarı başına en çok örnek. 4 örnek yazının ince çizgilerini (hatta satırın tamamını) atlıyordu.</summary>
    private const int SamplesPerEdge = 12;

    private RegionSignature(byte[] cells) => Cells = cells;

    public byte[] Cells { get; }

    /// <summary>Kırpılmış alandan imza çıkarır.</summary>
    public static RegionSignature Of(Frame crop)
    {
        var rows = Math.Clamp((int)Math.Round((double)Columns * crop.Height / crop.Width), MinRows, MaxRows);
        var cells = new byte[Columns * rows];
        for (var r = 0; r < rows; r++)
        {
            var y0 = r * crop.Height / rows;
            var y1 = Math.Max(y0 + 1, (r + 1) * crop.Height / rows);
            var stepY = (y1 - y0 + SamplesPerEdge - 1) / SamplesPerEdge;
            for (var c = 0; c < Columns; c++)
            {
                var x0 = c * crop.Width / Columns;
                var x1 = Math.Max(x0 + 1, (c + 1) * crop.Width / Columns);
                var stepX = (x1 - x0 + SamplesPerEdge - 1) / SamplesPerEdge;
                int sum = 0, n = 0;
                for (var y = y0; y < y1; y += stepY)
                    for (var x = x0; x < x1; x += stepX)
                    {
                        sum += crop.Luma(x, y);
                        n++;
                    }
                cells[r * Columns + c] = (byte)(sum / n);
            }
        }
        return new RegionSignature(cells);
    }

    /// <summary>İki imza arasındaki en büyük hücre farkı (0..255). Alanın biçimi değiştiyse bütünüyle farklı sayılır.</summary>
    public int MaxDifference(RegionSignature other)
    {
        if (Cells.Length != other.Cells.Length) return 255;
        var max = 0;
        for (var i = 0; i < Cells.Length; i++)
        {
            var d = Math.Abs(Cells[i] - other.Cells[i]);
            if (d > max) max = d;
        }
        return max;
    }
}

public enum ReadReason { None, First, Changed, Settling, Refresh }

/// <summary>
/// Her karede OCR yapmak pahalıdır. Bu sınıf yalnız gerektiğinde okumaya karar verir:
/// - İlk kare ve son okumaya göre bir hücre <see cref="ChangeThreshold"/>'dan fazla değiştiyse → oku.
/// - Değişimden sonraki <see cref="SettleReads"/> karede daha hassas eşikle (<see cref="SettleThreshold"/>) oku:
///   yazı belirme animasyonu bitince son hali yakalanır.
/// - Hiç değişmese de <see cref="RefreshAfterFrames"/> karede bir yeniden oku (OCR'ın kaçırdığını telafi).
/// </summary>
public sealed class ReadScheduler
{
    public const int ChangeThreshold = 16;
    public const int SettleThreshold = 4;
    public const int SettleReads = 2;
    public const int RefreshAfterFrames = 20;

    private readonly Lock _lock = new(); // Reset arayüzden, Decide okuma iş parçacığından gelir
    private RegionSignature? _lastRead;
    private int _framesSinceRead;
    private int _settleLeft;

    public ReadReason Decide(RegionSignature current)
    {
        lock (_lock)
        {
            if (_lastRead is null) return Accept(current, ReadReason.First, settle: true);

            var diff = current.MaxDifference(_lastRead);
            if (diff > ChangeThreshold) return Accept(current, ReadReason.Changed, settle: true);
            if (_settleLeft > 0 && diff > SettleThreshold)
            {
                _settleLeft--;
                return Accept(current, ReadReason.Settling, settle: false);
            }

            _framesSinceRead++;
            if (_framesSinceRead >= RefreshAfterFrames) return Accept(current, ReadReason.Refresh, settle: false);
            return ReadReason.None;
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _lastRead = null;
            _framesSinceRead = 0;
            _settleLeft = 0;
        }
    }

    private ReadReason Accept(RegionSignature current, ReadReason reason, bool settle)
    {
        _lastRead = current;
        _framesSinceRead = 0;
        if (settle) _settleLeft = SettleReads;
        return reason;
    }
}

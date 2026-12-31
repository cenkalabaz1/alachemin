using System.Text;

namespace Alachemin.Core.Output;

/// <summary>
/// Üretilmiş QR sembolü: kare modül matrisi (true = koyu). Bu sınıf yalnız veri taşır; kodlama <see cref="QrEncoder"/> içindedir.
/// </summary>
public sealed class QrCode
{
    private readonly bool[,] _modules;
    private readonly bool[,] _function;

    internal QrCode(int version, int mask, bool[,] modules, bool[,] function, byte[] codewords)
    {
        Version = version;
        Mask = mask;
        _modules = modules;
        _function = function;
        Codewords = codewords;
        Size = version * 4 + 17;
    }

    /// <summary>1–10.</summary>
    public int Version { get; }

    /// <summary>Seçilen maske deseni, 0–7.</summary>
    public int Mask { get; }

    /// <summary>Kenar uzunluğu (modül): 4 × sürüm + 17.</summary>
    public int Size { get; }

    /// <summary>Veri + hata düzeltme sözcükleri (blokları serpiştirilmiş, yerleşim sırasıyla).</summary>
    public byte[] Codewords { get; }

    /// <summary>Koyu modül mü; x sütun, y satır.</summary>
    public bool this[int x, int y] => x >= 0 && y >= 0 && x < Size && y < Size && _modules[y, x];

    /// <summary>Bu modül işlev deseni (bulucu, zamanlama, hizalama, biçim/sürüm bilgisi) mi, veri bölgesi değil mi.</summary>
    public bool IsFunction(int x, int y) => _function[y, x];

    /// <summary>
    /// Sembolü SVG olarak çizer: beyaz zemin + koyu modüller, çevresinde <paramref name="quiet"/> modüllük sessiz bölge (okuyucular
    /// için en az 4 önerilir). Renkler sabittir (açık/koyu temadan bağımsız okunsun). Yalnız sayısal veri içerir.
    /// </summary>
    public string ToSvg(int quiet = 4)
    {
        var total = Size + quiet * 2;
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {total} {total}\" shape-rendering=\"crispEdges\" role=\"img\" aria-label=\"QR kod\">");
        sb.Append($"<rect width=\"{total}\" height=\"{total}\" fill=\"#ffffff\"/><path fill=\"#000000\" d=\"");
        for (var y = 0; y < Size; y++)
        {
            var x = 0;
            while (x < Size)
            {
                if (!_modules[y, x]) { x++; continue; }
                var start = x;
                while (x < Size && _modules[y, x]) x++;
                sb.Append($"M{start + quiet} {y + quiet}h{x - start}v1h-{x - start}z");
            }
        }
        sb.Append("\"/></svg>");
        return sb.ToString();
    }
}

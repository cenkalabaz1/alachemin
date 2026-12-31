using System.Text;

namespace Alachemin.Core.Output;

/// <summary>
/// Küçük, bağımsız QR kodu üretici (ISO/IEC 18004): bayt kipi, hata düzeltme düzeyi M, sürüm 1–10
/// (en çok 213 bayt; yerel ağ adresi için fazlasıyla yeter). Reed–Solomon (GF(256), 0x11D), maske seçimi (ceza kuralları N1–N4),
/// biçim ve sürüm bilgisi BCH kodlarıyla. Ağ, dosya ya da paket kullanmaz.
/// </summary>
public static class QrEncoder
{
    public const int MaxVersion = 10;

    /// <summary>Sürüme göre blok yapısı (düzey M): toplam sözcük, blok başına hata düzeltme sözcüğü, grup 1 (blok sayısı, veri sözcüğü), grup 2.</summary>
    public readonly record struct BlockLayout(int Total, int EcPerBlock, int Blocks1, int Data1, int Blocks2, int Data2)
    {
        public int DataCodewords => Blocks1 * Data1 + Blocks2 * Data2;
    }

    private static readonly BlockLayout[] Layouts =
    [
        new(26, 10, 1, 16, 0, 0),   // 1
        new(44, 16, 1, 28, 0, 0),   // 2
        new(70, 26, 1, 44, 0, 0),   // 3
        new(100, 18, 2, 32, 0, 0),  // 4
        new(134, 24, 2, 43, 0, 0),  // 5
        new(172, 16, 4, 27, 0, 0),  // 6
        new(196, 18, 4, 31, 0, 0),  // 7
        new(242, 22, 2, 38, 2, 39), // 8
        new(292, 22, 3, 36, 2, 37), // 9
        new(346, 26, 4, 43, 1, 44), // 10
    ];

    private static readonly int[][] AlignmentCenters =
    [
        [], [6, 18], [6, 22], [6, 26], [6, 30], [6, 34], [6, 22, 38], [6, 24, 42], [6, 26, 46], [6, 28, 50],
    ];

    public static BlockLayout LayoutOf(int version) => Layouts[version - 1];

    /// <summary>Bayt kipinde en çok kaç bayt sığar (sürüm başına).</summary>
    public static int CapacityBytes(int version) => (LayoutOf(version).DataCodewords * 8 - 4 - (version >= 10 ? 16 : 8)) / 8;

    /// <summary>UTF-8 olarak kodlar. Metin 213 bayttan uzunsa <see cref="ArgumentException"/>.</summary>
    public static QrCode Encode(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Encode(Encoding.UTF8.GetBytes(text));
    }

    public static QrCode Encode(byte[] payload)
    {
        var version = 0;
        for (var v = 1; v <= MaxVersion; v++)
            if (payload.Length <= CapacityBytes(v)) { version = v; break; }
        if (version == 0) throw new ArgumentException($"QR için metin çok uzun (en çok {CapacityBytes(MaxVersion)} bayt).");

        var data = BuildData(payload, version);
        var all = AddErrorCorrection(data, version);

        var size = version * 4 + 17;
        var modules = new bool[size, size];
        var isFunction = new bool[size, size];
        DrawFunctionPatterns(modules, isFunction, version);
        PlaceCodewords(modules, isFunction, all);

        // En düşük cezalı maskeyi seç.
        var bestMask = 0;
        var bestPenalty = int.MaxValue;
        for (var mask = 0; mask < 8; mask++)
        {
            ApplyMask(modules, isFunction, mask);
            DrawFormatBits(modules, isFunction, mask);
            var penalty = Penalty(modules);
            if (penalty < bestPenalty) { bestPenalty = penalty; bestMask = mask; }
            ApplyMask(modules, isFunction, mask); // geri al (XOR)
        }
        ApplyMask(modules, isFunction, bestMask);
        DrawFormatBits(modules, isFunction, bestMask);
        return new QrCode(version, bestMask, modules, isFunction, all);
    }

    // ---- veri sözcükleri ----

    /// <summary>Kip + uzunluk + baytlar + bitirici + dolgu: yalnız veri sözcükleri (hata düzeltmesiz).</summary>
    public static byte[] BuildData(byte[] payload, int version)
    {
        var bits = new List<bool>();
        void Put(int value, int count) { for (var i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0); }

        Put(0b0100, 4); // bayt kipi
        Put(payload.Length, version >= 10 ? 16 : 8);
        foreach (var b in payload) Put(b, 8);

        var capacityBits = LayoutOf(version).DataCodewords * 8;
        Put(0, Math.Min(4, capacityBits - bits.Count)); // bitirici
        while (bits.Count % 8 != 0) bits.Add(false);

        var result = new List<byte>();
        for (var i = 0; i < bits.Count; i += 8)
        {
            var v = 0;
            for (var j = 0; j < 8; j++) v = (v << 1) | (bits[i + j] ? 1 : 0);
            result.Add((byte)v);
        }
        for (var pad = 0xEC; result.Count < capacityBits / 8; pad ^= 0xEC ^ 0x11) result.Add((byte)pad);
        return [.. result];
    }

    /// <summary>Veriyi bloklara böler, her bloğa hata düzeltme ekler ve bloklar arası serpiştirir.</summary>
    public static byte[] AddErrorCorrection(byte[] data, int version)
    {
        var l = LayoutOf(version);
        var generator = Generator(l.EcPerBlock);
        var blocks = new List<byte[]>();
        var ecs = new List<byte[]>();
        var pos = 0;
        for (var b = 0; b < l.Blocks1 + l.Blocks2; b++)
        {
            var len = b < l.Blocks1 ? l.Data1 : l.Data2;
            var block = data.AsSpan(pos, len).ToArray();
            pos += len;
            blocks.Add(block);
            ecs.Add(Remainder(block, generator));
        }
        var result = new List<byte>(l.Total);
        var longest = Math.Max(l.Data1, l.Data2);
        for (var i = 0; i < longest; i++)
            foreach (var block in blocks)
                if (i < block.Length) result.Add(block[i]);
        for (var i = 0; i < l.EcPerBlock; i++)
            foreach (var ec in ecs) result.Add(ec[i]);
        return [.. result];
    }

    // ---- Reed–Solomon ----

    /// <summary>GF(256) çarpımı (indirgenemez çokterimli 0x11D).</summary>
    public static int Mul(int x, int y)
    {
        var z = 0;
        for (var i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return z;
    }

    /// <summary>Üreteç çokterimlisi (x − α⁰)…(x − α^(derece−1)); baştaki 1 yazılmaz.</summary>
    public static byte[] Generator(int degree)
    {
        var coef = new byte[degree];
        coef[degree - 1] = 1;
        var root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < degree; j++)
            {
                coef[j] = (byte)Mul(coef[j], root);
                if (j + 1 < degree) coef[j] ^= coef[j + 1];
            }
            root = Mul(root, 2);
        }
        return coef;
    }

    /// <summary>Veri çokterimlisinin üreteçle bölümünden kalan (hata düzeltme sözcükleri).</summary>
    public static byte[] Remainder(byte[] data, byte[] generator)
    {
        var result = new byte[generator.Length];
        foreach (var b in data)
        {
            var factor = b ^ result[0];
            Array.Copy(result, 1, result, 0, result.Length - 1);
            result[^1] = 0;
            for (var i = 0; i < result.Length; i++) result[i] ^= (byte)Mul(generator[i], factor);
        }
        return result;
    }

    // ---- yerleşim ----

    private static void SetFunction(bool[,] modules, bool[,] fn, int x, int y, bool dark)
    {
        modules[y, x] = dark;
        fn[y, x] = true;
    }

    private static void DrawFunctionPatterns(bool[,] m, bool[,] fn, int version)
    {
        var size = version * 4 + 17;
        for (var i = 0; i < size; i++)
        {
            SetFunction(m, fn, 6, i, i % 2 == 0);
            SetFunction(m, fn, i, 6, i % 2 == 0);
        }
        void Finder(int cx, int cy)
        {
            for (var dy = -4; dy <= 4; dy++)
                for (var dx = -4; dx <= 4; dx++)
                {
                    var dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    int x = cx + dx, y = cy + dy;
                    if (x >= 0 && x < size && y >= 0 && y < size) SetFunction(m, fn, x, y, dist != 2 && dist != 4);
                }
        }
        Finder(3, 3);
        Finder(size - 4, 3);
        Finder(3, size - 4);

        var centers = AlignmentCenters[version - 1];
        for (var i = 0; i < centers.Length; i++)
            for (var j = 0; j < centers.Length; j++)
            {
                var corner = (i == 0 && j == 0) || (i == 0 && j == centers.Length - 1) || (i == centers.Length - 1 && j == 0);
                if (corner) continue;
                for (var dy = -2; dy <= 2; dy++)
                    for (var dx = -2; dx <= 2; dx++)
                        SetFunction(m, fn, centers[i] + dx, centers[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }

        DrawFormatBits(m, fn, 0); // alanı işlev olarak ayır (gerçek değer maskeden sonra yazılır)
        if (version >= 7)
        {
            var bits = VersionBits(version);
            for (var i = 0; i < 18; i++)
            {
                var bit = ((bits >> i) & 1) != 0;
                var a = size - 11 + i % 3;
                var b = i / 3;
                SetFunction(m, fn, a, b, bit);
                SetFunction(m, fn, b, a, bit);
            }
        }
    }

    /// <summary>Sürüm bilgisi (yalnız sürüm ≥ 7): 6 bit sürüm + BCH(18,6) kalanı.</summary>
    public static int VersionBits(int version)
    {
        var rem = version;
        for (var i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
        return (version << 12) | rem;
    }

    /// <summary>Biçim bilgisi (hata düzeltme düzeyi M = 00 + maske, BCH(15,5), 0x5412 ile XOR).</summary>
    public static int FormatBits(int mask)
    {
        var data = mask; // düzey M = 0b00
        var rem = data;
        for (var i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        return ((data << 10) | rem) ^ 0x5412;
    }

    private static void DrawFormatBits(bool[,] m, bool[,] fn, int mask)
    {
        var size = m.GetLength(0);
        var bits = FormatBits(mask);
        bool Bit(int i) => ((bits >> i) & 1) != 0;
        for (var i = 0; i <= 5; i++) SetFunction(m, fn, 8, i, Bit(i));
        SetFunction(m, fn, 8, 7, Bit(6));
        SetFunction(m, fn, 8, 8, Bit(7));
        SetFunction(m, fn, 7, 8, Bit(8));
        for (var i = 9; i < 15; i++) SetFunction(m, fn, 14 - i, 8, Bit(i));
        for (var i = 0; i < 8; i++) SetFunction(m, fn, size - 1 - i, 8, Bit(i));
        for (var i = 8; i < 15; i++) SetFunction(m, fn, 8, size - 15 + i, Bit(i));
        SetFunction(m, fn, 8, size - 8, true); // hep koyu modül
    }

    private static void PlaceCodewords(bool[,] m, bool[,] fn, byte[] data)
    {
        var size = m.GetLength(0);
        var i = 0;
        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5; // zamanlama sütunu atlanır
            for (var vert = 0; vert < size; vert++)
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    var upward = ((right + 1) & 2) == 0;
                    var y = upward ? size - 1 - vert : vert;
                    if (fn[y, x] || i >= data.Length * 8) continue;
                    m[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                    i++;
                }
        }
    }

    // ---- maske ----

    public static bool MaskApplies(int mask, int x, int y) => mask switch
    {
        0 => (x + y) % 2 == 0,
        1 => y % 2 == 0,
        2 => x % 3 == 0,
        3 => (x + y) % 3 == 0,
        4 => (x / 3 + y / 2) % 2 == 0,
        5 => x * y % 2 + x * y % 3 == 0,
        6 => (x * y % 2 + x * y % 3) % 2 == 0,
        _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
    };

    private static void ApplyMask(bool[,] m, bool[,] fn, int mask)
    {
        var size = m.GetLength(0);
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
                if (!fn[y, x] && MaskApplies(mask, x, y)) m[y, x] = !m[y, x];
    }

    private static readonly bool[] FinderLike1 = [true, false, true, true, true, false, true, false, false, false, false];
    private static readonly bool[] FinderLike2 = [false, false, false, false, true, false, true, true, true, false, true];

    private static int Penalty(bool[,] m)
    {
        var size = m.GetLength(0);
        var score = 0;

        // N1: aynı renkte ≥5 ardışık modül; N3: 1:1:3:1:1 bulucu benzeri + 4 açık. Satırlar ve sütunlar.
        for (var pass = 0; pass < 2; pass++)
        {
            for (var line = 0; line < size; line++)
            {
                bool At(int i) => pass == 0 ? m[line, i] : m[i, line];
                var run = 1;
                for (var i = 1; i < size; i++)
                {
                    if (At(i) == At(i - 1)) run++;
                    else { if (run >= 5) score += 3 + (run - 5); run = 1; }
                }
                if (run >= 5) score += 3 + (run - 5);

                for (var i = 0; i + 11 <= size; i++)
                {
                    var a = true;
                    var b = true;
                    for (var k = 0; k < 11 && (a || b); k++)
                    {
                        var v = At(i + k);
                        if (v != FinderLike1[k]) a = false;
                        if (v != FinderLike2[k]) b = false;
                    }
                    if (a) score += 40;
                    if (b) score += 40;
                }
            }
        }

        // N2: 2×2 aynı renkli bloklar.
        for (var y = 0; y + 1 < size; y++)
            for (var x = 0; x + 1 < size; x++)
                if (m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) score += 3;

        // N4: koyu oranın %50'den sapması (5'er puanlık adımlar × 10).
        var dark = 0;
        foreach (var d in m) if (d) dark++;
        var total = size * size;
        var k4 = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
        score += Math.Max(0, k4) * 10;
        return score;
    }
}

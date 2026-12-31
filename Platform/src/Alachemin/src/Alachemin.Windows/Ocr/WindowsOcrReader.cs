using System.Runtime.InteropServices.WindowsRuntime;
using Alachemin.Core.Capture;
using Alachemin.Core.Reading;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using OcrLine = Alachemin.Core.Reading.OcrLine;

namespace Alachemin.Windows.Ocr;

/// <summary>
/// Windows'un yerleşik OCR motoru (Windows.Media.Ocr). Ek indirme gerektirmez,
/// ama okunacak dilin Windows dil paketi (OCR bileşeni) kurulu olmalıdır.
/// </summary>
public sealed class WindowsOcrReader : ITextReader
{
    private readonly OcrEngine? _engine;
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>İstek başına zaman aşımı.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Zaman aşımı gibi uyarılar için (uygulama günlüğe bağlar).</summary>
    public Action<string>? Warn { get; set; }

    /// <param name="languageTag">Oyunun dili; varsayılan İngilizce.</param>
    public WindowsOcrReader(string languageTag = "en-US")
    {
        Language? language = null;
        try { language = new Language(languageTag); } catch (ArgumentException) { }

        if (language is not null && OcrEngine.IsLanguageSupported(language))
            _engine = OcrEngine.TryCreateFromLanguage(language);
        // İngilizce bulunamazsa aynı yazı sistemindeki (Latin) bir profil dili de İngilizceyi okuyabilir.
        _engine ??= OcrEngine.TryCreateFromUserProfileLanguages();

        LanguageName = _engine?.RecognizerLanguage.DisplayName ?? "";
        UnavailableReason = _engine is null
            ? "Windows OCR için bir dil paketi bulunamadı. Ayarlar › Saat ve dil › Dil ve bölge › İngilizce (ABD) ekleyin."
            : "";
    }

    public bool IsAvailable => _engine is not null;
    public string UnavailableReason { get; }
    public string LanguageName { get; }

    public static uint MaxDimension => OcrEngine.MaxImageDimension;

    public async Task<IReadOnlyList<OcrLine>> ReadAsync(Frame image, CancellationToken cancellationToken = default)
    {
        if (_engine is null) throw new InvalidOperationException(UnavailableReason);
        var input = FitWithinLimit(image);

        // İstek başına 10 sn zaman aşımı (Analiz §4.1): aşılırsa boş sonuç + günlük, asla çökme/takılma yok.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        try
        {
            return await ReadCoreAsync(input, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Warn?.Invoke($"OCR isteği {RequestTimeout.TotalSeconds:0} sn'de bitmedi; boş sonuç döndü");
            return [];
        }
    }

    private async Task<IReadOnlyList<OcrLine>> ReadCoreAsync(Frame input, CancellationToken cancellationToken)
    {
        await _one.WaitAsync(cancellationToken);
        try
        {
            using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(
                ToTight(input).AsBuffer(), BitmapPixelFormat.Bgra8, input.Width, input.Height, BitmapAlphaMode.Premultiplied);
            var result = await _engine!.RecognizeAsync(bitmap).AsTask(cancellationToken);

            var lines = new List<OcrLine>(result.Lines.Count);
            foreach (var line in result.Lines)
            {
                if (line.Words.Count == 0) continue;
                double left = double.MaxValue, top = double.MaxValue, right = 0, bottom = 0;
                foreach (var word in line.Words)
                {
                    var r = word.BoundingRect;
                    left = Math.Min(left, r.X);
                    top = Math.Min(top, r.Y);
                    right = Math.Max(right, r.X + r.Width);
                    bottom = Math.Max(bottom, r.Y + r.Height);
                }
                lines.Add(new OcrLine(line.Text,
                    left / input.Width, top / input.Height, (right - left) / input.Width, (bottom - top) / input.Height));
            }
            lines.Sort((a, b) => a.Y.CompareTo(b.Y)); // yukarıdan aşağıya
            return lines;
        }
        finally { _one.Release(); }
    }

    /// <summary>OCR motorunun en büyük kenar sınırını aşan görüntü küçültülür.</summary>
    private static Frame FitWithinLimit(Frame image)
    {
        var max = (int)MaxDimension;
        var longest = Math.Max(image.Width, image.Height);
        return longest <= max ? image : ImageOps.Scale(image, (double)max / longest);
    }

    private static byte[] ToTight(Frame f)
    {
        if (f.Stride == f.Width * 4 && f.Bgra.Length == f.Stride * f.Height) return f.Bgra;
        var stride = f.Width * 4;
        var bytes = new byte[stride * f.Height];
        for (var y = 0; y < f.Height; y++) Buffer.BlockCopy(f.Bgra, y * f.Stride, bytes, y * stride, stride);
        return bytes;
    }
}

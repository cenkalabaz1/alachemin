using Alachemin.Core.Capture;

namespace Alachemin.Core.Reading;

/// <summary>OCR'ın okuduğu tek satır. Konum, okunan kırpıntıya oranlıdır (0..1).</summary>
public sealed record OcrLine(string Text, double X, double Y, double Width, double Height);

/// <summary>Bir görüntüden metin okuyan motor (Windows OCR, ileride PP-OCR).</summary>
public interface ITextReader
{
    /// <summary>Motor kullanılabilir mi (ör. dil paketi kurulu mu)?</summary>
    bool IsAvailable { get; }

    /// <summary>Kullanılamıyorsa kullanıcıya gösterilecek Türkçe açıklama.</summary>
    string UnavailableReason { get; }

    Task<IReadOnlyList<OcrLine>> ReadAsync(Frame image, CancellationToken cancellationToken = default);
}

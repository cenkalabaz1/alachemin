namespace Alachemin.Core.Pipeline;

/// <summary>
/// Deneme modunun yerleşik örnek satırları: oyun olmadan katman, OBS, TV ve dublajın çalıştığını göstermek için
/// oturuma (okuma/OCR'ın yerine) sırayla verilir. Konuşmacı etiketi olan satır "Ad: metin" biçimindedir.
/// </summary>
public static class DemoScript
{
    /// <summary>Satır metni + ekranda kalacağı süre (sn).</summary>
    public sealed record Line(string Text, double Seconds);

    public static IReadOnlyList<Line> Lines { get; } =
    [
        new("The bridge is just ahead.", 3.5),
        new("Nora: Stay close to me and keep your voice down.", 4.5),
        new("We do not have much time before the storm hits.", 4.5),
        new("Did you hear that noise from the cellar?", 4),
        new("Take this key. You will need it later.", 4),
        new("Nora: I think someone has been here before us.", 4.5),
        new("Let us find a place to rest for the night.", 4),
        new("Thank you for coming along. It means a lot.", 4.5),
    ];

    /// <summary>İki satır arasındaki boş süre (sn): kararlılaştırıcı önceki satırı kapatsın.</summary>
    public const double GapSeconds = 1.2;

    /// <summary>Okuma sıklığı (ms): gerçek okuyucu gibi aynı metni tekrar tekrar bildirir (kararlılaştırıcı iki okuma ister).</summary>
    public const int ReadIntervalMs = 300;
}

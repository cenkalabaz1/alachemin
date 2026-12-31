using System.Text;

namespace Alachemin.Core.Pipeline;

/// <summary>Konuşmacı adından sabit, koyu zeminde okunaklı bir renk üretir (§5.8). Aynı ad her yerde aynı rengi alır.</summary>
public static class SpeakerPalette
{
    /// <summary>Konuşmacı rengi kapalıyken kullanılan ad rengi.</summary>
    public const string Default = "#7FD4E6";

    public static readonly string[] Colors =
        ["#6EE7C8", "#FFD166", "#8EC5FF", "#FF9AA2", "#C3A6FF", "#9BE564", "#FFB86B", "#7FE3F0"];

    public static string ColorFor(string? speaker)
    {
        var name = speaker?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(name)) return Default;
        // FNV-1a (32 bit): küçük, platformdan bağımsız, her çalışmada aynı sonuç.
        var h = 2166136261u;
        foreach (var b in Encoding.UTF8.GetBytes(name)) h = unchecked((h ^ b) * 16777619u);
        return Colors[(int)(h % (uint)Colors.Length)];
    }
}

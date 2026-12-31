using Alachemin.Core.Pipeline;

namespace Alachemin.Core.Dubbing;

/// <summary>Seslendirilecek metni hazırlar: konuşmacı etiketini atar, sayıları yazıya çevirir, boşu eler.</summary>
public static class SpeechText
{
    /// <summary>Okunacak metin; yalnız noktalama/boşluk ise null (o satır atlanır).</summary>
    public static string? Prepare(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        var (_, body) = TextTools.SplitSpeaker(target.Trim()); // konuşmacı zaten ayrı bilgi; sese "ANYA:" yazılmaz
        body = TurkishNumbers.Convert(body).Trim();
        return body.Any(char.IsLetterOrDigit) ? body : null;
    }
}

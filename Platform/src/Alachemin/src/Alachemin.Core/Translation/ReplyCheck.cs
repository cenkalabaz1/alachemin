using Alachemin.Core.Pipeline;

namespace Alachemin.Core.Translation;

/// <summary>Motor yanıtının makullüğü (spec §6.4): boş ya da kaynağın aynısı dönen yanıt atılır.</summary>
public static class ReplyCheck
{
    public const double EchoSimilarity = 0.90;
    public const int MinWords = 3;

    public static bool IsEmpty(string? reply) => string.IsNullOrWhiteSpace(reply);

    /// <summary>
    /// Yanıt kaynağın çevrilmemiş tekrarı mı? Yalnız en az 3 sözcüklü kaynakta bakılır;
    /// ad/sayı satırlarında (tüm sözcükler büyük harfle başlıyor ya da hiç sözcük yok) bakılmaz.
    /// </summary>
    public static bool IsEcho(string source, string reply)
    {
        var words = source.Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Any(char.IsLetter)).ToArray();
        if (words.Length < MinWords) return false;
        if (words.All(w => char.IsUpper(w.First(char.IsLetter)))) return false;
        return TextTools.Similarity(source, reply) >= EchoSimilarity;
    }
}

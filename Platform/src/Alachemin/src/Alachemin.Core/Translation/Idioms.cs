using System.Text;

namespace Alachemin.Core.Translation;

/// <summary>
/// Oyun diyaloğunda sık geçen kısa kalıplar için elle yazılmış, kesin Türkçe karşılıklar. Satırın TAMAMI
/// bir kalıpsa motora sorulmaz (çevrimdışı model "Catch you round." → "En son görüşürüz" gibi hatalar yapıyor;
/// canlı GTA 6 testinde ölçüldü). Eşleştirme büyük/küçük harf, noktalama ve kesme farklarını yok sayar.
/// Hitap "sen"e göre yazıldı; birden çok kişiye söylenen kalıplar ("you guys") zaten çoğul.
/// </summary>
public static class Idioms
{
    private static readonly Dictionary<string, string> Table = Build(
        // vedalaşma
        ("later", "Görüşürüz."),
        ("later you guys", "Görüşürüz millet."),
        ("see you later", "Sonra görüşürüz."),
        ("see ya later", "Sonra görüşürüz."),
        ("see ya", "Görüşürüz."),
        ("check ya later", "Sonra görüşürüz."),
        ("check you later", "Sonra görüşürüz."),
        ("catch you later", "Sonra görüşürüz."),
        ("catch you round", "Görüşürüz."),
        ("catch you around", "Görüşürüz."),
        ("catch ya later", "Sonra görüşürüz."),
        ("laters", "Görüşürüz."),
        ("peace", "Görüşürüz."),
        ("peace out", "Hadi eyvallah."),
        ("bye", "Hoşça kal."),
        ("bye guys", "Görüşürüz millet."),
        ("bye bye", "Hoşça kal."),
        ("take care", "Kendine iyi bak."),
        ("take it easy", "Kolay gelsin."),
        ("well take it easy", "Neyse, kolay gelsin."),
        ("have a good one", "İyi günler."),
        ("okay you have a good one", "Tamam, iyi günler."),
        ("you have a good one", "İyi günler."),
        ("have a good night", "İyi geceler."),
        ("night", "İyi geceler."),
        ("good night", "İyi geceler."),
        // selamlaşma
        ("hey there", "Selam!"),
        ("hi there", "Selam!"),
        ("whats up", "Naber?"),
        ("hey whats up", "Selam, naber?"),
        ("sup", "Naber?"),
        ("whats good", "Naber?"),
        ("whats happening", "Ne var ne yok?"),
        ("ey whats happenin", "Ne var ne yok?"),
        ("hows it going", "Nasıl gidiyor?"),
        ("how you doing", "Nasılsın?"),
        ("how yall doin", "Nasılsınız millet?"),
        ("hey how yall doin", "Selam, nasılsınız millet?"),
        ("what you up to", "Ne yapıyorsun?"),
        ("ay what you up to", "Hey, ne yapıyorsun?"),
        ("all good", "Her şey yolunda mı?"),
        ("you good", "İyi misin?"),
        ("you okay", "İyi misin?"),
        ("you all doing good", "Hepiniz iyi misiniz?"),
        ("yall good", "İyi misiniz millet?"),
        ("im good", "İyiyim."),
        ("all good im good", "Sorun yok, iyiyim."),
        // tepki
        ("wait", "Dur!"),
        ("wait wait", "Dur, dur!"),
        ("oh no wait", "Ah, hayır, dur!"),
        ("hold on", "Bir dakika."),
        ("hang on", "Bir saniye."),
        ("my bad", "Benim hatam."),
        ("no way", "Olamaz!"),
        ("no shit", "Yok artık!"),
        ("true shit", "Aynen öyle."),
        ("for real", "Cidden mi?"),
        ("for real though", "Cidden ama."),
        ("you already know", "Bilmez misin!"),
        ("you already fuckin know", "Bilmez misin lan!"),
        ("you already fucking know", "Bilmez misin lan!"),
        ("hell yeah", "Aynen be!"),
        ("fuck yeah", "Aynen be!"),
        ("no hell yeah for sure", "Yok, ne demek, kesinlikle!"),
        ("damn", "Vay be."),
        ("shit", "Kahretsin."),
        ("ahh shit", "Ah, kahretsin."),
        ("ah shit", "Ah, kahretsin."),
        ("oh shit", "Hassiktir."),
        ("whatever", "Neyse."),
        ("sure sure", "Tabii, tabii."),
        ("i got you", "Hallederim."),
        ("i got this", "Ben hallederim."),
        ("ive got it", "Ben hallederim."),
        ("lets go", "Hadi gidelim!"),
        ("lets do this", "Hadi yapalım şunu!"),
        ("thank god", "Çok şükür."),
        ("thank fuck", "Çok şükür be."),
        ("just brush it off bro", "Takma kafana kanka.")
    );

    private static Dictionary<string, string> Build(params (string En, string Tr)[] pairs)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (en, tr) in pairs) d[Key(en)] = tr;
        return d;
    }

    /// <summary>Küçük harf, yalnız harf/rakam ve tek boşluk; kesme işareti silinir ("what's" = "whats").</summary>
    public static string Key(string text)
    {
        var sb = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in text.ToLowerInvariant())
        {
            if (c is '\'' or '’' or '‘') continue;
            if (char.IsLetterOrDigit(c)) { sb.Append(c); space = false; }
            else if (!space && sb.Length > 0) { sb.Append(' '); space = true; }
        }
        return sb.ToString().Trim();
    }

    public static bool TryGet(string text, out string turkish) => Table.TryGetValue(Key(text), out turkish!);

    public static int Count => Table.Count;
}

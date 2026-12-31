namespace Alachemin.Core.Settings;

/// <summary>"Günlüğü kopyala": günlük metninin son satırlarını alır ve anahtar benzeri değerleri maskeler (<see cref="SecretMasker"/>).</summary>
public static class LogTail
{
    public const int DefaultLines = 300;

    /// <summary>Metnin son <paramref name="count"/> satırı, her satır maskelenmiş, satır sonu "\n". Boş satırlar atlanmaz; sondaki boş satır yok sayılır.</summary>
    public static string Last(string text, int count = DefaultLines)
    {
        if (string.IsNullOrEmpty(text) || count <= 0) return "";
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var end = lines.Length;
        while (end > 0 && lines[end - 1].Length == 0) end--;
        var start = Math.Max(0, end - count);
        return string.Join('\n', lines[start..end].Select(l => SecretMasker.Mask(l)));
    }

    /// <summary>Eski ve yeni günlük dosyasını art arda getirir (döndürme sonrası az satır kalırsa önceki dosyadan tamamlanır).</summary>
    public static string Last(string older, string newer, int count = DefaultLines)
    {
        var joined = string.IsNullOrEmpty(older) ? newer : older.TrimEnd('\r', '\n') + "\n" + newer;
        return Last(joined, count);
    }
}

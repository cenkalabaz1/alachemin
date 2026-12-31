using Alachemin.Core.Settings;

namespace Alachemin.Core.Dubbing;

/// <summary>Bir konuşmacı için ses seçer (SONRA-PATCH 2 / D3). Saf mantık; ses listesi dışarıdan verilir.</summary>
public static class VoiceChooser
{
    /// <summary>
    /// Sıra: konuşmacı eşlemesi (ses yüklüyse) → otomatik dönüşüm (≥2 Türkçe ses ve konuşmacı varsa) → varsayılan ses →
    /// ilk Türkçe ses. Hiçbiri yoksa null (sistem varsayılanı).
    /// </summary>
    /// <param name="installed">Yüklü ses kimlikleri.</param>
    /// <param name="turkish">Yüklü Türkçe ses kimlikleri (sırası sabit).</param>
    public static string? Choose(DubbingSettings s, string? speaker, IReadOnlyCollection<string> installed, IReadOnlyList<string> turkish)
    {
        var key = DubbingSettings.SpeakerKey(speaker);
        if (key.Length > 0 && s.SpeakerVoices.TryGetValue(key, out var mapped) && installed.Contains(mapped)) return mapped;
        if (key.Length > 0 && s.AutoAlternate && turkish.Count >= 2) return turkish[(int)(StableHash(key) % (uint)turkish.Count)];
        if (s.VoiceId.Length > 0 && installed.Contains(s.VoiceId)) return s.VoiceId;
        return turkish.Count > 0 ? turkish[0] : null;
    }

    /// <summary>Çalıştırmalar arası değişmeyen (string.GetHashCode gibi rastgele olmayan) FNV-1a özeti.</summary>
    public static uint StableHash(string text)
    {
        var h = 2166136261u;
        foreach (var c in text) { h ^= c; h *= 16777619u; }
        return h;
    }
}

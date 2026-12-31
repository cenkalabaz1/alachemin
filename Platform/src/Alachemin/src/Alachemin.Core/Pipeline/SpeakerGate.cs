namespace Alachemin.Core.Pipeline;

/// <summary>Adsız satırlar ne olsun (Ayarlar → Çeviri).</summary>
public enum NamelessLines
{
    /// <summary>Oyun altyazıları çoğunlukla "Ad: …" ise adsız satır atlanır; değilse çevrilir (kendiliğinden öğrenir).</summary>
    Auto,
    /// <summary>Adsız satırlar hep çevrilir.</summary>
    Translate,
    /// <summary>Adsız satırlar hiç çevrilmez (görev ipuçları hariç).</summary>
    Skip,
}

/// <summary>
/// Konuşmacı adı kapısı: altyazıları hep "Ad: metin" olan oyunda (GTA vb.) adsız okunan yazı çoğunlukla altyazı değildir
/// (menü, istatistik paneli, tabela). Son <see cref="Window"/> satırın en az %80'i adlıysa (en az <see cref="MinSamples"/>
/// satır görülmüş olmalı) adsız satır atlanır. Atlanan satırlar da sayılır: oyun adsız altyazıya geçerse oran düşer ve kapı
/// kendiliğinden açılır. Görev ipuçları ("Follow the Mutandis agent") adsız olsa da çevrilir.
/// </summary>
public sealed class SpeakerGate
{
    public const int Window = 20;
    public const int MinSamples = 8;
    public const double NamedRatio = 0.8;

    private readonly Queue<bool> _named = new();
    private readonly object _lock = new();

    /// <summary>Satır çevrilmeli mi? Her çağrı satırı istatistiğe de ekler.</summary>
    public bool Allow(string? speaker, string text, NamelessLines mode)
    {
        var named = !string.IsNullOrWhiteSpace(speaker);
        bool learnedNamed;
        lock (_lock)
        {
            learnedNamed = _named.Count >= MinSamples && _named.Count(n => n) >= NamedRatio * _named.Count;
            _named.Enqueue(named);
            while (_named.Count > Window) _named.Dequeue();
        }
        if (named || mode == NamelessLines.Translate || TextTools.IsObjective(text)) return true;
        return mode == NamelessLines.Auto && !learnedNamed;
    }

    public void Reset() { lock (_lock) _named.Clear(); }
}

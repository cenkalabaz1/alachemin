namespace Alachemin.Core.Models;

// İndirilebilir modellerin kataloğu. Setup'ın yönetici yardımcısı da bunu derler (Alachemin.Kur.csproj): Program Files'a yalnız buradaki ad, boy ve SHA-256 girer.

public enum HashKind
{
    /// <summary>Dosya içeriğinin SHA-256'sı (Hugging Face LFS nesneleri).</summary>
    Sha256,
    /// <summary>Git blob özeti: SHA-1("blob {boyut}\0" + içerik) (küçük, LFS dışı dosyalar).</summary>
    GitBlobSha1,
}

public sealed record ModelFile(string Path, long Size, HashKind Kind, string Hash);

/// <summary>Modelin çalışma biçimi: Marian (ONNX kodlayıcı-çözücü) ya da GGUF (llama.cpp ile çalışan dil modeli).</summary>
public enum ModelEngine { Marian, Gguf }

/// <summary>İndirilebilir model: sabitlenmiş revizyon, dosya listesi, özetler.</summary>
/// <param name="Hint">Kullanıcıya kısa not (hız/bellek).</param>
public sealed record ModelSpec(string Id, string DisplayName, string License, string BaseUrl, IReadOnlyList<ModelFile> Files,
    ModelEngine Engine = ModelEngine.Marian, string Hint = "")
{
    public long TotalBytes => Files.Sum(f => f.Size);

    /// <summary>Uygulamanın tanıdığı tüm çevrimdışı modeller (arayüzdeki liste bu sırayla).</summary>
    public static IReadOnlyList<ModelSpec> All => [OpusMtEnTr, TranslateGemma4B, TranslateGemma12B]; // => : statik başlatma sırasından bağımsız

    public static ModelSpec? Find(string? id) => All.FirstOrDefault(m => m.Id == id);

    /// <summary>Çevrimdışı İngilizce→Türkçe: Helsinki-NLP opus-mt-tc-big-en-tr'nin ONNX (8 bit) dönüşümü.</summary>
    public static ModelSpec OpusMtEnTr { get; } = new(
        "opus-mt-tc-big-en-tr",
        "OPUS-MT İngilizce→Türkçe (8 bit)",
        "CC-BY-4.0 — Helsinki-NLP / OPUS-MT, ONNX dönüşümü onnx-community",
        "https://huggingface.co/onnx-community/opus-mt-tc-big-en-tr/resolve/ce128ea834a090aca240e4e113e7756e06cc78e0/",
        [
            new("config.json", 1099, HashKind.Sha256, "f377425d2cd0b78df07c120c621f1924d3215c46ff4d6e100707054d0a526f8c"),
            new("vocab.json", 1501287, HashKind.Sha256, "01ef522455d2bf22b0716416ee34688cc2b3f5fa257f742665d21b6acc450ac1"),
            new("source.spm", 796953, HashKind.Sha256, "180d3f94ddfee5585d78b702290ded0f4f9bd40f299349c8383b32a579fefad4"),
            new("onnx/encoder_model_quantized.onnx", 135730164, HashKind.Sha256, "58bfc076347346049a52a8d53b1f6e4664af74e9737aded374d7d1f78805f46e"),
            new("onnx/decoder_model_quantized.onnx", 395310868, HashKind.Sha256, "44264bac42bc67e6ef5a9f37b9ef364e1b93277026399ca6d90eb5752ee5164b"),
        ]);

    /// <summary>Google TranslateGemma 4B (Gemma 3 tabanlı çeviri modeli), 4 bit GGUF. Ekran kartıyla hızlı, CPU'da yavaş.</summary>
    public static ModelSpec TranslateGemma4B { get; } = new(
        "translategemma-4b-q4",
        "TranslateGemma 4B (4 bit)",
        "Gemma Kullanım Koşulları (ai.google.dev/gemma/terms) — Google; GGUF dönüşümü 42ailab",
        "https://huggingface.co/42ailab/TranslateGemma-4B-GGUF/resolve/ce9d22e11ea87805470c967012789235714d7cf7/",
        [new("translategemma-4b-it-Q4_K_M.gguf", 2489909312, HashKind.Sha256, "7f7357c14abd9da4eb200b38b05da502cd6e10d7e1d403fbc9f78c19f3209b72")],
        ModelEngine.Gguf,
        "Daha doğal Türkçe, bağlamı anlar. Ekran kartında ~0,3–1 sn, CPU'da birkaç saniye. Ekran kartında ~2,4 GB görüntü belleği + ~1,5 GB RAM; yalnız CPU'da ~3,5 GB RAM.");

    /// <summary>TranslateGemma 12B, 4 bit GGUF. En iyi kalite; 8 GB ekran kartını neredeyse doldurur.</summary>
    public static ModelSpec TranslateGemma12B { get; } = new(
        "translategemma-12b-q4",
        "TranslateGemma 12B (4 bit)",
        "Gemma Kullanım Koşulları (ai.google.dev/gemma/terms) — Google; GGUF dönüşümü mradermacher/anilb",
        "https://huggingface.co/anilb/translategemma-gguf/resolve/b4a4747a01c36cadf60238985cd31dc6ea66b760/",
        [new("translategemma-12b-it.Q4_K_M.gguf", 7300794112, HashKind.Sha256, "b7aac4b4be7ab0c49b6556c29c4467e74313df7f1e95d9f9676bb2adf0afa528")],
        ModelEngine.Gguf,
        "En iyi kalite, en yavaş. 8 GB ekran kartı gerekir; oyunla birlikte takılabilir. ~8 GB disk.");
}

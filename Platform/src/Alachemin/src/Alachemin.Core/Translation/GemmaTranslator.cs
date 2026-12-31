using System.Text;
using LLama;
using LLama.Common;
using LLama.Native;
using LLama.Sampling;

namespace Alachemin.Core.Translation;

/// <summary>
/// İnternetsiz çeviri: Google TranslateGemma (GGUF), llama.cpp (LLamaSharp) ile bu bilgisayarda.
/// Ekran kartı varsa (Vulkan) katmanların hepsi ona yüklenir; yoksa CPU'da çalışır.
/// İstem, modelin kendi sohbet şablonunun ürettiği metindir (TranslateGemma model kartı / GGUF şablonu):
/// model yalnız bu biçimle eğitildi, serbest talimat vermek kaliteyi düşürür.
/// Bağlam (önceki satırlar) ve sözlük modele verilmez; sözlük çıktıya sonradan uygulanır.
/// </summary>
public sealed class GemmaTranslator : ITranslator, IDisposable
{
    private readonly string _modelPath;
    private readonly string _name;
    private readonly int _gpuLayers;
    private readonly int _threads;
    private readonly Lock _loadLock = new();
    private readonly EngineGate _gate = new();
    private LLamaWeights? _weights;
    private ModelParams? _params;

    private readonly Func<bool> _informal;

    /// <param name="gpuLayers">Ekran kartına yüklenecek katman sayısı; 0 = yalnız CPU, 999 = hepsi.</param>
    /// <param name="informal">Hitap "sen" mi (oyun diyaloğu); null ise modelin kendi tercihi (çoğunlukla "siz").</param>
    /// <param name="threads">CPU iş parçacığı sayısı (1–8); 0 = kütüphane varsayılanı.</param>
    public GemmaTranslator(string modelPath, string name, Func<bool>? informal = null, int gpuLayers = 999, int threads = 0)
    {
        _threads = threads;
        _modelPath = modelPath;
        _name = name;
        _informal = informal ?? (() => false);
        _gpuLayers = gpuLayers;
    }

    public string Name => "offline:" + _name + (_informal() ? ":sen" : "");

    /// <summary>"Sen" hitabı için şablona eklenen tek cümle (şablonun geri kalanı modelin kendi metni).</summary>
    public const string InformalHint =
        "When the text addresses someone, use the informal \"sen\" form instead of \"siz\".\n";

    /// <summary>
    /// Önceki satırlar (en çok 2), yalnız bağlam olarak: zamir, hitap ve terim tutarlılığı için. Çevrilecek
    /// metnin içinde zaten geçen satır (cümle birleştirmede) tekrar verilmez.
    /// </summary>
    public static IReadOnlyList<string> ContextOf(TranslationRequest request) =>
        request.Context
            .Select(c => c.Source.Trim())
            .Where(s => s.Length > 0 && !request.Text.Contains(s, StringComparison.OrdinalIgnoreCase))
            .TakeLast(2)
            .ToList();

    private static string ContextHint(IReadOnlyList<string>? context) =>
        context is { Count: > 0 }
            ? "For context only, the previous lines of this dialogue were (do not translate them): " +
              string.Join(" ", context.Select(c => "\"" + c.Replace("\"", "'") + "\"")) + "\n"
            : "";

    /// <summary>Modelin şablonundaki istem (İngilizce → Türkçe). Metin kırpılır; şablon da böyle yapar.</summary>
    public static string BuildPrompt(string text, bool informal = false, IReadOnlyList<string>? context = null) =>
        "<start_of_turn>user\n" +
        "You are a professional English (en) to Turkish (tr) translator. Your goal is to accurately convey the meaning and " +
        "nuances of the original English text while adhering to Turkish grammar, vocabulary, and cultural sensitivities.\n" +
        (informal ? InformalHint : "") +
        ContextHint(context) +
        "Produce only the Turkish translation, without any additional explanations or commentary. " +
        "Please translate the following English text into Turkish:\n\n\n" +
        text.Trim() + "<end_of_turn>\n<start_of_turn>model\n";

    private (LLamaWeights, ModelParams) Load()
    {
        lock (_loadLock)
        {
            if (_weights is not null) return (_weights, _params!);
            ConfigureNative();
            var p = new ModelParams(_modelPath)
            {
                ContextSize = 1024,
                GpuLayerCount = _gpuLayers,
                // İstem tek seferde çözülür; bağlam ipucuyla 512'yi aşabiliyordu ("more tokens than configured batch size").
                BatchSize = 1024,
                Threads = _threads > 0 ? _threads : null,
                BatchThreads = _threads > 0 ? _threads : null,
            };
            _weights = LLamaWeights.LoadFromFile(p);
            _params = p;
            return (_weights, p);
        }
    }

    private static bool _nativeConfigured;

    /// <summary>Yerel kütüphane seçimi (ilk yüklemeden önce, bir kez): ekran kartı (Vulkan) varsa o, yoksa CPU.</summary>
    private static void ConfigureNative()
    {
        if (_nativeConfigured) return;
        _nativeConfigured = true;
        LLama.Native.NativeLibraryConfig.All.WithVulkan(true).WithAutoFallback(true);
    }

    private LLamaContext? _context;

    public async Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct)
    {
        if (!File.Exists(_modelPath)) throw new TranslationException("Çevrimdışı model indirilmedi (Çeviri sayfası → Çevrimdışı model → İndir).");
        return await _gate.RunAsync(token => RunAsync(request, token), ct).ConfigureAwait(false);
    }

    private async Task<string> RunAsync(TranslationRequest request, CancellationToken ct)
    {
        try
        {
            var (weights, p) = await Task.Run(Load, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            // Bağlam bir kez kurulur, her çeviride yalnız belleği temizlenir (her seferinde kurmak ~0,8 sn sürüyordu).
            _context ??= weights.CreateContext(p);
            return await Generate(_context, BuildPrompt(request.Text, _informal(), ContextOf(request)), ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException and not TranslationException)
        {
            throw new TranslationException("TranslateGemma çalıştırılamadı: " + e.Message, e);
        }
    }

    /// <summary>Açgözlü üretim (model kartı: do_sample=False), en çok 256 belirteç; durdurma belirtecinde biter.</summary>
    private static async Task<string> Generate(LLamaContext ctx, string prompt, CancellationToken ct)
    {
        ctx.NativeHandle.MemoryClear();
        var tokens = ctx.Tokenize(prompt, true, true);
        if (tokens.Length >= ctx.ContextSize - 64) throw new TranslationException("Satır çok uzun.");
        var batch = new LLamaBatch();
        for (var i = 0; i < tokens.Length; i++) batch.Add(tokens[i], i, LLamaSeqId.Zero, i == tokens.Length - 1);
        var pos = tokens.Length;
        using var sampler = new DefaultSamplingPipeline { Temperature = 0 };
        var decoder = new StreamingTokenDecoder(ctx);
        var sb = new StringBuilder();
        for (var step = 0; step < 256; step++)
        {
            ct.ThrowIfCancellationRequested();
            var result = await ctx.DecodeAsync(batch, ct).ConfigureAwait(false);
            if (result != DecodeResult.Ok) throw new TranslationException("TranslateGemma çözümleme hatası: " + result);
            var token = sampler.Sample(ctx.NativeHandle, batch.TokenCount - 1);
            if (token.IsEndOfGeneration(ctx.Vocab)) break;
            decoder.Add(token);
            sb.Append(decoder.Read());
            if (sb.ToString().Contains("<end_of_turn>", StringComparison.Ordinal)) break;
            batch.Clear();
            batch.Add(token, pos++, LLamaSeqId.Zero, true);
        }
        return Clean(sb.ToString());
    }

    /// <summary>Durdurma belirtecini ve olası boşlukları temizler.</summary>
    public static string Clean(string output)
    {
        var i = output.IndexOf("<end_of_turn>", StringComparison.Ordinal);
        if (i >= 0) output = output[..i];
        return output.Replace("<eos>", "").Trim();
    }

    public void Dispose() => _gate.Close(() =>
    {
        _context?.Dispose();
        _weights?.Dispose();
    });
}

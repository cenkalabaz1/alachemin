using System.Text;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Microsoft.ML.Tokenizers;

namespace Alachemin.Core.Translation;

/// <summary>
/// İnternetsiz çeviri: Marian (OPUS-MT) kodlayıcı-çözücü modeli, ONNX Runtime ile CPU'da, açgözlü çözümleme.
/// Model bağlam ve sözlük almaz (sözlük çıktıya sonradan <see cref="Glossary.Enforce"/> ile uygulanır).
/// Oturumlar ilk çeviride yüklenir (birkaç saniye) ve uygulama boyunca tutulur.
/// </summary>
public sealed class OfflineTranslator : ITranslator, IDisposable
{
    private const int MaxSourceTokens = 256;
    private readonly string _folder;
    private readonly Lock _loadLock = new();
    private readonly EngineGate _gate = new();
    private Loaded? _model;

    private sealed record Loaded(InferenceSession Encoder, InferenceSession Decoder, SentencePieceTokenizer Spm,
        Dictionary<string, int> Vocab, string[] Pieces, int Eos, int Pad, int Unk) : IDisposable
    {
        public void Dispose() { Encoder.Dispose(); Decoder.Dispose(); }
    }

    private readonly int _threads;

    /// <param name="threads">CPU iş parçacığı sayısı (1–8); 0 = eski otomatik seçim (çekirdek/2, en çok 4).</param>
    public OfflineTranslator(string modelFolder, int threads = 0)
    {
        _folder = modelFolder;
        _threads = threads;
    }

    public string Name => "offline:opus-mt-en-tr";

    private Loaded Load()
    {
        lock (_loadLock)
        {
            if (_model is not null) return _model;
            var options = new SessionOptions
            {
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                IntraOpNumThreads = _threads > 0 ? _threads : Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
            };
            var encoder = new InferenceSession(Path.Combine(_folder, "onnx", "encoder_model_quantized.onnx"), options);
            var decoder = new InferenceSession(Path.Combine(_folder, "onnx", "decoder_model_quantized.onnx"), options);
            using var spmStream = File.OpenRead(Path.Combine(_folder, "source.spm"));
            var spm = SentencePieceTokenizer.Create(spmStream, false, false);
            var vocab = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(Path.Combine(_folder, "vocab.json")))
                        ?? throw new TranslationException("Çevrimdışı model: vocab.json okunamadı.");
            var pieces = new string[vocab.Values.Max() + 1];
            foreach (var (piece, id) in vocab) pieces[id] = piece;
            _model = new Loaded(encoder, decoder, spm, vocab, pieces,
                vocab.GetValueOrDefault("</s>", 0), vocab.GetValueOrDefault("<pad>", 0), vocab.GetValueOrDefault("<unk>", 1));
            return _model;
        }
    }

    public async Task<string> TranslateAsync(TranslationRequest request, CancellationToken ct)
    {
        if (!Directory.Exists(_folder)) throw new TranslationException("Çevrimdışı model indirilmedi (Çeviri sayfası → İndir).");
        try
        {
            return await _gate.RunAsync(token => Task.Run(() => Translate(request.Text, token), token), ct).ConfigureAwait(false);
        }
        catch (OnnxRuntimeException e)
        {
            throw new TranslationException("Çevrimdışı model çalıştırılamadı: " + e.Message, e);
        }
    }

    /// <summary>Kodlama → açgözlü çözümleme. Önbellek olmadan her adımda çözücü baştan çalışır; altyazı kısa olduğu için yeterli.</summary>
    private string Translate(string text, CancellationToken ct)
    {
        var m = Load();
        var tokens = m.Spm.EncodeToTokens(text, out _, addBeginningOfSentence: false, addEndOfSentence: false);
        var ids = tokens.Select(t => m.Vocab.TryGetValue(t.Value, out var id) ? id : m.Unk).Take(MaxSourceTokens - 1).ToList();
        ids.Add(m.Eos);

        var srcLen = ids.Count;
        var inputIds = new DenseTensor<long>(ids.Select(i => (long)i).ToArray(), [1, srcLen]);
        var mask = new DenseTensor<long>(Enumerable.Repeat(1L, srcLen).ToArray(), [1, srcLen]);

        using var encoded = m.Encoder.Run([
            NamedOnnxValue.CreateFromTensor("input_ids", inputIds),
            NamedOnnxValue.CreateFromTensor("attention_mask", mask),
        ]);
        var hidden = encoded.First().AsTensor<float>().ToDenseTensor();

        var output = new List<long> { m.Pad }; // Marian çözücü başlangıç belirteci = pad
        var maxNew = Math.Min(2 * srcLen + 10, 200);
        for (var step = 0; step < maxNew; step++)
        {
            ct.ThrowIfCancellationRequested();
            var decIds = new DenseTensor<long>(output.ToArray(), [1, output.Count]);
            using var result = m.Decoder.Run([
                NamedOnnxValue.CreateFromTensor("input_ids", decIds),
                NamedOnnxValue.CreateFromTensor("encoder_hidden_states", hidden),
                NamedOnnxValue.CreateFromTensor("encoder_attention_mask", mask),
            ]);
            var logits = result.First(r => r.Name == "logits").AsTensor<float>();
            var scores = (logits as DenseTensor<float> ?? logits.ToDenseTensor()).Buffer.Span;
            var vocabSize = logits.Dimensions[2];
            var last = output.Count - 1;
            var best = Best(scores.Slice(last * vocabSize, vocabSize), m.Pad);
            if (best == m.Eos || best < 0) break;
            output.Add(best);
        }

        var sb = new StringBuilder();
        foreach (var id in output.Skip(1))
        {
            if (id == m.Unk || id >= m.Pieces.Length || m.Pieces[id] is null) continue;
            sb.Append(m.Pieces[id]);
        }
        return sb.ToString().Replace('▁', ' ').Trim();
    }

    /// <summary>En yüksek puanlı belirteç. Düz dizide aranır: tensör dizinleyicisi sözlükteki her sözcük için bellek ayırıyordu.</summary>
    public static int Best(ReadOnlySpan<float> scores, int banned)
    {
        var best = -1;
        var bestScore = float.NegativeInfinity;
        for (var v = 0; v < scores.Length; v++)
            if (scores[v] > bestScore && v != banned) { bestScore = scores[v]; best = v; }
        return best;
    }

    public void Dispose() => _gate.Close(() => _model?.Dispose());
}

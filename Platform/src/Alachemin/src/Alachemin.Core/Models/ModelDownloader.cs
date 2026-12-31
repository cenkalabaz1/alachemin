using System.Security.Cryptography;
using System.Text;

namespace Alachemin.Core.Models;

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
            new("config.json", 1099, HashKind.GitBlobSha1, "2ef3b36218298f92c79638dfe1b233a99e5a0549"),
            new("vocab.json", 1501287, HashKind.GitBlobSha1, "0dc21962e176abd434d8e6eeb05a971259bbf8b2"),
            new("source.spm", 796953, HashKind.GitBlobSha1, "e7c412d4af757b1c4f3c92d45c271c5e95a6a890"),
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

/// <param name="Done">İndirilen toplam bayt.</param>
public sealed record DownloadProgress(long Done, long Total, string File);

/// <summary>
/// Modeli sabit adresinden indirir ve her dosyayı özetiyle doğrular. Yarım dosya hedef klasörde ".part" olarak
/// tutulur (%TEMP% kullanılmaz); bağlantı koparsa kalır ve sonraki indirme oradan sürer, durdurulan ya da doğrulanmayan silinir. Tüm dosyalar doğrulanınca "ready" işareti yazılır.
/// </summary>
public sealed class ModelDownloader(HttpClient http, TimeSpan? stall = null)
{
    /// <summary>Bu kadar süre hiç veri gelmezse bağlantı kopmuş sayılır (HttpClient süresi sonsuz; yoksa indirme sonsuza dek asılı kalır).</summary>
    private readonly TimeSpan _stall = stall ?? TimeSpan.FromSeconds(60);

    private const string ReadyMarker = ".ready";
    private const int DiskFull = unchecked((int)0x80070070); // ERROR_DISK_FULL: yarım dosya diski dolu bırakmasın

    public static bool IsInstalled(string folder) => File.Exists(System.IO.Path.Combine(folder, ReadyMarker));

    /// <summary>İşaret var ve dosyalar tam boyda mı (sonradan silinen ya da kısalan dosya kurulu sayılmaz, yeniden indirilebilir).</summary>
    public static bool IsInstalled(string folder, ModelSpec spec) => IsInstalled(folder) && spec.Files.All(f =>
        new FileInfo(System.IO.Path.Combine(folder, f.Path)) is { Exists: true } info && info.Length == f.Size);

    /// <summary>Önceki denemeden diskte duran bayt (boş yer hesabı için).</summary>
    public static long BytesOnDisk(string folder, ModelSpec spec) => spec.Files.Sum(f =>
        new[] { f.Path, f.Path + ".part" }.Select(p => new FileInfo(System.IO.Path.Combine(folder, p))).Sum(i => i.Exists ? i.Length : 0));

    public async Task DownloadAsync(ModelSpec spec, string folder, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        var marker = System.IO.Path.Combine(folder, ReadyMarker);
        if (File.Exists(marker)) File.Delete(marker);

        long done = 0;
        foreach (var file in spec.Files)
        {
            var target = System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, file.Path));
            if (!target.StartsWith(System.IO.Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Geçersiz model dosya yolu.");
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);

            if (File.Exists(target) && new FileInfo(target).Length == file.Size && await VerifyAsync(target, file, ct))
            {
                done += file.Size;
                progress?.Report(new DownloadProgress(done, spec.TotalBytes, file.Path));
                continue;
            }

            var part = target + ".part";
            var have = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (have >= file.Size) have = 0;
            using var alive = CancellationTokenSource.CreateLinkedTokenSource(ct);
            try
            {
                alive.CancelAfter(_stall);
                using var request = new HttpRequestMessage(HttpMethod.Get, spec.BaseUrl + file.Path);
                if (have > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
                using (var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, alive.Token))
                {
                    response.EnsureSuccessStatusCode();
                    if (response.StatusCode != System.Net.HttpStatusCode.PartialContent || response.Content.Headers.ContentRange?.From != have) have = 0;
                    await using var input = await response.Content.ReadAsStreamAsync(alive.Token);
                    await using var output = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
                    var buffer = new byte[1 << 16];
                    var fileDone = have;
                    var lastReport = 0L;
                    int n;
                    while ((n = await input.ReadAsync(buffer, alive.Token)) > 0)
                    {
                        alive.CancelAfter(_stall);
                        fileDone += n;
                        if (fileDone > file.Size) throw new InvalidOperationException($"{file.Path} beklenenden büyük; indirme durduruldu.");
                        await output.WriteAsync(buffer.AsMemory(0, n), ct);
                        if (fileDone - lastReport > 1 << 20) { lastReport = fileDone; progress?.Report(new DownloadProgress(done + fileDone, spec.TotalBytes, file.Path)); }
                    }
                }
                alive.CancelAfter(Timeout.InfiniteTimeSpan);
                if (new FileInfo(part).Length < file.Size) throw new IOException($"{file.Path} yarım geldi; bağlantı koptu.");
                if ( !await VerifyAsync(part, file, ct))
                    throw new InvalidOperationException($"{file.Path} doğrulanamadı (özet uyuşmuyor). Dosya silindi; tekrar dene.");
                File.Move(part, target, overwrite: true);
            }
            catch (Exception e)
            {
                if (e is OperationCanceledException && !ct.IsCancellationRequested)
                    throw new IOException($"{_stall.TotalSeconds:0} sn veri gelmedi, bağlantı koptu. Yeniden İndir'e basınca kaldığı yerden sürer.", e);
                // Bağlantı hatasında yarım dosya kalır (GB'lar baştan inmesin); bütünlüğü sondaki özet denetler.
                if ((e is not (HttpRequestException or IOException) || e.HResult == DiskFull) && File.Exists(part)) File.Delete(part);
                throw;
            }
            done += file.Size;
            progress?.Report(new DownloadProgress(done, spec.TotalBytes, file.Path));
        }
        await File.WriteAllTextAsync(marker, spec.Id, ct);
    }

    public static async Task<bool> VerifyAsync(string path, ModelFile file, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        byte[] hash;
        if (file.Kind == HashKind.Sha256)
        {
            hash = await SHA256.HashDataAsync(stream, ct);
        }
        else
        {
            using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
            sha1.AppendData(Encoding.ASCII.GetBytes($"blob {stream.Length}\0"));
            var buffer = new byte[1 << 16];
            int n;
            while ((n = await stream.ReadAsync(buffer, ct)) > 0) sha1.AppendData(buffer, 0, n);
            hash = sha1.GetHashAndReset();
        }
        return Convert.ToHexString(hash).Equals(file.Hash, StringComparison.OrdinalIgnoreCase);
    }
}

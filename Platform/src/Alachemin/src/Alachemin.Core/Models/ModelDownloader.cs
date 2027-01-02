using System.Security.Cryptography;
using System.Text;

namespace Alachemin.Core.Models;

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

    /// <summary>Dosya yerinde ve tam boyda. Doğrulanmamış dosya bu adı hiç almaz (".part", setup'ta ".yeni").</summary>
    public static bool Has(string folder, ModelFile f) => new FileInfo(System.IO.Path.Combine(folder, f.Path)) is { Exists: true } i && i.Length == f.Size;

    /// <param name="skip">İndirilmeyecek dosyalar (zaten kurulu olanlar).</param>
    public async Task DownloadAsync(ModelSpec spec, string folder, IProgress<DownloadProgress>? progress, CancellationToken ct, Func<ModelFile, bool>? skip = null)
    {
        Directory.CreateDirectory(folder);
        var marker = System.IO.Path.Combine(folder, ReadyMarker);
        if (File.Exists(marker)) File.Delete(marker);

        long done = 0;
        foreach (var file in spec.Files)
        {
            if (skip?.Invoke(file) == true) { done += file.Size; continue; }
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

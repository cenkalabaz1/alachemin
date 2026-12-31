using System.Net;
using System.Security.Cryptography;

namespace Alachemin.Core.Update;

/// <summary>Güncelleme yapılamadı (Türkçe ileti).</summary>
public sealed class UpdateException(string message) : InvalidOperationException(message);

/// <summary>
/// Güncelleme hesap sunucusundan gelir: sunucuya sorar, imzası doğru ve kurulu olandan yeni sürümü kabul eder, setup'ı indirip özetini denetler.
/// Sunucuya giriş gerekmez. Açık anahtar derlemeye gömülüdür; yoksa güncelleme kapalıdır ve sunucuya sorulmaz.
/// </summary>
public sealed class Updater : IDisposable
{
    private readonly HttpClient _http;
    private readonly Func<Uri> _server;
    private readonly ECDsa? _key;
    private readonly Version _current;
    private readonly string _folder;

    public Updater(HttpClient http, Func<Uri> server, string? publicKey, string current, string folder)
    {
        (_http, _server, _key, _folder) = (http, server, UpdatePackage.ReadKey(publicKey), folder);
        _current = UpdatePackage.ParseVersion(current) ?? new Version(0, 0, 0);
    }

    public bool Enabled => _key is not null;
    public UpdatePackage? Offered { get; private set; }
    /// <summary>İnmiş ve denetlenmiş setup'ın sürümü.</summary>
    public UpdatePackage? Ready { get; private set; }
    /// <summary>Sunucu bu süre hiç veri yollamazsa indirme kesilir.</summary>
    public TimeSpan Stall { get; init; } = TimeSpan.FromSeconds(60);
    private string PathOf(UpdatePackage p) => Path.Combine(_folder, p.File);

    /// <summary>Yeni sürüm varsa döner. Paket yoksa ya da kurulu olandan yeni değilse null.</summary>
    public async Task<UpdatePackage?> CheckAsync(CancellationToken ct = default)
    {
        if (_key is null) throw new UpdateException("Bu sürümde güncelleme kapalı (imza anahtarı yok).");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            using var r = await _http.GetAsync(new Uri(_server(), "latest/download/pc.json"), HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (r.StatusCode == HttpStatusCode.NotFound) return Offered = null;
            if (r.StatusCode != HttpStatusCode.OK) throw new UpdateException($"GitHub yanıt vermedi ({(int)r.StatusCode}).");
            await using var body = await r.Content.ReadAsStreamAsync(limit.Token);
            var buffer = new byte[UpdatePackage.MaxInfoBytes + 1];
            var n = await body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, limit.Token);
            var p = UpdatePackage.Read(buffer.AsMemory(0, n), _key);
            if (p is null) { Offered = null; throw new UpdateException("Yayındaki paketin imzası doğrulanamadı; alınmadı."); }
            // Eski sürüm, imzası doğru da olsa alınmaz.
            return Offered = p.Version > _current ? p : null;
        }
        catch (Exception e) when (e is HttpRequestException or IOException || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new UpdateException("GitHub'a ulaşılamadı. İnternet bağlantını denetle.");
        }
    }

    /// <summary>Önerilen setup'ı indirir ve denetler; boyu ya da özeti tutmayan dosya silinir. İlerleme 0..1.</summary>
    public async Task DownloadAsync(IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var p = Offered ?? throw new UpdateException("Önce güncellemeleri denetle.");
        Ready = null;
        var part = PathOf(p) + ".yarim";
        try
        {
            Clean();
            Directory.CreateDirectory(_folder);
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wait.CancelAfter(Stall);
            using (var r = await _http.GetAsync(new Uri(_server(), $"download/v{p.Version.ToString(3)}/{p.File}"), HttpCompletionOption.ResponseHeadersRead, wait.Token))
            {
                if (r.StatusCode != HttpStatusCode.OK) throw new UpdateException(r.StatusCode == HttpStatusCode.NotFound ? "Paket yayından kaldırılmış." : $"GitHub paketi vermedi ({(int)r.StatusCode}).");
                wait.CancelAfter(Timeout.InfiniteTimeSpan); // yanıt başladı; bundan sonra her okuma ayrı sınırlanır
                await using var source = await r.Content.ReadAsStreamAsync(ct);
                await using var target = File.Create(part);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[1 << 17];
                long done = 0;
                while (true)
                {
                    int n;
                    using (var stall = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        stall.CancelAfter(Stall);
                        try { n = await source.ReadAsync(buffer, stall.Token); }
                        catch (IOException e) { throw new HttpRequestException("Bağlantı koptu", e); } // disk hatası sanılmasın
                    }
                    if (n == 0) break;
                    done += n;
                    if (done > p.Size) break;
                    hash.AppendData(buffer, 0, n);
                    await target.WriteAsync(buffer.AsMemory(0, n), ct);
                    progress?.Report((double)done / p.Size);
                }
                if (done != p.Size) throw new UpdateException("Paket yarım indi ya da boyu tutmuyor; kurulmadı.");
                if (Convert.ToHexStringLower(hash.GetHashAndReset()) != p.Sha256) throw new UpdateException("İnen paket bozuk; kurulmadı.");
            }
            File.Move(part, PathOf(p), overwrite: true);
            Ready = p;
        }
        catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !ct.IsCancellationRequested) { throw new UpdateException("İndirme yarıda kesildi. Yeniden dene."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UpdateException("Paket bu bilgisayara yazılamadı: " + e.Message); }
        finally { try { File.Delete(part); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>Setup'ı başlatır. Özet yeniden denetlenir ve başlayana kadar dosya açık tutulur: arada değiştirilemez.</summary>
    public void Launch(Action<string> start)
    {
        var p = Ready ?? throw new UpdateException("Önce güncellemeyi indir.");
        FileStream? f = null;
        try { f = new FileStream(PathOf(p), FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UpdateException("İnen paketi şu an başka bir program kullanıyor (virüs taraması olabilir). Biraz sonra yeniden dene."); }
        using (f)
            if (f is not null && f.Length == p.Size && Convert.ToHexStringLower(SHA256.HashData(f)) == p.Sha256) { start(PathOf(p)); return; }
        Ready = null;
        Clean();
        throw new UpdateException("İnen paket değişmiş; kurulmadı. Yeniden indir.");
    }

    /// <summary>İnmiş setup'ları siler; kullanımda olan kalır.</summary>
    public void Clean()
    {
        if (!Directory.Exists(_folder)) return;
        foreach (var file in Directory.GetFiles(_folder, "Alachemin-Kur-*"))
            try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose() => _key?.Dispose();
}

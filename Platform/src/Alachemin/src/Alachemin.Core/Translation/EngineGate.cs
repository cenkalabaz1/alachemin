namespace Alachemin.Core.Translation;

/// <summary>
/// Yerel model motorunun kapısı: aynı anda tek çeviri çalışır ve motor kapanırken süren iş önce durdurulur.
/// Model belleği ancak iş bittikten sonra bırakılır; kullanımdayken bırakmak yerel kütüphanede uygulamayı çökertiyor,
/// yükleme sürerken bırakmak da sonradan yüklenen modeli bellekte sahipsiz bırakıyordu.
/// </summary>
public sealed class EngineGate
{
    private static readonly TimeSpan CloseWait = TimeSpan.FromSeconds(2);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _closing = new();
    private int _closed;

    public async Task<string> RunAsync(Func<CancellationToken, Task<string>> work, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _closing.Token);
        try
        {
            await _gate.WaitAsync(linked.Token).ConfigureAwait(false);
            try { return await work(linked.Token).ConfigureAwait(false); }
            finally { _gate.Release(); }
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new TranslationException("Çevrimdışı motor yenileniyor; sonraki satır yeni motorla çevrilecek.");
        }
    }

    /// <summary>Süren işi durdurur ve belleği bıraktırır. İş kısa sürede durmazsa (model yükleniyor) bırakma arka planda yapılır.</summary>
    public void Close(Action free)
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1) return;
        _closing.Cancel();
        // Kapı bir daha açılmaz: kapanan motor yeniden kullanılamaz.
        if (_gate.Wait(CloseWait)) free();
        else _ = Task.Run(async () => { await _gate.WaitAsync().ConfigureAwait(false); free(); });
    }
}

using Alachemin.Core.Pipeline;

namespace Alachemin.App;

/// <summary>
/// Deneme modu zamanlayıcısı: <see cref="DemoScript"/> satırlarını, gerçek okuyucu gibi aynı metni düzenli aralıkla
/// bildirerek oturuma verir; satırlar arasında boş okuma gelir. Son satırdan sonra kısa bir süre bekleyip bitirir.
/// </summary>
public sealed class DemoRunner(SubtitleSession session)
{
    private CancellationTokenSource? _cts;

    /// <param name="finished">Senaryo sonuna kadar çalıştıysa (iptal edilmediyse) bir kez çağrılır.</param>
    public void Start(Action finished)
    {
        Cancel();
        var cts = _cts = new CancellationTokenSource();
        _ = Task.Run(() => RunAsync(finished, cts.Token));
    }

    public void Cancel()
    {
        _cts?.Cancel();
        _cts = null;
    }

    private async Task RunAsync(Action finished, CancellationToken ct)
    {
        try
        {
            await Task.Delay(500, ct); // çıkışlar ilk satırdan önce hazır olsun
            foreach (var line in DemoScript.Lines)
            {
                await Feed(line.Text, line.Seconds, ct);
                await Feed("", DemoScript.GapSeconds, ct);
            }
            await Task.Delay(1500, ct); // son çeviri okunabilsin
            finished();
        }
        catch (OperationCanceledException) { /* kullanıcı durdurdu */ }
        catch (Exception e)
        {
            Log.Warn("Deneme modu hatayla bitti: " + e.Message);
            finished(); // yoksa deneme "çalışıyor" görünüp sessizce dururdu
        }
    }

    private async Task Feed(string text, double seconds, CancellationToken ct)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        var first = true;
        do
        {
            var paused = session.Paused;
            if (!paused) { session.FeedDemo(text, first); first = false; }
            await Task.Delay(DemoScript.ReadIntervalMs, ct);
            if (paused) until = until.AddMilliseconds(DemoScript.ReadIntervalMs); // duraklatılınca senaryo da durur
        } while (DateTime.UtcNow < until);
    }
}

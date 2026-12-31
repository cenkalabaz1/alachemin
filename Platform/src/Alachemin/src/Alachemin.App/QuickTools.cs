using System.Windows;
using System.Windows.Threading;
using Alachemin.Core.Geometry;
using Alachemin.Core.Pipeline;
using Alachemin.Core.Reading;
using Alachemin.Core.Settings;
using Alachemin.Core.Translation;
using Alachemin.Windows.Overlay;
using Frame = Alachemin.Core.Capture.Frame;

namespace Alachemin.App;

/// <summary>
/// Tek seferlik çeviri araçları ve ek alanlar (WP-H): "Ekranı çevir" (tüm kareyi oku, bloklara ayır, her bloğu yerinde çevir),
/// "Alan seçip çevir" (kareyi dondur, sürükle, çevir), "Ek alan N'i çevir" ve sürekli ek alan kutuları.
/// Hepsi UI iş parçacığından (kısayol/köprü) başlar; ağır işler arka planda, pencereler UI iş parçacığında açılır.
/// </summary>
public sealed class QuickTools(AppServices services)
{
    private static readonly TimeSpan ScreenLife = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ResultLife = TimeSpan.FromSeconds(10);
    private const int MaxBlocks = 40;

    private BoxesOverlay? _cover;
    private FreezeSelectWindow? _select;
    private BoxesOverlay? _result;
    private DispatcherTimer? _coverTimer, _resultTimer;
    private readonly Dictionary<int, BoxesOverlay> _regionBoxes = [];
    private readonly Dictionary<int, DispatcherTimer> _regionTimers = [];
    private ExtraRegionRunner? _runner;
    private bool _busy, _lastOpen;

    /// <summary>Ekranda kapatılabilir bir pencere (tam ekran çevirisi, alan seçimi, sonuç kutusu) açık mı. Esc'in geçici kısayolu buna göre kurulur.</summary>
    public bool AnyOpen => _cover is not null || _select is not null || _result is not null;

    public event Action<bool>? OpenChanged;

    private void SetOpen()
    {
        if (_lastOpen == AnyOpen) return;
        _lastOpen = AnyOpen;
        OpenChanged?.Invoke(_lastOpen);
    }

    /// <summary>Açık tek seferlik pencereleri kapatır (aynı kısayola ikinci basış, Esc).</summary>
    public void Dismiss()
    {
        CloseCover();
        CloseResult();
        _select?.Close();
        _select = null;
        SetOpen();
    }

    // --- Sürekli ek alanlar ---

    /// <summary>Oturum açıldı: sürekli ek alanlar ana okumadan bağımsız izlenmeye başlar.</summary>
    public void StartRegions()
    {
        _runner ??= new ExtraRegionRunner(services.Capture, services.Ocr, () => services.Settings.ExtraRegions,
            async text => (await services.Translation.TranslateOnceAsync(text, null, CancellationToken.None)).Text,
            (i, r, text) => ShowRegion(i, r, text, 0));
        _runner.Start();
    }

    public void StopRegions()
    {
        _runner?.Stop();
        Application.Current?.Dispatcher.InvokeAsync(() => { foreach (var i in _regionBoxes.Keys.ToList()) HideRegion(i); });
    }

    /// <summary>Ek alanın çevirisini alanın üstünde küçük koyu kutuda gösterir (text boş = kutuyu kaldır). Herhangi bir iş parçacığından.</summary>
    private void ShowRegion(int index, ExtraRegion region, string? text, int autoHideSeconds)
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(text)) { HideRegion(index); return; }
            if (!TryWindow(out var win)) return;
            var px = region.Area.ToPixels(win.Width, win.Height);
            var screen = new PixelRect(win.X + px.X, win.Y + px.Y, px.Width, px.Height);
            if (!_regionBoxes.TryGetValue(index, out var box)) _regionBoxes[index] = box = new BoxesOverlay(false);
            box.Present(screen, [new BoxesOverlay.Item(new PixelRect(0, 0, px.Width, px.Height), text)]);
            if (_regionTimers.Remove(index, out var old)) old.Stop();
            if (autoHideSeconds > 0)
            {
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(autoHideSeconds) };
                timer.Tick += (_, _) => HideRegion(index);
                _regionTimers[index] = timer;
                timer.Start();
            }
        });
    }

    private void HideRegion(int index)
    {
        if (_regionTimers.Remove(index, out var t)) t.Stop();
        if (_regionBoxes.Remove(index, out var box)) box.Close();
    }

    // --- Kısayolla ek alan ---

    /// <summary>"Ek alan N'i çevir": alanı bir kez okur, çevirir, alanın üstünde 10 sn gösterir (ikinci basış kutuyu kaldırır).</summary>
    public Task ExtraAreaAsync(int index) => Guarded(async () =>
    {
        var regions = services.Settings.ExtraRegions;
        if (index >= regions.Count) throw new InvalidOperationException($"Ek alan {index + 1} tanımlı değil; Ayarlar → Görüntü kaynağı'ndan ekle.");
        var region = regions[index];
        if (_regionBoxes.ContainsKey(index)) { HideRegion(index); return; }
        var (frame, _) = await GrabAsync();
        var lines = await ReadAsync(ImageOps.Crop(frame, region.Area));
        var text = TextTools.RepairOcr(TextTools.JoinLines(BlockGrouper.InReadingOrder(lines)));
        if (text.Length == 0) { Log.Info($"Ek alan {index + 1} ({region.Name}): yazı bulunamadı"); System.Media.SystemSounds.Beep.Play(); return; }
        var target = (await services.Translation.TranslateOnceAsync(text, null, CancellationToken.None)).Text;
        ShowRegion(index, region, target, (int)ResultLife.TotalSeconds);
    });

    // --- Ekranı çevir ---

    /// <summary>"Ekranı çevir": tüm kareyi okur, satırları bloklara toplar, her bloğu çevirip orijinalinin üstüne koyar. Aynı kısayol / Esc / 15 sn ile kapanır.</summary>
    public Task ScreenTranslateAsync() => Guarded(async () =>
    {
        var (frame, win) = await GrabAsync();
        var lines = await ReadAsync(frame);
        var blocks = BlockGrouper.Group(lines, (double)frame.Width / frame.Height)
            .Select(b => b with { Text = TextTools.RepairOcr(b.Text) })
            .Where(b => !TextTools.IsNoise(b.Text))
            .Take(MaxBlocks)
            .ToList();
        if (blocks.Count == 0) { Log.Info("Ekranı çevir: çevrilecek yazı bulunamadı"); System.Media.SystemSounds.Beep.Play(); return; }

        var results = new string?[blocks.Count];
        using var gate = new SemaphoreSlim(services.Settings.Translator == TranslatorKind.Offline ? 1 : 3);
        await Task.WhenAll(blocks.Select(async (b, i) =>
        {
            await gate.WaitAsync();
            try { results[i] = (await services.Translation.TranslateOnceAsync(b.Text, null, CancellationToken.None)).Text; }
            catch (Exception e) when (e is not OutOfMemoryException) // zaman aşımı dahil: bir blok ötekileri düşürmesin
            {
                Log.Warn("Ekranı çevir: blok çevrilemedi: " + e.Message);
            }
            finally { gate.Release(); }
        }));

        var items = new List<BoxesOverlay.Item>();
        for (var i = 0; i < blocks.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(results[i])) continue;
            var box = blocks[i].Box;
            const int grow = 4; // kutu özgün yazıyı tam örtsün
            var x = (int)(box.Left * win.Width) - grow;
            var y = (int)(box.Top * win.Height) - grow;
            items.Add(new BoxesOverlay.Item(
                new PixelRect(x, y, (int)(box.Width * win.Width) + 2 * grow, (int)(box.Height * win.Height) + 2 * grow), results[i]!));
        }
        if (items.Count == 0) throw new InvalidOperationException("Hiçbir blok çevrilemedi.");

        CloseCover();
        var cover = new BoxesOverlay(false);
        _cover = cover;
        cover.Present(win, items);
        _coverTimer = StartTimer(ScreenLife, () => { if (_cover == cover) Dismiss(); });
        SetOpen();
        Log.Info($"Ekranı çevir: {items.Count} blok çevrildi");
    });

    // --- Alan seçip çevir ---

    /// <summary>"Alan seçip çevir": kareyi dondurur, sürüklenen alanı okur, çevirisini seçimin yanında küçük kutuda gösterir ve OBS/TV'ye satır olarak gönderir.</summary>
    public Task FreeAreaAsync() => Guarded(async () =>
    {
        var (frame, win) = await GrabAsync();
        var window = new FreezeSelectWindow(frame);
        _select = window;
        SetOpen();
        var area = await window.RunAsync(win);
        _select = null;
        SetOpen();
        if (area is not { } sel) return;

        var lines = await ReadAsync(ImageOps.Crop(frame, sel));
        var text = TextTools.RepairOcr(TextTools.JoinLines(BlockGrouper.InReadingOrder(lines)));
        var shown = "Seçilen alanda yazı bulunamadı.";
        if (text.Length > 0)
        {
            shown = (await services.Translation.TranslateOnceAsync(text, null, CancellationToken.None)).Text;
            services.PushLine(text, shown);
        }
        var px = sel.ToPixels(win.Width, win.Height);
        var selection = new PixelRect(win.X + px.X, win.Y + px.Y, px.Width, px.Height);
        const double font = 20;
        var (w, h) = FreeArea.ResultSize(shown, font, selection.Width, win.Width);
        var place = FreeArea.NearSelection(selection, w, h, win);

        CloseResult();
        var box = new BoxesOverlay(true);
        _result = box;
        box.Dismissed += () => { if (_result == box) { CloseResult(); SetOpen(); } };
        box.Present(place, [new BoxesOverlay.Item(new PixelRect(0, 0, w, h), shown)]);
        _resultTimer = StartTimer(ResultLife, () => { if (_result == box) { CloseResult(); SetOpen(); } });
        SetOpen();
    });

    // --- ortak ---

    private static DispatcherTimer StartTimer(TimeSpan span, Action tick)
    {
        var t = new DispatcherTimer { Interval = span };
        t.Tick += (_, _) => { t.Stop(); tick(); };
        t.Start();
        return t;
    }

    private void CloseCover()
    {
        _coverTimer?.Stop();
        _coverTimer = null;
        _cover?.Close();
        _cover = null;
    }

    private void CloseResult()
    {
        _resultTimer?.Stop();
        _resultTimer = null;
        _result?.Close();
        _result = null;
    }

    /// <summary>
    /// Kısayolun ortak sarmalı: açık pencere varsa önce onu kapatır (aynı kısayola ikinci basış); işlem sürerken yeni istek yok sayılır;
    /// hata günlüğe yazılır ve bip sesi verir (kısayol sessizce ölmesin).
    /// </summary>
    private async Task Guarded(Func<Task> work)
    {
        if (AnyOpen) { Dismiss(); return; }
        if (_busy) return;
        _busy = true;
        try { await work(); }
        catch (Exception e) when (e is not OutOfMemoryException) // çağıran beklemiyor: süzülen hata (zaman aşımı, OCR) kısayolu sessiz bırakırdı
        {
            Log.Warn("Hızlı çeviri: " + e.Message);
            services.RaiseNotice("quick.error", e.Message);
            System.Media.SystemSounds.Beep.Play();
        }
        finally { _busy = false; SetOpen(); }
    }

    private bool TryWindow(out PixelRect win)
    {
        win = default;
        return services.Capture.Selected is { } sel && WindowTools.IsShowing(sel.Handle) && WindowTools.TryGetBounds(sel.Handle, out win);
    }

    /// <summary>Kaynak pencerenin güncel karesi ve ekrandaki yeri.</summary>
    private async Task<(Frame Frame, PixelRect Window)> GrabAsync()
    {
        if (services.Capture.Selected is null
            && Alachemin.Windows.Capture.WindowList.FindSaved(services.Settings.SourceWindowTitle, services.Settings.SourceWindowProcess) is { } saved)
            services.Capture.Select(saved);
        if (services.Capture.Selected is null) throw new InvalidOperationException("Önce Ayarlar → Görüntü kaynağı'ndan bir pencere seç.");
        if (!TryWindow(out var win)) throw new InvalidOperationException("Kaynak pencere görünür değil (kapalı ya da simge durumunda).");
        var frame = await services.Capture.GrabAsync(TimeSpan.FromSeconds(4)) ?? throw new InvalidOperationException("Kaynak pencereden görüntü alınamadı.");
        return (frame, win);
    }

    /// <summary>OCR; küçük görüntü büyütülür, boş dönerse yalnız açık renkli yazıyla bir kez daha denenir (ana okumayla aynı kural).</summary>
    private async Task<IReadOnlyList<OcrLine>> ReadAsync(Frame image)
    {
        var reader = services.Ocr;
        if (!reader.IsAvailable) throw new InvalidOperationException(reader.UnavailableReason);
        var input = image.Height < 160 ? ImageOps.Scale(image, 2) : image;
        var lines = await reader.ReadAsync(input);
        if (lines.Count == 0) lines = await reader.ReadAsync(ImageOps.BrightTextOnly(input));
        return lines;
    }
}

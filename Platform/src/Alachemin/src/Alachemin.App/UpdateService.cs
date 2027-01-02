using System.Diagnostics;
using System.Reflection;
using Alachemin.Core.Update;
using Alachemin.Windows;

namespace Alachemin.App;

/// <summary>
/// Güncelleme: imzalı setup açık GitHub yayınından %LOCALAPPDATA%\Alachemin\updates altına iner (<see cref="Updater"/>); kullanıcı "Kur" deyince başlar,
/// Windows yönetici izni sorar; verilirse setup programı kapatır, kurar ve yeniden açar. İzin verilmezse ya da kurulum olmazsa eski sürüm sürer ve nedeni yazar. Ayarlar veri klasöründe, modeller motor klasöründedir; ikisi de durur.
/// </summary>
public sealed class UpdateService
{
    public static string Folder => Path.Combine(AppPaths.Root, "updates");
    public static string InstallFolder => AppContext.BaseDirectory.TrimEnd('\\', '/');
    /// <summary>Setup'la kurulmamış kopya (geliştirme derlemesi) kendini güncellemez.</summary>
    public static bool IsDevBuild => !File.Exists(Path.Combine(InstallFolder, "Alachemin.Kur.exe"));

    private static string TransitionPath => Path.Combine(Folder, UpdateTransition.FileName);
    private static string FailurePath => Path.Combine(Folder, InstallSignals.FailureFile);

    /// <summary>Uygulamanın kendi deposunun yayınları; istekte hesap, anahtar ya da kişisel bilgi gitmez.</summary>
    public const string Source = "https://github.com/cenkalabaz1/alachemin/releases/";
    private static readonly HttpClient Http = new(new SocketsHttpHandler { UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(10) }) { Timeout = Timeout.InfiniteTimeSpan };

    public Updater Updater { get; } = new(Http, () => new Uri(Source),
        typeof(UpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "AcikAnahtar")?.Value, AppServices.Version, Folder);

    /// <summary>Son kendiliğinden kurulum olmadıysa nedeni (bir kez okunur).</summary>
    public string? TakeFailure()
    {
        try
        {
            if (!File.Exists(FailurePath)) return null;
            var reason = File.ReadAllText(FailurePath).Trim();
            File.Delete(FailurePath);
            ClearTransition();
            Log.Warn("Güncelleme kurulamadı: " + reason);
            return reason;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Yeni sürüm ilk açılışta: geçiş notu varsa ve kurulu sürüm hedefse döner (arayüz "Yenilikler" gösterir).</summary>
    public static UpdateTransition? PendingTransition()
    {
        try
        {
            if (!File.Exists(TransitionPath)) return null;
            var t = UpdateTransition.Parse(File.ReadAllText(TransitionPath));
            return t is not null && t.ShouldShow(AppServices.Version) ? t : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>"Yenilikler" penceresi kapatıldı: geçiş notu silinir.</summary>
    public static void ClearTransition()
    {
        try { if (File.Exists(TransitionPath)) File.Delete(TransitionPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Geçiş notu silinemedi: " + e.Message); }
    }

    /// <summary>Setup'ı başlatır ve bekler. Kurulum yolundaysa setup bu programı kapatır (App.ListenForSetup); program açıkken bittiyse olmamıştır: nedeni hata olarak döner.</summary>
    public async Task ApplyAsync()
    {
        if (IsDevBuild) throw new InvalidOperationException("Bu kopya setup'la kurulmamış; güncelleme için Alachemin-Kur dosyasını bir kez elle kur.");
        var p = Updater.Ready ?? throw new InvalidOperationException("Önce güncellemeyi indir.");
        Process? process = null;
        Updater.Launch(setup =>
        {
            // Not yazılamazsa yalnız "Yenilikler" penceresi çıkmaz; önceki denemenin hata notu yeni sürümde görünmesin
            try
            {
                File.Delete(FailurePath);
                File.WriteAllText(TransitionPath, new UpdateTransition(AppServices.Version, p.Version.ToString(3), string.Join('\n', p.Notes)).ToJson(), new System.Text.UTF8Encoding(false));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Geçiş notu yazılamadı: " + e.Message); }
            try { process = Process.Start(new ProcessStartInfo(setup, "--sessiz --guncelle --bekliyor") { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() }); }
            catch (System.ComponentModel.Win32Exception e) { ClearTransition(); throw new InvalidOperationException("Windows kurulumu açmadı: " + e.Message, e); }
        });
        Log.Info($"Güncelleme kuruluyor: {p.Version}");
        using (process) await process!.WaitForExitAsync();
        await Task.Delay(2000); // setup kapanmamızı istediyse o sürsün
        throw new InvalidOperationException(TakeFailure() ?? "Kurulum tamamlanmadı. Eski sürüm çalışmayı sürdürüyor.");
    }
}

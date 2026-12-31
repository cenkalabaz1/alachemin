using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Alachemin.Core.Update;
using Microsoft.Win32;

namespace Alachemin.Kur;

/// <summary>Kurma, üstüne kurma ve kaldırma. Ekran sormaz; beklenen hata KurHatasi ile döner.</summary>
sealed class Kurulum(Yerler yer)
{
    string Yeni => yer.Program + ".yeni";
    string Eski => yer.Program + ".eski";

    public bool Kurulu => File.Exists(yer.Exe);
    public string? KuruluSurum { get { using var k = yer.KayitAc(); using var a = k.OpenSubKey(Yerler.KaldirYolu); return Kurulu ? a?.GetValue("DisplayVersion") as string : null; } }
    public bool DahaYeniKurulu(string surum) => Version.TryParse(KuruluSurum, out var k) && Version.TryParse(surum, out var s) && k > s;
    public bool MasaustuVar => BizimMi(Path.Combine(yer.Masaustu, Yerler.KisayolAdi));
    public bool Acik => !Bos(yer.Exe);

    static bool Bos(string exe)
    {
        try { using var f = File.Open(exe, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return true; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Açık programdan kapanmasını ister, zorla sonlandırmaz.</summary>
    void AcigiKapat()
    {
        for (var i = 0; i < 150; i++)
        {
            if (Bos(yer.Exe)) return;
            if (EventWaitHandle.TryOpenExisting(InstallSignals.CloseEvent(yer.Program), out var o)) using (o) o.Set();
            Thread.Sleep(200);
        }
        throw new KurHatasi("Alachemin açık ve kapanmadı. Programdan çıkıp yeniden dene. Hiçbir şey değişmedi.");
    }

    /// <summary>İki setup aynı klasöre birlikte yazarsa yarım program kurulur; ikincisi hiçbir şeye dokunmadan durur.</summary>
    Mutex Kilitle()
    {
        var m = new Mutex(false, InstallSignals.SetupMutex(yer.Program));
        try { if (m.WaitOne(0)) return m; } catch (AbandonedMutexException) { return m; }
        m.Dispose();
        throw new KurHatasi("Başka bir Alachemin kurulumu sürüyor. Bitmesini bekleyip yeniden dene.");
    }

    /// <summary>Yeni dosyalar, eski program açıkken yan klasöre açılır; sonra klasörler yer değiştirir. Bir adım olmazsa eskisi geri konur.</summary>
    public void Kur(Stream zip, string surum, bool masaustu)
    {
        using var kilit = Kilitle();
        try { KilitliKur(zip, surum, masaustu); } finally { kilit.ReleaseMutex(); }
    }

    void KilitliKur(Stream zip, string surum, bool masaustu)
    {
        var tasindi = false;
        try
        {
            // Yarıda kesilmiş kurulumdan kalanlar
            KlasoruSil(Yeni);
            if (Directory.Exists(Eski))
                if (Kurulu) KlasoruSil(Eski);
                else
                {
                    if (Directory.Exists(yer.Program) && !Directory.EnumerateFileSystemEntries(yer.Program).Any()) Directory.Delete(yer.Program);
                    if (!Directory.Exists(yer.Program)) Directory.Move(Eski, yer.Program);
                }
            // Sürüme, yarıda kalmış kurulum geri alındıktan sonra bakılır: yoksa eski setup kurulu yeni sürümün yerine geçer
            if (DahaYeniKurulu(surum)) throw new KurHatasi($"Kurulu olan daha yeni ({KuruluSurum}). Hiçbir şey değişmedi.", 3);
            // Yalnız kaldırıcı kaldıysa klasör bizimdir (kaldırma penceresi açık unutulmuş)
            if (Directory.Exists(yer.Program) && !Kurulu && Directory.EnumerateFileSystemEntries(yer.Program).Any(y => Path.GetFileName(y) != Yerler.KaldiriciAdi)) throw new KurHatasi($"Bu klasörde başka dosyalar var, dokunulmadı: {yer.Program}");
            Directory.CreateDirectory(Path.GetDirectoryName(yer.Program)!);
            using (var z = new ZipArchive(zip, ZipArchiveMode.Read))
            {
                var gerek = z.Entries.Sum(x => x.Length) + (100L << 20); // açılmış boy sayılır, zip'in boyu değil
                if (new DriveInfo(yer.Program).AvailableFreeSpace < gerek) throw new KurHatasi($"Diskte yeterli boş yer yok: {gerek >> 20} MB gerekir. Hiçbir şey değişmedi.");
                z.ExtractToDirectory(Yeni);
            }
            if (!File.Exists(Path.Combine(Yeni, Yerler.ExeAdi))) throw new KurHatasi("Setup'ın içi eksik. Dosyayı yeniden indir.");
            AcigiKapat();
            if (Directory.Exists(yer.Program)) { Birkac(() => Directory.Move(yer.Program, Eski)); tasindi = true; }
            Birkac(() => Directory.Move(Yeni, yer.Program));
            Kisayol.Yaz(Path.Combine(yer.Baslat, Yerler.KisayolAdi), yer.Exe);
            if (masaustu) Kisayol.Yaz(Path.Combine(yer.Masaustu, Yerler.KisayolAdi), yer.Exe);
            using var kok = yer.KayitAc(); using var k = kok.CreateSubKey(Yerler.KaldirYolu);
            foreach (var (ad, d) in new[] { ("DisplayName", "Alachemin"), ("Publisher", "ALACHEM"), ("DisplayIcon", yer.Exe), ("InstallLocation", yer.Program), ("InstallDate", DateTime.Now.ToString("yyyyMMdd")),
                ("UninstallString", $"\"{yer.Kaldirici}\" --kaldir"), ("QuietUninstallString", $"\"{yer.Kaldirici}\" --kaldir --sessiz") }) k.SetValue(ad, d);
            k.SetValue("EstimatedSize", (int)(new DirectoryInfo(yer.Program).EnumerateFiles("*", SearchOption.AllDirectories).Sum(x => x.Length) / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            k.SetValue("DisplayVersion", surum); // en son: öncesinde hata olursa kayıtta geri konan sürüm kalır
        }
        catch (Exception e)
        {
            try { 
                if (tasindi)
                {
                    // Silmek yarıda kalabilir; yeni klasör yana alınır, eskisi hemen yerine konur
                    if (Directory.Exists(yer.Program)) Birkac(() => Directory.Move(yer.Program, Yeni));
                    Birkac(() => Directory.Move(Eski, yer.Program));
                }
                KlasoruSil(Yeni); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            if (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Security.SecurityException or COMException) throw new KurHatasi("Kurulamadı: " + e.Message);
            throw;
        }
        try { KlasoruSil(Eski); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // bir sonraki kurulum siler
    }

    /// <summary>Programı, kısayolları ve kaydı siler. Ayarlara, sözlüklere ve modellere dokunmaz.</summary>
    public void Kaldir()
    {
        using var kilit = Kilitle();
        try { KilitliKaldir(); } finally { kilit.ReleaseMutex(); }
    }

    void KilitliKaldir()
    {
        if (!Kurulu) throw new KurHatasi("Alachemin kurulu değil.");
        AcigiKapat();
        try
        {
            foreach (var k in new[] { Yeni, Eski }) KlasoruSil(k); // önce: silinemezse Windows'taki "Kaldır" girdisi dursun
            foreach (var y in new[] { yer.Baslat, yer.Masaustu }.Select(k => Path.Combine(k, Yerler.KisayolAdi)).Where(BizimMi)) File.Delete(y);
            using (var k = yer.KayitAc()) k.DeleteSubKeyTree(Yerler.KaldirYolu, false);
            if (!AppContext.BaseDirectory.StartsWith(yer.Program, StringComparison.OrdinalIgnoreCase)) { KlasoruSil(yer.Program); return; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new KurHatasi("Tam kaldırılamadı: " + e.Message); }
        KendiniSil();
    }

    bool BizimMi(string lnk) => File.Exists(lnk) && string.Equals(Kisayol.Hedef(lnk), yer.Exe, StringComparison.OrdinalIgnoreCase);
    // Kapanan program ve virüs taraması dosyaları birkaç saniye daha tutabilir
    static void Birkac(Action a) { for (var i = 0; ; i++) try { a(); return; } catch (Exception e) when (i < 50 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(200); } }
    static void KlasoruSil(string y) => Birkac(() => { if (Directory.Exists(y)) Directory.Delete(y, true); });

    /// <summary>Çalışan exe kendini silemez: kapanınca cmd siler. Yol komuta değil ortama yazılır (addaki % ve &amp; işaretleri komut sayılmasın).</summary>
    public void KendiniSil()
    {
        if (!Directory.Exists(yer.Program) || !AppContext.BaseDirectory.StartsWith(yer.Program, StringComparison.OrdinalIgnoreCase)) return;
        var p = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath(),
            Arguments = "/d /v:on /c \"for /l %i in (1,1,60) do @if exist \"!ALACHEMIN_SIL!\\\" (rd /s /q \"!ALACHEMIN_SIL!\" 2>nul & if exist \"!ALACHEMIN_SIL!\\\" ping -n 2 127.0.0.1 >nul)\""
        };
        p.Environment["ALACHEMIN_SIL"] = yer.Program;
        Process.Start(p)?.Dispose();
    }
}

/// <summary>.lnk dosyası yazma ve okuma.</summary>
static class Kisayol
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink;
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder yol, int n, nint bul, uint b);
        void GetIDList(out nint p); void SetIDList(nint p);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n); void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetHotkey(out short k); void SetHotkey(short k); void GetShowCmd(out int c); void SetShowCmd(int c);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n, out int i); void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int i);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, uint r); void Resolve(nint w, uint b); void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
    }

    // .NET'in kendi IPersistFile'ı kırpılınca sırası bozulabilir; burada tam yazılıdır
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0000010B-0000-0000-C000-000000000046")]
    interface IPersistFile
    {
        void GetClassID(out Guid g); [PreserveSig] int IsDirty(); void Load([MarshalAs(UnmanagedType.LPWStr)] string yol, int kip);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string yol, [MarshalAs(UnmanagedType.Bool)] bool hatirla); void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string yol); void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string yol);
    }

    public static void Yaz(string lnk, string exe)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lnk)!);
        var o = new ShellLink();
        try
        {
            var l = (IShellLinkW)o; l.SetPath(exe); l.SetWorkingDirectory(Path.GetDirectoryName(exe)!); l.SetDescription("Oyun altyazılarını Türkçeye çevirir"); l.SetIconLocation(exe, 0);
            ((IPersistFile)o).Save(lnk, true);
        }
        finally { Marshal.FinalReleaseComObject(o); }
        if (!File.Exists(lnk)) throw new IOException("Kısayol oluşturulamadı: " + lnk);
    }

    public static string Hedef(string lnk)
    {
        var o = new ShellLink();
        try { ((IPersistFile)o).Load(lnk, 0); var s = new StringBuilder(1024); ((IShellLinkW)o).GetPath(s, s.Capacity, 0, 4); return s.ToString(); }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { return ""; }
        finally { Marshal.FinalReleaseComObject(o); }
    }
}

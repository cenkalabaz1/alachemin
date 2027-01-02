using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Alachemin.Core.Update;
using Alachemin.Core.Models;
using KurOrtak;
using Microsoft.Win32;

namespace Alachemin.Kur;

/// <summary>Kurma, üstüne kurma ve kaldırma. Ekran sormaz; beklenen hata KurHatasi ile döner.</summary>
sealed class Kurulum(Yerler yer)
{
    public bool Kurulu => File.Exists(yer.KuruluExe);
    /// <summary>Program klasörünü değiştiren iş ve yeni sürümün denenmesi; testte sahteleri verilir.</summary>
    public Func<string, Action<string>, IProgramIsi> IsAc { get; init; } = Yerler.Uygulama.Ac;
    public Func<string, bool> Calisir { get; init; } = Dosyalar.Calisir;
    public string? KuruluSurum { get { using var k = yer.KayitAc(); using var a = k.OpenSubKey(Yerler.KaldirYolu); return Kurulu ? a?.GetValue("DisplayVersion") as string : null; } }
    public bool DahaYeniKurulu(string surum) => Version.TryParse(KuruluSurum, out var k) && Version.TryParse(surum, out var s) && k > s;
    public bool MasaustuVar => BizimMi(Path.Combine(yer.Masaustu, Yerler.KisayolAdi), yer.KuruluExe);
    public bool Acik => !Bos(yer.KuruluExe);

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
            if (Bos(yer.KuruluExe)) return;
            if (EventWaitHandle.TryOpenExisting(InstallSignals.CloseEvent(yer.KuruluKlasor), out var o)) using (o) o.Set();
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

    /// <summary>Yönetici izni (gerekiyorsa) ve yeni dosyalar, eski program açıkken; sonra klasörler yer değiştirir ve yenisi denenir. Bir adım olmazsa eskisi geri konur. Eski yerdeki program en son kalkar.</summary>
    public void Kur(Stream zip, string surum, bool masaustu)
    {
        using var kilit = Kilitle();
        try { KilitliKur(zip, surum, masaustu); } finally { kilit.ReleaseMutex(); }
    }

    /// <summary>Setup'ın içindeki programı klasöre açar.</summary>
    public static void Doldur(Stream zip, string klasor)
    {
        using var z = new ZipArchive(zip, ZipArchiveMode.Read);
        var gerek = z.Entries.Sum(x => x.Length) + (100L << 20); // açılmış boy sayılır, zip'in boyu değil
        if (new DriveInfo(klasor).AvailableFreeSpace < gerek) throw new AdimHatasi($"Diskte yeterli boş yer yok: {gerek >> 20} MB gerekir. Hiçbir şey değişmedi.");
        foreach (var e in z.Entries)
        {
            var h = Path.GetFullPath(Path.Combine(klasor, e.FullName)); if (!h.StartsWith(klasor + "\\", StringComparison.OrdinalIgnoreCase)) throw new AdimHatasi("Setup'ın içi bozuk. Dosyayı yeniden indir.");
            if (e.Name.Length == 0) continue; // klasör girdisi
            Directory.CreateDirectory(Path.GetDirectoryName(h)!); using var k = e.Open(); using var f = File.Create(h); k.CopyTo(f);
        }
    }

    void KilitliKur(Stream zip, string surum, bool masaustu)
    {
        void SurumDenetle() { if (DahaYeniKurulu(surum)) throw new KurHatasi($"Kurulu olan daha yeni ({KuruluSurum}). Hiçbir şey değişmedi.", 3); }
        var cevrildi = false; var eskiExe = yer.KuruluExe;
        try
        {
            SurumDenetle(); using var p = IsAc(yer.Program, k => Doldur(zip, k));
            p.Hazirla(); SurumDenetle(); // yarıda kalmış kurulum toparlandıktan sonra bir daha: yoksa eski setup kurulu yeni sürümün yerine geçer
            AcigiKapat();
            p.Degistir(); if (!Calisir(yer.Exe)) throw new KurHatasi("Yeni sürüm bu bilgisayarda çalışmadı; geri alındı.");
            if (yer.Tasinacak is not null) { cevrildi = true; KisayollariCevir(eskiExe, yer.Exe); }
            Kisayol.Yaz(Path.Combine(yer.Baslat, Yerler.KisayolAdi), yer.Exe);
            if (masaustu) Kisayol.Yaz(Path.Combine(yer.Masaustu, Yerler.KisayolAdi), yer.Exe);
            using var kok = yer.KayitAc(); using var k = kok.CreateSubKey(Yerler.KaldirYolu);
            foreach (var (ad, d) in new[] { ("DisplayName", "Alachemin"), ("Publisher", "ALACHEM"), ("DisplayIcon", yer.Exe), ("InstallLocation", yer.Program), ("InstallDate", DateTime.Now.ToString("yyyyMMdd")),
                ("UninstallString", $"\"{yer.Kaldirici}\" --kaldir"), ("QuietUninstallString", $"\"{yer.Kaldirici}\" --kaldir --sessiz") }) k.SetValue(ad, d);
            k.SetValue("EstimatedSize", (int)(new DirectoryInfo(yer.Program).EnumerateFiles("*", SearchOption.AllDirectories).Sum(x => x.Length) / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            k.SetValue("DisplayVersion", surum); // en son: öncesinde hata olursa kayıtta geri konan sürüm kalır
            p.Onayla();
            // Eski yerdeki modeller aynı izinle taşınır. Taşınamayan inen dosyalarda durur, program yeniden denetir; kurulum yine tamamdır
            foreach (var m in ModelSpec.All) try { MotorTasi(p, m); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception e)
        {
            if (cevrildi) try { KisayollariCevir(yer.Exe, eskiExe); } catch (Exception x) when (x is IOException or UnauthorizedAccessException or COMException) { }
            if (e is AdimHatasi) throw new KurHatasi(e.Message);
            if (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Security.SecurityException or COMException) throw new KurHatasi("Kurulamadı: " + e.Message);
            throw;
        }
        // Yeni yerdeki program çalıştı: eski program klasörü kalkar. Kalkmazsa kurulum yine tamamdır
        if (yer.Tasinacak is { } t) { try { Dosyalar.VeriSil(Path.GetDirectoryName(t)!, t, _ => true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } yer = yer with { Tasinacak = null }; }
    }

    /// <summary>İnmiş modeli program klasörüne koyar. Kaynak, ancak yerindeki kopya doğrulanınca silinir; teker teker gittiğinden en büyük dosya kadar fazladan yer yeter.</summary>
    void MotorTasi(IProgramIsi p, ModelSpec m)
    {
        var parcalar = Yerler.Uygulama.Parcalar; string kaynak = Path.Combine(yer.Inen, m.Id), hedef = Path.Combine(yer.Motor, m.Id);
        for (var i = 0; i < parcalar.Length; i++)
        {
            var x = parcalar[i]; if (x.Grup != m.Id || Tam(hedef, x)) continue;
            var f = Path.Combine(kaynak, x.Yol); if (!Tam(kaynak, x)) continue;
            using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20)) p.ParcaKoy(i, s);
            File.Delete(f);
        }
        if (parcalar.Where(x => x.Grup == m.Id).All(x => Tam(hedef, x))) Dosyalar.VeriSil(Path.GetDirectoryName(yer.Veri)!, kaynak, _ => true);
    }
    static bool Tam(string klasor, Parca x) => new FileInfo(Path.Combine(klasor, x.Yol)) is { Exists: true } f && f.Length == x.Boy;

    /// <summary>Programın indirdiği modeli yerleştirir; program açık kalır.</summary>
    public void MotorKoy(string id) => MotorIsi(id, m =>
    {
        var eksik = Yerler.Uygulama.Parcalar.Where(x => x.Grup == m.Id && !Tam(Path.Combine(yer.Motor, m.Id), x)).ToArray();
        if (eksik.Any(x => !Tam(Path.Combine(yer.Inen, m.Id), x))) throw new KurHatasi("Model eksik inmiş. Yeniden indir.");
        using var p = eksik.Length == 0 ? null : IsAc(yer.Program, _ => { }); if (p is not null) MotorTasi(p, m);
    });
    public void MotorSil(string id) => MotorIsi(id, m => { using var p = IsAc(yer.Program, _ => { }); p.ParcaSil(m.Id); });

    void MotorIsi(string id, Action<ModelSpec> isi)
    {
        var m = ModelSpec.Find(id) ?? throw new KurHatasi("Bilinmeyen model."); if (!File.Exists(yer.Exe)) throw new KurHatasi("Alachemin kurulu değil.");
        using var kilit = Kilitle();
        try { isi(m); }
        catch (AdimHatasi e) { throw new KurHatasi(e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new KurHatasi("Model dosyalarına ulaşılamadı: " + e.Message); }
        finally { kilit.ReleaseMutex(); }
    }

    /// <summary>Programı, kısayolları ve kaydı siler. veriDe: ayarlar, sözlükler, geçmiş; modelDe: indirilen çeviri modelleri. İkisi ayrıdır, istenmeyen durur.</summary>
    public void Kaldir(bool veriDe = false, bool modelDe = false)
    {
        using var kilit = Kilitle();
        try { KilitliKaldir(veriDe, modelDe); }
        catch (AdimHatasi e) { throw new KurHatasi(e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new KurHatasi("Tam kaldırılamadı: " + e.Message); }
        finally { kilit.ReleaseMutex(); }
    }

    void KilitliKaldir(bool veriDe, bool modelDe)
    {
        if (!Kurulu) throw new KurHatasi("Alachemin kurulu değil.");
        var exe = yer.KuruluExe;
        using (var p = IsAc(yer.KuruluKlasor, _ => { })) { AcigiKapat(); p.Kaldir(); if (modelDe) p.ParcaSil(null); }
        foreach (var y in new[] { yer.Baslat, yer.Masaustu }.Select(k => Path.Combine(k, Yerler.KisayolAdi)).Where(y => BizimMi(y, exe))) File.Delete(y);
        using (var k = yer.KayitAc()) k.DeleteSubKeyTree(Yerler.KaldirYolu, false);
        if (!yer.VeriSilinir) return;
        var ust = Path.GetDirectoryName(yer.Veri)!;
        if (modelDe) Dosyalar.VeriSil(ust, yer.Inen, _ => true);
        if (veriDe) Dosyalar.VeriSil(ust, yer.Veri, a => !string.Equals(a, "models", StringComparison.OrdinalIgnoreCase));
    }

    static bool BizimMi(string lnk, string exe) => File.Exists(lnk) && string.Equals(Kisayol.Hedef(lnk), exe, StringComparison.OrdinalIgnoreCase);
    void KisayollariCevir(string eski, string yeni) { foreach (var y in new[] { yer.Baslat, yer.Masaustu }.Concat(yer.Sabitler).Select(k => Path.Combine(k, Yerler.KisayolAdi)).Where(y => BizimMi(y, eski))) Kisayol.Yaz(y, yeni); }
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

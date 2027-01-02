using System.ComponentModel;
using System.Runtime.InteropServices;
using Alachemin.Core.Models;
using KurOrtak;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Alachemin.Kur;

/// <summary>Beklenen hata: kullanıcıya gösterilen ileti ve çıkış kodu (1 kurulamadı, 3 kurulu olan daha yeni).</summary>
sealed class KurHatasi(string ileti, int kod = 1) : Exception(ileti) { public int Kod => kod; }

/// <summary>
/// Kurulan yerler. Program %ProgramFiles%\Alachemin'dedir (yönetici yardımcısı yazar, KurOrtak.cs); veri, kısayol ve kayıt kullanıcının kendi hesabındadır. Veri klasörüne yalnız olmayan güncellemenin nedeni yazılır; ancak kullanıcı isterse silinir.
/// Deneme: ALACHEMIN_KUR_KOK verilirse bütün klasörler ve ayrı kayıt dosyası onun altındadır; gerçek kayıt defterine yazılmaz.
/// </summary>
sealed record Yerler(string Program, string Veri, string Masaustu, string Baslat, string? KayitDosyasi)
{
    public const string ExeAdi = "Alachemin.exe", KaldiriciAdi = "Alachemin.Kur.exe", KisayolAdi = "Alachemin.lnk";
    public const string KaldirYolu = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Alachemin";
    public static readonly Uygulama Uygulama = new("Alachemin", ExeAdi, KaldiriciAdi)
    {
        Kalan = "motor", Parcalar = ModelSpec.All.SelectMany(m => m.Files.Where(f => f.Kind == HashKind.Sha256).Select(f => new Parca(m.Id, f.Path, f.Size, f.Hash))).ToArray()
    };
    public string Exe => Path.Combine(Program, ExeAdi);
    /// <summary>1.0.6 ve öncesinin varsayılan yeri (%LOCALAPPDATA%\Programs). Oradaki program yeni yere taşınır.</summary>
    public string? EskiProgram { get; init; }
    /// <summary>Taşınacak eski program klasörü; taşınacak bir şey yoksa null.</summary>
    public string? Tasinacak { get; init; }
    /// <summary>Görev çubuğuna ve Başlat'a sabitlenen kısayollar; yalnız eski yeri gösterenler çevrilir.</summary>
    public string[] Sabitler { get; init; } = [];
    /// <summary>Şu an kurulu olan klasör ve exe (taşınmadıysa eski yerdeki).</summary>
    public string KuruluKlasor => Tasinacak is { } t && !File.Exists(Exe) ? t : Program;
    public string KuruluExe => Path.Combine(KuruluKlasor, ExeAdi);
    /// <summary>Veri klasörü bilinen yerinde. ALACHEMIN_DATA ile başka yere alındıysa kaldırıcı onu silmez.</summary>
    public bool VeriSilinir { get; init; } = true;
    /// <summary>Çeviri modelleri (AppPaths.Models): program klasöründe, güncellemede ve kaldırmada durur.</summary>
    public string Motor => Path.Combine(Program, "motor");
    /// <summary>İnmiş, henüz yerleştirilmemiş modeller (AppPaths.ModelDownloads). Veriden ayrı silinir.</summary>
    public string Inen => Path.Combine(Veri, "models");
    public string Kaldirici => Path.Combine(Program, KaldiriciAdi);

    static string? Ortam(string ad) => Environment.GetEnvironmentVariable(ad) is { Length: > 0 } d ? d : null;
    /// <summary>Kurulu program hangi klasördeyse orası (kullanıcı seçmiş olabilir); kurulu değilse varsayılan.</summary>
    public static Yerler Varsayilan()
    {
        return Kayitli(Ilk());
    }

    public static Yerler Kayitli(Yerler y)
    {
        using var kok = y.KayitAc(); using var k = kok.OpenSubKey(KaldirYolu);
        var p = k?.GetValue("InstallLocation") as string;
        if (string.IsNullOrEmpty(p) || !File.Exists(Path.Combine(p, ExeAdi)) && !File.Exists(Path.Combine(p + ".eski", ExeAdi))) p = null;
        // Kullanıcının kendi seçtiği klasör korunur; yalnız eski varsayılan yer taşınır
        if (p is not null && !string.Equals(p.TrimEnd('\\'), y.EskiProgram, StringComparison.OrdinalIgnoreCase)) return y with { Program = p };
        return y.EskiProgram is { } e && File.Exists(Path.Combine(e, ExeAdi)) && !File.Exists(y.Exe) ? y with { Tasinacak = e } : y;
    }

    /// <summary>Kullanıcının seçtiği yer. Ayarların durduğu klasör ve onun içi olmaz: kaldırınca ayarlar da giderdi.</summary>
    public Yerler Sec(string secilen)
    {
        var k = KlasorKurali.Uygula(secilen, Uygulama); var v = Path.GetFullPath(Veri).TrimEnd('\\') + "\\";
        if ((k + "\\").StartsWith(v, StringComparison.OrdinalIgnoreCase) || v.StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase)) throw new KurHatasi("Alachemin'in ayarları bu klasörde durur:\n" + v + "\n\nBaşka bir klasör seç.");
        return this with { Program = k };
    }

    static Yerler Ilk()
    {
        if (Ortam("ALACHEMIN_KUR_KOK") is { } kok)
        {
            kok = Path.GetFullPath(kok);
            return new(Path.Combine(kok, "Program"), Ortam("ALACHEMIN_DATA") ?? Path.Combine(kok, "Veri"), Path.Combine(kok, "Masaustu"), Path.Combine(kok, "Baslat"), Path.Combine(kok, "kayit.dat")) { EskiProgram = Path.Combine(kok, "EskiProgram"), VeriSilinir = Ortam("ALACHEMIN_DATA") is null };
        }
        static string K(Environment.SpecialFolder k) => Environment.GetFolderPath(k);
        var yerel = K(Environment.SpecialFolder.LocalApplicationData);
        var sabit = Path.Combine(K(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned");
        return new(Uygulama.ProgramFiles, Ortam("ALACHEMIN_DATA") ?? Path.Combine(yerel, "Alachemin"), K(Environment.SpecialFolder.DesktopDirectory), K(Environment.SpecialFolder.Programs), null)
            { EskiProgram = Path.Combine(yerel, "Programs", "Alachemin"), Sabitler = [Path.Combine(sabit, "TaskBar"), Path.Combine(sabit, "StartMenu")], VeriSilinir = Ortam("ALACHEMIN_DATA") is null };
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int RegLoadAppKeyW(string dosya, out SafeRegistryHandle anahtar, int yetki, int secenek, int ayrilmis);
    public RegistryKey KayitAc()
    {
        if (KayitDosyasi is null) return RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
        Directory.CreateDirectory(Path.GetDirectoryName(KayitDosyasi)!);
        return RegLoadAppKeyW(KayitDosyasi, out var h, 0xF003F, 0, 0) is var s && s == 0 ? RegistryKey.FromHandle(h) : throw new Win32Exception(s);
    }
}

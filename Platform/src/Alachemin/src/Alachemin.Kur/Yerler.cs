using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Alachemin.Kur;

/// <summary>Beklenen hata: kullanıcıya gösterilen ileti ve çıkış kodu (1 kurulamadı, 3 kurulu olan daha yeni).</summary>
sealed class KurHatasi(string ileti, int kod = 1) : Exception(ileti) { public int Kod => kod; }

/// <summary>
/// Kurulan yerler. Hepsi kullanıcının kendi hesabındadır, yönetici izni istenmez. Veri klasörüne yalnız olmayan güncellemenin nedeni yazılır; kaldırınca da durur.
/// Deneme: ALACHEMIN_KUR_KOK verilirse bütün klasörler ve ayrı kayıt dosyası onun altındadır; gerçek kayıt defterine yazılmaz.
/// </summary>
sealed record Yerler(string Program, string Veri, string Masaustu, string Baslat, string? KayitDosyasi)
{
    public const string ExeAdi = "Alachemin.exe", KaldiriciAdi = "Alachemin.Kur.exe", KisayolAdi = "Alachemin.lnk";
    public const string KaldirYolu = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Alachemin";
    public string Exe => Path.Combine(Program, ExeAdi);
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
        return k?.GetValue("InstallLocation") is string { Length: > 0 } p && (File.Exists(Path.Combine(p, ExeAdi)) || File.Exists(Path.Combine(p + ".eski", ExeAdi))) ? y with { Program = p } : y;
    }

    /// <summary>Kullanıcının seçtiği yer. Ayarların durduğu klasör ve onun içi olmaz: kaldırınca ayarlar da giderdi.</summary>
    public Yerler Sec(string secilen)
    {
        var k = KlasorKurali.Uygula(secilen, "Alachemin", ExeAdi); var v = Path.GetFullPath(Veri).TrimEnd('\\') + "\\";
        if ((k + "\\").StartsWith(v, StringComparison.OrdinalIgnoreCase) || v.StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase)) throw new KurHatasi("Alachemin'in ayarları bu klasörde durur:\n" + v + "\n\nBaşka bir klasör seç.");
        return this with { Program = k };
    }

    static Yerler Ilk()
    {
        if (Ortam("ALACHEMIN_KUR_KOK") is { } kok)
        {
            kok = Path.GetFullPath(kok);
            return new(Path.Combine(kok, "Program"), Ortam("ALACHEMIN_DATA") ?? Path.Combine(kok, "Veri"), Path.Combine(kok, "Masaustu"), Path.Combine(kok, "Baslat"), Path.Combine(kok, "kayit.dat"));
        }
        static string K(Environment.SpecialFolder k) => Environment.GetFolderPath(k);
        var yerel = K(Environment.SpecialFolder.LocalApplicationData);
        return new(Path.Combine(yerel, "Programs", "Alachemin"), Ortam("ALACHEMIN_DATA") ?? Path.Combine(yerel, "Alachemin"), K(Environment.SpecialFolder.DesktopDirectory), K(Environment.SpecialFolder.Programs), null);
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int RegLoadAppKeyW(string dosya, out SafeRegistryHandle anahtar, int yetki, int secenek, int ayrilmis);
    public RegistryKey KayitAc()
    {
        if (KayitDosyasi is null) return RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
        Directory.CreateDirectory(Path.GetDirectoryName(KayitDosyasi)!);
        return RegLoadAppKeyW(KayitDosyasi, out var h, 0xF003F, 0, 0) is var s && s == 0 ? RegistryKey.FromHandle(h) : throw new Win32Exception(s);
    }
}

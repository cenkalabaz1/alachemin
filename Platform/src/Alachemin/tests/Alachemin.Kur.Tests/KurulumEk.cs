using System.IO.Compression;
using Alachemin.Core.Update;
using Alachemin.Kur;
using Alachemin.Core.Models;
using KurOrtak;

namespace Alachemin.Kur.Tests;

/// <summary>Yarıda kalan, birlikte çalışan ve kaldırıcısı kalmış kurulumlar.</summary>
public sealed class KurulumEk : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "alachemin-kurek-" + Guid.NewGuid().ToString("N"));
    private readonly Yerler _yer;
    private readonly Kurulum _k;

    public KurulumEk()
    {
        _yer = new(Path.Combine(_root, "Program"), Path.Combine(_root, "Veri"), Path.Combine(_root, "Masaustu"), Path.Combine(_root, "Baslat"), Path.Combine(_root, "kayit.dat"));
        _k = new(_yer) { Calisir = _ => true };
    }

    public void Dispose() { GC.Collect(); GC.WaitForPendingFinalizers(); try { Directory.Delete(_root, true); } catch (IOException) { } }

    private static MemoryStream Zip(string icerik)
    {
        var m = new MemoryStream();
        using (var z = new ZipArchive(m, ZipArchiveMode.Create, true)) { using var w = new StreamWriter(z.CreateEntry(Yerler.ExeAdi).Open()); w.Write(icerik); }
        m.Position = 0;
        return m;
    }

    [Fact]
    public void Older_setup_is_refused_after_an_interrupted_update()
    {
        _k.Kur(Zip("yeni"), "1.0.3", false);
        Directory.Move(_yer.Program, _yer.Program + ".eski");
        Assert.Equal(3, Assert.Throws<KurHatasi>(() => _k.Kur(Zip("eski"), "1.0.2", false)).Kod);
        Assert.Equal("yeni", File.ReadAllText(_yer.Exe));
    }

    [Fact]
    public void Chosen_folder_is_checked_and_remembered()
    {
        Assert.Contains("ayarları", Assert.Throws<KurHatasi>(() => _yer.Sec(Path.Combine(_root, "Veri"))).Message);
        var dolu = Path.Combine(_root, "dolu", "Alachemin"); Directory.CreateDirectory(dolu); File.WriteAllText(Path.Combine(dolu, "benim.txt"), "x");
        Assert.Contains("başka dosyalar", Assert.Throws<KurHatasi>(() => _yer.Sec(Path.Combine(_root, "dolu"))).Message);
        var y = _yer.Sec(Path.Combine(_root, "yeni yer")); Assert.Equal(Path.Combine(_root, "yeni yer", "Alachemin"), y.Program);
        var k = new Kurulum(y) { Calisir = _ => true }; k.Kur(Zip("bir"), "1.0.1", false); Assert.Equal(y.Program, Yerler.Kayitli(_yer).Program);
        k.Kaldir(); Assert.False(Directory.Exists(y.Program)); Assert.Equal(_yer.Program, Yerler.Kayitli(_yer).Program);
    }

    [Fact]
    public void Empty_program_folder_does_not_block_recovery()
    {
        _k.Kur(Zip("bir"), "1.0.1", false);
        Directory.Move(_yer.Program, _yer.Program + ".eski");
        Directory.CreateDirectory(_yer.Program);
        _k.Kur(Zip("iki"), "1.0.2", false);
        Assert.Equal("iki", File.ReadAllText(_yer.Exe));
    }

    [Fact]
    public void Second_setup_running_at_the_same_time_is_refused()
    {
        _k.Kur(Zip("bir"), "1.0.1", false);
        using var baska = new Mutex(false, InstallSignals.SetupMutex(_yer.Program));
        baska.WaitOne();
        Exception? hata = null;
        var t = new Thread(() => hata = Record.Exception(() => _k.Kur(Zip("iki"), "1.0.2", false)));
        t.Start(); t.Join();
        baska.ReleaseMutex();
        Assert.IsType<KurHatasi>(hata);
        Assert.Equal("bir", File.ReadAllText(_yer.Exe));
        t = new Thread(() => hata = Record.Exception(() => _k.Kur(Zip("iki"), "1.0.2", false)));
        t.Start(); t.Join();
        Assert.Null(hata);
        Assert.Equal("iki", File.ReadAllText(_yer.Exe));
    }

    [Fact]
    public void Leftover_uninstaller_does_not_block_a_new_install()
    {
        Directory.CreateDirectory(_yer.Program);
        File.WriteAllText(_yer.Kaldirici, "x");
        _k.Kur(Zip("bir"), "1.0.1", false);
        Assert.Equal("bir", File.ReadAllText(_yer.Exe));
    }

    [Fact]
    public void Old_default_folder_moves_and_a_chosen_folder_stays()
    {
        var eski = Path.Combine(_root, "Programs", "Alachemin"); var sabit = Path.Combine(_root, "Sabit"); var ilk = _yer with { EskiProgram = eski, Sabitler = [sabit] };
        Kurulum K(Yerler y, bool calisir = true) => new(y) { Calisir = _ => calisir };
        Yerler Y() => Yerler.Kayitli(ilk);
        string Hedef(string k) => Kisayol.Hedef(Path.Combine(k, Yerler.KisayolAdi));
        object? Kayit(string ad) { using var k = _yer.KayitAc(); using var a = k.OpenSubKey(Yerler.KaldirYolu); return a?.GetValue(ad); }
        K(ilk with { Program = eski }).Kur(Zip("bir"), "1.0.6", true);
        Directory.CreateDirectory(sabit); File.Copy(Path.Combine(_yer.Baslat, Yerler.KisayolAdi), Path.Combine(sabit, Yerler.KisayolAdi)); File.WriteAllText(Path.Combine(_root, "Programs", "komsu.txt"), "x");
        Assert.Equal((_yer.Program, eski), (Y().Program, Y().Tasinacak)); Assert.Equal("1.0.6", K(Y()).KuruluSurum); Assert.True(K(Y()).MasaustuVar);

        // İzin verilmedi ya da yenisi çalışmadı: eski yer, kısayol ve kayıt olduğu gibi
        foreach (var k in new[] { new Kurulum(Y()) { IsAc = (_, _) => throw new AdimHatasi("Yönetici izni verilmedi.") }, K(Y(), false) })
        {
            Assert.Throws<KurHatasi>(() => k.Kur(Zip("iki"), "1.0.7", true)); Assert.Equal("bir", File.ReadAllText(Path.Combine(eski, Yerler.ExeAdi))); Assert.Equal(eski, Kayit("InstallLocation")); Assert.False(Directory.Exists(_yer.Program));
            foreach (var x in new[] { _yer.Baslat, _yer.Masaustu, sabit }) Assert.Equal(Path.Combine(eski, Yerler.ExeAdi), Hedef(x), ignoreCase: true);
        }
        K(Y()).Kur(Zip("iki"), "1.0.7", true);
        Assert.Equal("iki", File.ReadAllText(_yer.Exe)); Assert.False(Directory.Exists(eski)); Assert.True(File.Exists(Path.Combine(_root, "Programs", "komsu.txt"))); Assert.Equal(_yer.Program, Kayit("InstallLocation")); Assert.Equal("1.0.7", Kayit("DisplayVersion"));
        foreach (var x in new[] { _yer.Baslat, _yer.Masaustu, sabit }) Assert.Equal(_yer.Exe, Hedef(x), ignoreCase: true);

        K(Y()).Kaldir(); var secilen = Path.Combine(_root, "D", "Alachemin"); K(ilk with { Program = secilen }).Kur(Zip("bir"), "1.0.7", false); Assert.Equal((secilen, null), (Y().Program, Y().Tasinacak));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Data_and_models_are_deleted_separately_and_only_when_asked(bool veri, bool model)
    {
        string V(string ad) => Path.Combine(_yer.Veri, ad); string komsu = Path.Combine(_root, "Komsu", "x"), motor = Path.Combine(_yer.Motor, "opus", "m.onnx"), inen = V(Path.Combine("models", "a", "x.part"));
        _k.Kur(Zip("bir"), "1.0.1", false);
        foreach (var y in new[] { V("settings.json"), V(Path.Combine("secure", "a")), inen, motor, komsu }) { Directory.CreateDirectory(Path.GetDirectoryName(y)!); File.WriteAllText(y, "x"); }
        _k.Kaldir(veri, model);
        Assert.Equal(!veri, File.Exists(V("settings.json"))); Assert.Equal(!veri, File.Exists(V(Path.Combine("secure", "a")))); Assert.Equal(!model, File.Exists(motor)); Assert.Equal(!model, File.Exists(inen));
        Assert.False(File.Exists(_yer.Exe)); Assert.Equal(!model, Directory.Exists(_yer.Program)); Assert.Equal(!(veri && model), Directory.Exists(_yer.Veri)); Assert.True(File.Exists(komsu));
        if (!model) { _k.Kur(Zip("iki"), "1.0.2", false); Assert.True(File.Exists(motor)); }
    }

    /// <summary>Gerçek katalogdaki küçük dosyalar yok; büyükler yerine boyu tutan, özeti tutmayan dosya konur.</summary>
    [Fact]
    public void Only_catalogue_content_enters_the_model_folder_and_rejected_files_stay()
    {
        Assert.Equal(ModelSpec.All.Sum(m => m.Files.Count), Yerler.Uygulama.Parcalar.Length); Assert.All(Yerler.Uygulama.Parcalar, x => Assert.Matches("^[0-9a-f]{64}$", x.Sha256)); // özeti olmayan model kataloğa giremez
        var m = ModelSpec.OpusMtEnTr; var inen = Path.Combine(_yer.Inen, m.Id, "config.json"); void Yaz() { Directory.CreateDirectory(Path.GetDirectoryName(inen)!); File.WriteAllBytes(inen, new byte[1099]); }
        Yaz(); _k.Kur(Zip("bir"), "1.0.1", false); // doğrulanmayan eski model kurulumu bozmaz, taşınmaz, silinmez
        Assert.True(File.Exists(inen)); Assert.False(File.Exists(Path.Combine(_yer.Motor, m.Id, "config.json"))); Assert.Equal("1.0.1", _k.KuruluSurum);
        Assert.Throws<KurHatasi>(() => _k.MotorKoy(m.Id)); Assert.Throws<KurHatasi>(() => _k.MotorKoy("..")); Assert.Throws<KurHatasi>(() => _k.MotorSil("..\\ui")); Assert.True(File.Exists(_yer.Exe)); Assert.False(Directory.Exists(_yer.Motor));
    }

    [Fact]
    public void Data_folder_moved_elsewhere_by_the_user_is_never_deleted()
    {
        Directory.CreateDirectory(_yer.Veri); File.WriteAllText(Path.Combine(_yer.Veri, "x"), "x"); var k = new Kurulum(_yer with { VeriSilinir = false }) { Calisir = _ => true };
        k.Kur(Zip("bir"), "1.0.1", false); k.Kaldir(true, true); Assert.True(File.Exists(Path.Combine(_yer.Veri, "x")));
    }
}

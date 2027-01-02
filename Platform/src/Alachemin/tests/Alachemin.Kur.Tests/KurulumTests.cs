using System.IO.Compression;
using Alachemin.Core.Update;
using Alachemin.Kur;

namespace Alachemin.Kur.Tests;

/// <summary>Kurma, üstüne kurma, geri alma ve kaldırma; hepsi geçici klasörde ve ayrı kayıt dosyasında.</summary>
public sealed class KurulumTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "alachemin-kur-" + Guid.NewGuid().ToString("N"));
    private readonly Yerler _yer;
    private readonly Kurulum _k;

    public KurulumTests()
    {
        _yer = new(Path.Combine(_root, "Program"), Path.Combine(_root, "Veri"), Path.Combine(_root, "Masaustu"), Path.Combine(_root, "Baslat"), Path.Combine(_root, "kayit.dat"));
        _k = new(_yer) { Calisir = _ => true };
        Directory.CreateDirectory(_yer.Veri);
        File.WriteAllText(Path.Combine(_yer.Veri, "settings.json"), "ayar");
    }

    public void Dispose() { GC.Collect(); GC.WaitForPendingFinalizers(); try { Directory.Delete(_root, true); } catch (IOException) { } }

    private static MemoryStream Zip(string icerik, string exe = Yerler.ExeAdi)
    {
        var m = new MemoryStream();
        using (var z = new ZipArchive(m, ZipArchiveMode.Create, true))
            foreach (var ad in new[] { exe, "ui/app.js" }) { using var w = new StreamWriter(z.CreateEntry(ad).Open()); w.Write(icerik); }
        m.Position = 0;
        return m;
    }
    private string Exe => File.ReadAllText(_yer.Exe);
    private string Masaustu => Path.Combine(_yer.Masaustu, Yerler.KisayolAdi);
    private void VeriDurur() => Assert.Equal("ayar", File.ReadAllText(Path.Combine(_yer.Veri, "settings.json")));

    [Fact]
    public void Installs_updates_and_uninstalls_without_touching_data()
    {
        _k.Kur(Zip("bir"), "1.0.1", masaustu: true);
        Assert.Equal("bir", Exe);
        Assert.Equal("1.0.1", _k.KuruluSurum);
        Assert.Equal(_yer.Exe, Kisayol.Hedef(Masaustu), ignoreCase: true);
        Assert.True(_k.MasaustuVar);

        File.WriteAllText(Path.Combine(_yer.Program, "eski-dosya.dll"), "x");
        _k.Kur(Zip("iki"), "1.0.2", masaustu: false);
        Assert.Equal("iki", Exe);
        Assert.Equal("1.0.2", _k.KuruluSurum);
        Assert.False(File.Exists(Path.Combine(_yer.Program, "eski-dosya.dll")));
        Assert.False(Directory.Exists(_yer.Program + ".eski"));

        _k.Kaldir();
        Assert.False(Directory.Exists(_yer.Program));
        Assert.False(File.Exists(Masaustu));
        Assert.False(File.Exists(Path.Combine(_yer.Baslat, Yerler.KisayolAdi)));
        Assert.Null(_k.KuruluSurum);
        VeriDurur();
    }

    [Fact]
    public void Older_setup_is_refused_with_code_3()
    {
        _k.Kur(Zip("yeni"), "1.0.2", false);
        Assert.Equal(3, Assert.Throws<KurHatasi>(() => _k.Kur(Zip("eski"), "1.0.1", false)).Kod);
        Assert.Equal("yeni", Exe);
    }

    [Theory]
    [InlineData("eksik")]
    [InlineData("bozuk")]
    public void Broken_setup_keeps_the_old_version(string tur)
    {
        _k.Kur(Zip("bir"), "1.0.1", false);
        Assert.Throws<KurHatasi>(() => _k.Kur(tur == "eksik" ? Zip("iki", "baska.exe") : new MemoryStream(new byte[500]), "1.0.2", false));
        Assert.Equal("bir", Exe);
        Assert.Equal("1.0.1", _k.KuruluSurum);
        Assert.False(Directory.Exists(_yer.Program + ".yeni"));
    }

    [Fact]
    public void Failure_after_the_swap_restores_the_old_version()
    {
        _k.Kur(Zip("bir"), "1.0.1", false);
        File.WriteAllText(_yer.Masaustu, "klasör yerine dosya");   // kısayol yazılamaz
        Assert.Throws<KurHatasi>(() => _k.Kur(Zip("iki"), "1.0.2", masaustu: true));
        Assert.Equal("bir", Exe);
        Assert.Equal("1.0.1", _k.KuruluSurum);
    }

    [Fact]
    public void Interrupted_install_is_recovered()
    {
        _k.Kur(Zip("bir"), "1.0.1", false);
        Directory.Move(_yer.Program, _yer.Program + ".eski");   // yer değiştirirken elektrik kesildi
        _k.Kur(Zip("iki"), "1.0.2", false);
        Assert.Equal("iki", Exe);
        Assert.False(Directory.Exists(_yer.Program + ".eski"));
    }

    [Fact]
    public void Foreign_folder_and_foreign_shortcut_are_left_alone()
    {
        Directory.CreateDirectory(_yer.Program);
        File.WriteAllText(Path.Combine(_yer.Program, "baskasinin.txt"), "x");
        Assert.Throws<KurHatasi>(() => _k.Kur(Zip("bir"), "1.0.1", false));
        Assert.True(File.Exists(Path.Combine(_yer.Program, "baskasinin.txt")));
        Directory.Delete(_yer.Program, true);

        _k.Kur(Zip("bir"), "1.0.1", false);
        Kisayol.Yaz(Masaustu, Path.Combine(Environment.SystemDirectory, "notepad.exe"));
        _k.Kaldir();
        Assert.True(File.Exists(Masaustu));
    }

    [Fact]
    public async Task Running_program_is_asked_to_close()
    {
        _k.Kur(Zip("bir"), "1.0.1", false);
        using var olay = new EventWaitHandle(false, EventResetMode.ManualReset, InstallSignals.CloseEvent(_yer.Program));
        var acik = File.Open(_yer.Exe, FileMode.Open, FileAccess.Read, FileShare.Read);
        var kapanan = Task.Run(() => { var geldi = olay.WaitOne(20000); acik.Dispose(); return geldi; });
        Assert.True(_k.Acik);
        _k.Kur(Zip("iki"), "1.0.2", false);
        Assert.True(await kapanan);
        Assert.Equal("iki", Exe);
    }
}

using System.IO.Compression;
using Alachemin.Core.Update;
using Alachemin.Kur;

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
        _k = new(_yer);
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
        var k = new Kurulum(y); k.Kur(Zip("bir"), "1.0.1", false); Assert.Equal(y.Program, Yerler.Kayitli(_yer).Program);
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
}

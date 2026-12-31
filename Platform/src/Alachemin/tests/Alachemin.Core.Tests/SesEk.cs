using Alachemin.Core.Dubbing;

namespace Alachemin.Core.Tests;

public class SesEk
{
    /// <summary>Yalnız seçili pencerenin oturumunu gören, ama bütün oturumları bilen sahte karıştırıcı.</summary>
    private sealed class Mixer : IVolumeSessions
    {
        public Dictionary<string, float> Volumes { get; } = new() { ["oyun1"] = 0.8f, ["oyun2"] = 0.6f };
        public string Selected = "oyun1";
        public bool Broken;
        public IReadOnlyList<SessionVolume> Find() => FindAll().Where(s => s.Id == Selected).ToArray();
        public IReadOnlyList<SessionVolume> FindAll() =>
            Broken ? throw new InvalidOperationException("ses hizmeti yok") : Volumes.Select(p => new SessionVolume(p.Key, p.Value)).ToArray();
        public void Set(string id, float volume) => Volumes[id] = volume;
    }

    [Fact]
    public void KaynakPencereDegisinceEskiOyununSesiGeriGelir()
    {
        var m = new Mixer();
        var d = new GameDucker(m);
        d.Duck(50);
        Assert.Equal(0.4f, m.Volumes["oyun1"], 3);
        m.Selected = "oyun2";
        d.Restore();
        Assert.Equal(0.8f, m.Volumes["oyun1"], 3);
        Assert.Equal(0.6f, m.Volumes["oyun2"], 3);
    }

    [Fact]
    public void OturumlarOkunamazsaKayitSilinmez_SonraGeriYuklenir()
    {
        var path = Path.Combine(Path.GetTempPath(), "alachemin-ses-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var m = new Mixer();
            var d = new GameDucker(m, path);
            d.Duck(50);
            m.Broken = true;
            d.Restore();
            Assert.True(d.IsDucked);
            new GameDucker(m, path).RecoverFromDisk();
            Assert.True(File.Exists(path));
            m.Broken = false;
            d.Restore();
            Assert.False(d.IsDucked);
            Assert.Equal(0.8f, m.Volumes["oyun1"], 3);
            Assert.False(File.Exists(path));
        }
        finally { File.Delete(path); }
    }
}

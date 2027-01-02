using System.Text.Json.Nodes;
using Alachemin.Core.Account;

namespace Alachemin.Core.Tests;

public sealed class PersonalFilesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("alachemin-hesap-dosya").FullName;
    public void Dispose() => Directory.Delete(_dir, true);
    private void Put(string name, string json) => File.WriteAllText(Path.Combine(_dir, name), json);
    private bool Has(string name) => File.Exists(Path.Combine(_dir, name));

    [Fact]
    public void Gonderilen_geri_alininca_ayni_ve_bozuk_dosya_gitmez()
    {
        Put("gta-vi.json", """{"game":"GTA VI","terms":[{"source":"Lucia","target":""}]}"""); Put("bozuk.json", "{"); Put("Kötü ad.json", "{}");
        var sent = PersonalFiles.Read(_dir);
        Assert.Equal(["gta-vi"], sent.Select(p => p.Key));
        Put("gta-vi.json", "{}");
        Assert.False(PersonalFiles.Write(_dir, sent, removeMissing: true));
        Assert.True(JsonNode.DeepEquals(sent, PersonalFiles.Read(_dir)));
        Assert.True(Has("bozuk.json")); Assert.True(Has("Kötü ad.json"));
    }

    [Fact]
    public void Hesapta_olmayan_yalniz_baska_yerde_silindiyse_silinir_klasorden_cikilmaz()
    {
        Put("benim.json", "{}");
        Assert.True(PersonalFiles.Write(_dir, null, removeMissing: true)); Assert.True(Has("benim.json"));              // eski sürümün kaydı
        var acc = new JsonObject { ["../kacak"] = new JsonObject(), ["yeni"] = new JsonObject { ["a"] = 1 }, ["metin"] = "x" };
        Assert.True(PersonalFiles.Write(_dir, acc, removeMissing: false)); Assert.True(Has("benim.json")); Assert.True(Has("yeni.json"));
        Assert.False(File.Exists(Path.Combine(_dir, "..", "kacak.json"))); Assert.False(Has("metin.json"));
        Assert.False(PersonalFiles.Write(_dir, acc, removeMissing: true)); Assert.False(Has("benim.json"));
    }
}

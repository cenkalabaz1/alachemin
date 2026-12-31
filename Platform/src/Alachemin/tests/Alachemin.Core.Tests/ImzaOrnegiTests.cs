using Alachemin.Core.Update;
using Xunit;

namespace Alachemin.Core.Tests;

public class ImzaOrnegiTests
{
    /// <summary>Sabit imza örneği: hesap sunucusunun testinde de aynısı var. İmzalanan metin değişirse iki yan da kırılır.</summary>
    [Fact]
    public void Sabit_imza_ornegi()
    {
        using var k = UpdatePackage.ReadKey("MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEgl3cvaMTObwGQSFh0YKsUcoEwVtKraJFEjK2Fdv8XJfCWymwWf7K5mCLYvXC84LyFzBqCisCOsRn8+ph8sDL5g==")!;
        var json = "{\"surum\":\"1.0.1\",\"dosya\":\"Alachemin-Kur-1.0.1.exe\",\"boy\":1000,\"sha256\":\"" + new string('a', 64)
            + "\",\"tarih\":\"2026-12-25\",\"notlar\":[\"Örnek\"],\"imza\":\"MEYCIQClYqaPoPfgvUhaVa6laylQq0NCJ8yPZwimw0obpOIhNQIhAKS6tHRTMdlTjRoDQ8ggsReIviFbY8STK9mTNC41dxKw\"}";
        Assert.Equal(new Version(1, 0, 1), UpdatePackage.Read(System.Text.Encoding.UTF8.GetBytes(json), k)?.Version);
    }
}

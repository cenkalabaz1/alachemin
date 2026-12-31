using System.Security.Cryptography;
using System.Text;

namespace Alachemin.Core.Update;

/// <summary>Setup ile program arasındaki iki küçük sözleşme (setup bu dosyayı bağlantıyla derler).</summary>
public static class InstallSignals
{
    /// <summary>Setup'ın "kapan" olayı. Ada kurulum klasörü girer: başka klasördeki Alachemin kapanmaz.</summary>
    public static string CloseEvent(string programFolder) => Name("Kapat", programFolder);

    /// <summary>Aynı klasöre aynı anda tek kurulum ya da kaldırma.</summary>
    public static string SetupMutex(string programFolder) => Name("Kurulum", programFolder);

    /// <summary>Aynı veri klasörüyle tek program açık kalır; ikincisi <see cref="ShowEvent"/> ile açık olanı öne getirir.</summary>
    public static string RunningMutex(string dataFolder) => Name("Acik", dataFolder);
    public static string ShowEvent(string dataFolder) => Name("Goster", dataFolder);

    private static string Name(string kind, string folder) =>
        $@"Local\Alachemin.{kind}." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).ToLowerInvariant())))[..16];

    /// <summary>Kendiliğinden kurulum olmazsa setup nedenini veri klasöründeki bu dosyaya yazar; program açılınca gösterip siler.</summary>
    public const string FailureFile = "sonuc.txt";
}

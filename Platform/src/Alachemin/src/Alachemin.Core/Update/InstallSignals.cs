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

#if NETFRAMEWORK // setup .NET Framework 4.8 ile derlenir; adlar programdakiyle aynı çıkar
    private static string Name(string kind, string folder)
    {
        using var sha = SHA256.Create(); var full = Path.GetFullPath(folder); if (full.Length > 3) full = full.TrimEnd('\\', '/');
        return $@"Local\Alachemin.{kind}." + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(full.ToLowerInvariant()))).Replace("-", "").Substring(0, 16);
    }
#else
    private static string Name(string kind, string folder) =>
        $@"Local\Alachemin.{kind}." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).ToLowerInvariant())))[..16];
#endif

    /// <summary>Kendiliğinden kurulum olmazsa setup nedenini veri klasöründeki bu dosyaya yazar; program açılınca gösterip siler.</summary>
    public const string FailureFile = "sonuc.txt";
}

namespace Alachemin.Core.Output;

/// <summary>
/// Windows Güvenlik Duvarı kuralı (TV bağlantısı): uygulamanın TCP portuna, yalnız Özel ağ profilinde gelen bağlantıya izin.
/// Yalnız komut satırını üretir; çalıştırmayı (yönetici izniyle) uygulama yapar. Değerler sabit ve sayısaldır: dışarıdan metin girmez.
/// </summary>
public static class FirewallRule
{
    public static string NameFor(int port) => $"Alachemin TV {port}";

    /// <summary>"netsh" bağımsız değişkenleri: ekleme kuralı.</summary>
    public static string AddArguments(int port)
    {
        Check(port);
        return $"advfirewall firewall add rule name=\"{NameFor(port)}\" dir=in action=allow protocol=TCP localport={port} profile=private";
    }

    /// <summary>Kural zaten var mı diye sorgulayan (yönetici gerektirmeyen) bağımsız değişkenler; var ise çıkış kodu 0.</summary>
    public static string ShowArguments(int port)
    {
        Check(port);
        return $"advfirewall firewall show rule name=\"{NameFor(port)}\"";
    }

    private static void Check(int port)
    {
        if (port is < 1024 or > 65535) throw new ArgumentException("Port 1024–65535 arasında olmalı.");
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Alachemin.Core.Settings;

namespace Alachemin.Windows;

/// <summary>
/// Sırları Windows DPAPI (CurrentUser) ile şifreli tek dosyada tutar.
/// Ek entropi kuruluma özgü rastgele 32 bayttır (ayrı dosyada, o da DPAPI ile korunur); sabit bir dize değildir.
/// Dosya başka bir kullanıcıdan/makineden kopyalanırsa açılmaz ve boş sayılır.
/// </summary>
public sealed class DpapiSecretStore : ISecretStore
{
    private readonly string _path;
    private readonly string _entropyPath;
    private readonly object _gate = new();
    private Dictionary<string, string>? _cache;
    private bool _unreadable;

    public DpapiSecretStore(string folder)
    {
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, "secrets.bin");
        _entropyPath = Path.Combine(folder, "secrets.salt");
    }

    public string? Get(string name)
    {
        lock (_gate)
        {
            try { return Load().TryGetValue(name, out var v) ? v : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }   // önbelleğe alınmaz, sonraki okumada yeniden denenir
        }
    }

    public bool Has(string name) => !string.IsNullOrEmpty(Get(name));

    public void Set(string name, string? value)
    {
        lock (_gate)
        {
            // Okunamayan (o an kilitli) dosyanın üstüne yazılmaz: içindeki bütün anahtarlar giderdi. Hata çağırana çıkar.
            var all = new Dictionary<string, string>(Load(), StringComparer.Ordinal);
            if (_unreadable) KeepOld();
            if (string.IsNullOrEmpty(value)) all.Remove(name);
            else all[name] = value;
            var plain = JsonSerializer.SerializeToUtf8Bytes(all);
            var cipher = ProtectedData.Protect(plain, Entropy() ?? NewEntropy(), DataProtectionScope.CurrentUser);
            CryptographicOperations.ZeroMemory(plain);
            AtomicFile.Write(_path, cipher);
            _cache = all;
        }
    }

    /// <summary>Çözülemeyen eski dosyalar, yenisi yazılmadan önce .bad adıyla saklanır.</summary>
    private void KeepOld()
    {
        foreach (var file in new[] { _path, _entropyPath })
            if (File.Exists(file)) File.Copy(file, file + ".bad", overwrite: true);
        _unreadable = false;
    }

    private Dictionary<string, string> Load()
    {
        if (_cache is not null) return _cache;
        if (!File.Exists(_path)) return _cache = new(StringComparer.Ordinal);
        var cipher = AtomicFile.Read(_path);
        var entropy = Entropy();
        _cache = new(StringComparer.Ordinal);
        _unreadable = true;
        try
        {
            var plain = ProtectedData.Unprotect(cipher, entropy, DataProtectionScope.CurrentUser);
            _cache = JsonSerializer.Deserialize<Dictionary<string, string>>(plain) ?? _cache;
            _unreadable = false;
            CryptographicOperations.ZeroMemory(plain);
        }
        catch (Exception e) when (e is CryptographicException or JsonException)
        {
            // Başka kullanıcıya ait ya da bozuk: boş başla, eski dosyaya dokunma (kullanıcı geri yükleyebilir).
        }
        return _cache;
    }

    private byte[]? Entropy()
    {
        if (File.Exists(_entropyPath))
        {
            try
            {
                return ProtectedData.Unprotect(AtomicFile.Read(_entropyPath), null, DataProtectionScope.CurrentUser);
            }
            catch (CryptographicException) { }
        }
        return null;
    }

    private byte[] NewEntropy()
    {
        var fresh = RandomNumberGenerator.GetBytes(32);
        AtomicFile.Write(_entropyPath, ProtectedData.Protect(fresh, null, DataProtectionScope.CurrentUser));
        return fresh;
    }
}

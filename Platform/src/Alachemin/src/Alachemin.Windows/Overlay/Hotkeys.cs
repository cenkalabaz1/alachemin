using System.Runtime.InteropServices;

namespace Alachemin.Windows.Overlay;

/// <summary>Sistem geneli kısayol (oyun öndeyken de çalışır). Değiştirici bitleri <see cref="Alachemin.Core.Settings.HotkeyGesture"/> ile aynıdır.</summary>
public sealed record Hotkey(int Id, string Name, string Label, uint Modifiers, uint Key)
{
    public const uint Alt = 0x1, Control = 0x2, Shift = 0x4, Win = 0x8, NoRepeat = 0x4000;

    public string Display => new Alachemin.Core.Settings.HotkeyGesture(Modifiers, Key).ToString();
}

/// <summary>
/// RegisterHotKey sarmalayıcısı. Başka bir uygulama aynı tuşu almışsa kayıt başarısız olur;
/// bu durum <see cref="Failed"/> listesinde döner ve arayüzde gösterilir.
/// WM_HOTKEY iletisini pencerenin ileti döngüsü <see cref="TryHandle"/>'a iletmelidir.
/// </summary>
public sealed partial class HotkeyRegistry(IntPtr hwnd) : IDisposable
{
    public const int WM_HOTKEY = 0x0312;

    private readonly Dictionary<int, Hotkey> _registered = new();
    private readonly List<Hotkey> _failed = [];

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(IntPtr hwnd, int id);

    public event Action<Hotkey>? Pressed;

    public IReadOnlyCollection<Hotkey> Registered => _registered.Values;
    public IReadOnlyList<Hotkey> Failed => _failed;

    /// <param name="reportFailure">false: alınamazsa "başarısız" listesine eklenmez (geçici kısayollar).</param>
    public bool Register(Hotkey key, bool reportFailure = true)
    {
        if (RegisterHotKey(hwnd, key.Id, key.Modifiers | Hotkey.NoRepeat, key.Key))
        {
            _registered[key.Id] = key;
            return true;
        }
        if (reportFailure) _failed.Add(key);
        return false;
    }

    /// <summary>Tek kaydı kaldırır (geçici kısayol, ör. konumlandırma modunda Esc).</summary>
    public void Unregister(int id)
    {
        if (_registered.Remove(id)) UnregisterHotKey(hwnd, id);
    }

    /// <summary>Tüm kayıtları ve başarısız listesini temizler (kısayollar yeniden kurulurken ya da tuş yakalanırken).</summary>
    public void Clear()
    {
        foreach (var id in _registered.Keys) UnregisterHotKey(hwnd, id);
        _registered.Clear();
        _failed.Clear();
    }

    public bool TryHandle(int msg, IntPtr wParam)
    {
        if (msg != WM_HOTKEY || !_registered.TryGetValue((int)wParam, out var key)) return false;
        Pressed?.Invoke(key);
        return true;
    }

    public void Dispose() => Clear();
}

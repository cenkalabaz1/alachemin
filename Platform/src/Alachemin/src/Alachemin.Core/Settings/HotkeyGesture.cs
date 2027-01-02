namespace Alachemin.Core.Settings;

/// <summary>Kısayol eylemlerinin adları (settings.json'da anahtar olarak saklanır).</summary>
public static class HotkeyActions
{
    public const string Toggle = "toggle", Overlay = "overlay", Reset = "reset", Pause = "pause", ClickThrough = "clickthrough", Move = "move",
        Area1 = "area1", Area2 = "area2", Area3 = "area3", Screen = "screen", FreeArea = "freearea";

    /// <summary>Eylemler, arayüzde ve kayıtta görünme sırasıyla.</summary>
    public static readonly string[] All = [Toggle, Overlay, Reset, Pause, ClickThrough, Move, Area1, Area2, Area3, Screen, FreeArea];

    public static string Label(string action) => action switch
    {
        Toggle => "Çeviriyi başlat / durdur",
        Overlay => "Katmanı gizle / göster",
        Reset => "Bağlamı sıfırla",
        Pause => "Altyazıyı duraklat / sürdür",
        ClickThrough => "Tıklamalar geçsin aç / kapa",
        Move => "Katmanı konumlandır",
        Area1 => "Ek alan 1'i çevir",
        Area2 => "Ek alan 2'yi çevir",
        Area3 => "Ek alan 3'ü çevir",
        Screen => "Ekranı çevir",
        FreeArea => "Alan seçip çevir",
        _ => action,
    };

    /// <summary>
    /// Varsayılan tuş: Ctrl+Alt+harf, ek alanlarda Ctrl+Alt+F1–F3. Türkçe klavyede AltGr = Ctrl+Alt olduğundan ₺ (T), € (E) ve > £ # (1 2 3) yazdıran tuşlar,
    /// TabletDeck'in varsayılanları olduğundan G, P ve O kullanılmaz.
    /// </summary>
    public static string Default(string action) => action switch
    {
        Toggle => "Ctrl+Alt+B",
        Overlay => "Ctrl+Alt+H",
        Reset => "Ctrl+Alt+R",
        Pause => "Ctrl+Alt+D",
        ClickThrough => "Ctrl+Alt+C",
        Move => "Ctrl+Alt+K",
        Area1 => "Ctrl+Alt+F1",
        Area2 => "Ctrl+Alt+F2",
        Area3 => "Ctrl+Alt+F3",
        Screen => "Ctrl+Alt+F",
        FreeArea => "Ctrl+Alt+A",
        _ => "",
    };
}

/// <summary>
/// Sistem geneli tuş birleşimi: değiştirici bitleri (RegisterHotKey ile aynı: Alt=1, Ctrl=2, Shift=4, Win=8) + sanal tuş kodu.
/// "Ctrl+Alt+T" gibi metne çevrilir ve metinden okunur; arayüz tuşa basılınca aynı metni üretir.
/// </summary>
public readonly record struct HotkeyGesture(uint Modifiers, uint Key)
{
    public const uint Alt = 0x1, Control = 0x2, Shift = 0x4, Win = 0x8;

    private static readonly (string Name, uint Vk)[] Named =
    [
        ("Space", 0x20), ("Enter", 0x0D), ("Tab", 0x09), ("Backspace", 0x08), ("Insert", 0x2D), ("Delete", 0x2E),
        ("Home", 0x24), ("End", 0x23), ("PageUp", 0x21), ("PageDown", 0x22),
        ("Left", 0x25), ("Up", 0x26), ("Right", 0x27), ("Down", 0x28),
    ];

    /// <summary>Ctrl, Alt ya da Win içeriyor mu (Shift tek başına yazı yazarken tetiklenir; yetmez).</summary>
    public bool HasModifier => (Modifiers & (Control | Alt | Win)) != 0;

    public override string ToString()
    {
        var parts = new List<string>(4);
        if ((Modifiers & Control) != 0) parts.Add("Ctrl");
        if ((Modifiers & Alt) != 0) parts.Add("Alt");
        if ((Modifiers & Shift) != 0) parts.Add("Shift");
        if ((Modifiers & Win) != 0) parts.Add("Win");
        parts.Add(KeyName(Key));
        return string.Join("+", parts);
    }

    private static string KeyName(uint vk)
    {
        if (vk is >= 'A' and <= 'Z' or >= '0' and <= '9') return ((char)vk).ToString();
        if (vk is >= 0x70 and <= 0x87) return "F" + (vk - 0x6F);
        foreach (var (name, code) in Named) if (code == vk) return name;
        return "0x" + vk.ToString("X2");
    }

    /// <summary>"Ctrl+Alt+T" → birleşim. Tanınmayan tuş, tuşsuz ya da değiştiricisiz metin geçersizdir (null).</summary>
    public static HotkeyGesture? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        uint mods = 0;
        uint? key = null;
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries))
        {
            if (raw.Length == 0) return null;
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= Control; continue;
                case "alt": mods |= Alt; continue;
                case "shift": mods |= Shift; continue;
                case "win" or "windows": mods |= Win; continue;
            }
            if (key is not null) return null; // tek tuş
            key = ParseKey(raw);
            if (key is null) return null;
        }
        if (key is null) return null;
        var g = new HotkeyGesture(mods, key.Value);
        return g.HasModifier ? g : null;
    }

    private static uint? ParseKey(string name)
    {
        if (name.Length == 1)
        {
            var c = char.ToUpperInvariant(name[0]);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9') return c;
            return null;
        }
        if ((name[0] is 'F' or 'f') && int.TryParse(name.AsSpan(1), out var n) && n is >= 1 and <= 24) return (uint)(0x6F + n);
        foreach (var (nm, code) in Named) if (nm.Equals(name, StringComparison.OrdinalIgnoreCase)) return code;
        return null;
    }
}

/// <summary>Eylem → tuş eşlemesinin doğrulanması: geçersiz ya da çakışan tuşlar varsayılana döner.</summary>
public static class HotkeyMap
{
    public static Dictionary<string, string> Defaults() => HotkeyActions.All.ToDictionary(a => a, HotkeyActions.Default);

    /// <summary>1.0.6 ve öncesinin, 1.0.7'de değişen varsayılanları.</summary>
    private static readonly (string Action, string Old)[] OldDefaults =
        [(HotkeyActions.Toggle, "Ctrl+Alt+T"), (HotkeyActions.Pause, "Ctrl+Alt+P"), (HotkeyActions.Move, "Ctrl+Alt+O"), (HotkeyActions.Screen, "Ctrl+Alt+E"),
         (HotkeyActions.Area1, "Ctrl+Alt+1"), (HotkeyActions.Area2, "Ctrl+Alt+2"), (HotkeyActions.Area3, "Ctrl+Alt+3")];

    /// <summary>Eski varsayılanda kalan tuşları yenisine geçirir. Kullanıcının seçtiği tuşlara dokunmaz; yeni tuşu başka eyleme vermişse eskisi kalır.</summary>
    public static Dictionary<string, string> Upgrade(IReadOnlyDictionary<string, string>? saved)
    {
        var result = new Dictionary<string, string>(saved ?? new Dictionary<string, string>());
        foreach (var (action, old) in OldDefaults)
        {
            var next = HotkeyGesture.Parse(HotkeyActions.Default(action));
            if (result.TryGetValue(action, out var text) && HotkeyGesture.Parse(text) == HotkeyGesture.Parse(old)
                && !result.Any(p => p.Key != action && HotkeyGesture.Parse(p.Value) == next))
                result[action] = HotkeyActions.Default(action);
        }
        return result;
    }

    /// <summary>
    /// Kayıtlı eşlemeyi düzeltir: bilinmeyen eylem atılır; geçersiz/eksik tuş varsayılana döner; başka eylemin zaten
    /// kullandığı tuş varsayılana döner (o da doluysa eylem tuşsuz kalır = ""). Yazım biçimi kanonikleşir.
    /// </summary>
    public static Dictionary<string, string> Sanitize(IReadOnlyDictionary<string, string>? saved)
    {
        var result = new Dictionary<string, string>();
        var used = new HashSet<HotkeyGesture>();
        foreach (var action in HotkeyActions.All)
        {
            HotkeyGesture? g = null;
            if (saved is not null && saved.TryGetValue(action, out var text)) g = HotkeyGesture.Parse(text);
            if (g is null || used.Contains(g.Value)) g = HotkeyGesture.Parse(HotkeyActions.Default(action));
            if (g is null || !used.Add(g.Value)) { result[action] = ""; continue; }
            result[action] = g.Value.ToString();
        }
        return result;
    }

    /// <summary>
    /// <paramref name="action"/> için <paramref name="gestureText"/> atanabilir mi? Hata iletisi (Türkçe) ya da null.
    /// </summary>
    public static string? Check(IReadOnlyDictionary<string, string> current, string action, string gestureText)
    {
        if (!HotkeyActions.All.Contains(action)) return "Bilinmeyen eylem.";
        var g = HotkeyGesture.Parse(gestureText);
        if (g is null) return "Geçersiz tuş birleşimi: Ctrl, Alt ya da Win ile bir tuş birlikte olmalı.";
        foreach (var (other, text) in current)
            if (other != action && HotkeyGesture.Parse(text) == g)
                return $"Bu tuş zaten \"{HotkeyActions.Label(other)}\" eyleminde kullanılıyor.";
        return null;
    }
}

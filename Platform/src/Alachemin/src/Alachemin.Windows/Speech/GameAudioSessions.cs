using System.Diagnostics;
using System.Runtime.InteropServices;
using Alachemin.Core.Dubbing;

namespace Alachemin.Windows.Speech;

/// <summary>
/// Varsayılan oynatma cihazındaki, seçili oyunun süreçlerine ait ses oturumlarını okur/yazar (Core Audio:
/// IAudioSessionManager2 + ISimpleAudioVolume, COM birlikte çalışma; yeni paket yok). Yalnız oturumun kendi ses
/// seviyesine dokunur (Windows karıştırıcısındaki uygulama kaydırıcısı); sistem sesi, dublaj sesi ya da başka uygulamalar etkilenmez.
/// Süreç listesi null verilirse tüm oturumlar görünür (yalnız kurtarma için). Oyun, varsayılan cihazdan başka bir cihaza çalıyorsa bulunamaz (kısma uygulanmaz).
/// </summary>
public sealed class GameAudioSessions(Func<IReadOnlyCollection<int>?> processIds) : IVolumeSessions
{
    /// <summary>Pencere tutamacının süreci ile aynı uygulama adlı tüm süreçlerin kimlikleri (oyunlar sesi çoğu kez yardımcı süreçte çalar).</summary>
    public static IReadOnlyCollection<int> ProcessIdsOfWindow(long hwnd)
    {
        GetWindowThreadProcessId((IntPtr)hwnd, out var pid);
        if (pid == 0) return [];
        var ids = new HashSet<int> { (int)pid };
        try
        {
            var name = Process.GetProcessById((int)pid).ProcessName;
            foreach (var p in Process.GetProcessesByName(name))
            {
                ids.Add(p.Id);
                p.Dispose();
            }
        }
        catch (ArgumentException) { /* süreç kapanmış */ }
        catch (InvalidOperationException) { }
        return ids;
    }

    public IReadOnlyList<SessionVolume> Find() => Find(processIds()); // null = tüm oturumlar (çökme sonrası kurtarma)

    public IReadOnlyList<SessionVolume> FindAll() => Find(null);

    private static List<SessionVolume> Find(IReadOnlyCollection<int>? wanted)
    {
        var result = new List<SessionVolume>();
        if (wanted is { Count: 0 }) return result;
        foreach (var s in Enumerate())
        {
            try
            {
                if (s.Control2.GetProcessId(out var pid) != 0 || (wanted is not null && !wanted.Contains((int)pid))) continue;
                if (s.Control2.GetSessionInstanceIdentifier(out var id) != 0 || string.IsNullOrEmpty(id)) continue;
                if (s.Volume.GetMasterVolume(out var level) != 0) continue;
                result.Add(new SessionVolume(id, level));
            }
            finally { s.Release(); }
        }
        return result;
    }

    public void Set(string id, float volume)
    {
        foreach (var s in Enumerate())
        {
            try
            {
                if (s.Control2.GetSessionInstanceIdentifier(out var found) != 0 || found != id) continue;
                var context = Guid.Empty;
                var hr = s.Volume.SetMasterVolume(Math.Clamp(volume, 0f, 1f), ref context);
                if (hr != 0) throw new InvalidOperationException($"Ses seviyesi yazılamadı (0x{hr:X8}).");
                return;
            }
            finally { s.Release(); }
        }
    }

    private readonly record struct Session(IAudioSessionControl2 Control2, ISimpleAudioVolume Volume, object Raw)
    {
        public void Release()
        {
            try { Marshal.ReleaseComObject(Raw); } catch (ArgumentException) { }
        }
    }

    private static List<Session> Enumerate()
    {
        var list = new List<Session>();
        object? enumeratorObj = null;
        try
        {
            enumeratorObj = new MMDeviceEnumeratorCom();
            var enumerator = (IMMDeviceEnumerator)enumeratorObj;
            if (enumerator.GetDefaultAudioEndpoint(0 /* render */, 1 /* multimedia */, out var device) != 0) return list;
            var iid = typeof(IAudioSessionManager2).GUID;
            if (device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var managerObj) != 0) return list;
            var manager = (IAudioSessionManager2)managerObj;
            if (manager.GetSessionEnumerator(out var sessions) != 0) return list;
            if (sessions.GetCount(out var count) != 0) return list;
            for (var i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var control) != 0) continue;
                if (control is IAudioSessionControl2 c2 && control is ISimpleAudioVolume vol) list.Add(new Session(c2, vol, control));
                else Marshal.ReleaseComObject(control);
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            throw new InvalidOperationException("Windows ses oturumları okunamadı: " + e.Message, e);
        }
        finally
        {
            if (enumeratorObj is not null) Marshal.ReleaseComObject(enumeratorObj);
        }
        return list;
    }

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    // ---- Core Audio COM arayüzleri (yalnız kullanılan yöntemler anlamlı; sıra vtable sırasıdır) ----

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr audioSessionGuid, int streamFlags, out IntPtr sessionControl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr audioSessionGuid, int streamFlags, out IntPtr audioVolume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int sessionCount);
        [PreserveSig] int GetSession(int sessionCount, [MarshalAs(UnmanagedType.Interface)] out object session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        // IAudioSessionControl'dan gelen dokuz yöntem (vtable sırası korunur)
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        [PreserveSig] int GetGroupingParam(out Guid groupingParam);
        [PreserveSig] int SetGroupingParam(ref Guid groupingParam, ref Guid eventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr newNotifications);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr newNotifications);
        // IAudioSessionControl2
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint processId);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid eventContext);
        [PreserveSig] int GetMasterVolume(out float level);
    }
}

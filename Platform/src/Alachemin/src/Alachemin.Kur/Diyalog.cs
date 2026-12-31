using System.Runtime.InteropServices;

namespace Alachemin.Kur;

/// <summary>Windows'un kendi ileti penceresi (TaskDialog): başlık, açıklama, isteğe bağlı onay kutusu ve düğmeler.</summary>
static unsafe class Diyalog
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Dugme { public int No; public char* Yazi; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Ayar
    {
        public uint Boy; public nint Sahip, Ornek; public uint Bayrak, OrtakDugme; public char* Baslik; public nint Simge; public char* Ana, Icerik; public uint DugmeSayisi; public Dugme* Dugmeler; public int Varsayilan;
        public uint RadyoSayisi; public nint Radyolar; public int VarsayilanRadyo; public char* Onay, Ek, EkAc, EkKapa; public nint AltSimge; public char* Alt; public delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint, int> Geri; public nint GeriVeri; public uint En;
    }
    [DllImport("comctl32.dll")] static extern int TaskDialogIndirect(Ayar* a, out int dugme, nint radyo, out int onay);
    [DllImport("user32.dll")] static extern nint SendMessageW(nint w, uint m, nint a, nint b);
    [DllImport("kernel32.dll")] static extern nint GetModuleHandleW(nint ad);

    const uint Marquee = 0x400, GeriCagir = 0x1000, OnayIsaretli = 0x100;
    static Action? _is;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static int Olay(nint w, uint olay, nint a, nint b, nint veri)
    {
        if (olay == 0 && _is is { } yap) // TDN_CREATED: iş ayrı iş parçacığında sürer, bitince pencere kapanır
        {
            SendMessageW(w, 0x46B, 1, 40); // TDM_SET_PROGRESS_BAR_MARQUEE
            new Thread(() => { try { yap(); } finally { _is = null; SendMessageW(w, 0x466, 100, 0); } }).Start(); // TDM_CLICK_BUTTON
        }
        return olay == 2 && _is is not null ? 1 : 0; // iş sürerken kapanmaz
    }

    static (int Dugme, bool Onay) Ac(string ana, string icerik, string[] dugmeler, string? onay, bool onayli, bool bekle)
    {
        fixed (char* b = "Alachemin Kurulumu", an = ana, ic = icerik, on = onay)
        {
            var d = stackalloc Dugme[dugmeler.Length];
            for (var i = 0; i < dugmeler.Length; i++) d[i] = new() { No = 100 + i, Yazi = (char*)Marshal.StringToHGlobalUni(dugmeler[i]) };
            var a = new Ayar
            {
                Boy = (uint)sizeof(Ayar), Ornek = GetModuleHandleW(0), Bayrak = (onayli ? OnayIsaretli : 0) | (bekle ? Marquee | GeriCagir : 0) | 0x8 /* Esc ile kapanır */,
                Baslik = b, Simge = 32512, Ana = an, Icerik = ic, DugmeSayisi = (uint)dugmeler.Length, Dugmeler = d, Varsayilan = 100, Onay = on, Geri = bekle ? &Olay : null, En = 260
            };
            var s = TaskDialogIndirect(&a, out var basilan, 0, out var isaretli);
            for (var i = 0; i < dugmeler.Length; i++) Marshal.FreeHGlobal((nint)d[i].Yazi);
            Marshal.ThrowExceptionForHR(s);
            return (basilan - 100, isaretli != 0);
        }
    }

    /// <summary>Basılan düğme (0 ilki); pencere kapatıldıysa eksi.</summary>
    public static (int Dugme, bool Onay) Sor(string ana, string icerik, string[] dugmeler, string? onay = null, bool onayli = false) => Ac(ana, icerik, dugmeler, onay, onayli, false);

    /// <summary>İş bitene kadar ilerleme çubuklu pencere gösterir; işin hatasını çağırana verir.</summary>
    public static void Bekle(string ana, string icerik, Action yap)
    {
        Exception? hata = null;
        _is = () => { try { yap(); } catch (Exception e) { hata = e; } };
        Ac(ana, icerik, ["Bekle"], null, false, true);
        if (hata is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(hata).Throw();
    }
}

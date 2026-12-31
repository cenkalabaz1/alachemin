// Alachemin setup'ı ve kaldırıcısı.
//   Alachemin-Kur-<sürüm>.exe                        sorar, kurar ya da üstüne kurar
//   Alachemin-Kur-<sürüm>.exe --sessiz [--masaustu-yok]   sormadan
//   Alachemin-Kur-<sürüm>.exe --sessiz --guncelle    programın kendi güncellemesi: bitince programı açar; olmazsa eskisini açar, nedenini bırakır
//   Alachemin.Kur.exe --kaldir [--sessiz]            programı kaldırır; ayarlar durur
// Çıkış kodları: 0 tamam, 1 olmadı ya da vazgeçildi, 3 kurulu olan daha yeni.
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Alachemin.Core.Update;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

namespace Alachemin.Kur;

static class Program
{
    public static readonly string Surum = Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);
    [DllImport("kernel32.dll")] static extern bool AttachConsole(int surec);

    [STAThread]
    static int Main(string[] arg)
    {
        AttachConsole(-1);
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
        Console.SetError(new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true });
        bool sessiz = arg.Contains("--sessiz"), guncelle = arg.Contains("--guncelle");
        var yer = Yerler.Varsayilan(); var k = new Kurulum(yer);
        try
        {
            if (arg.Contains("--kaldir"))
            {
                if (!sessiz && Diyalog.Sor("Alachemin kaldırılsın mı?", "Ayarların, sözlüklerin ve indirdiğin modeller durur:\n" + yer.Veri, ["Kaldır", "Vazgeç"]).Dugme != 0) return 1;
                k.Kaldir(); Console.WriteLine("Alachemin kaldırıldı. Ayarlar duruyor: " + yer.Veri);
                if (!sessiz) Diyalog.Sor("Alachemin kaldırıldı", "Ayarların duruyor.", ["Kapat"]);
                k.KendiniSil(); // pencere uzun süre açık durduysa ilk silme bu dosyayı bekleyip bırakmıştır
                return 0;
            }
            using var zip = Assembly.GetExecutingAssembly().GetManifestResourceStream("program.zip") ?? throw new KurHatasi("Bu dosya yalnız kaldırır: --kaldir");
            var yeni = !k.Kurulu; var masaustu = !arg.Contains("--masaustu-yok") && (yeni || k.MasaustuVar);
            if (sessiz) k.Kur(zip, Surum, masaustu);
            else
            {
                var eski = k.KuruluSurum;
                var s = Diyalog.Sor(yeni ? $"Alachemin {Surum} kurulsun mu?" : $"Alachemin {Surum} sürümüne güncellensin mi?",
                    (yeni ? "" : $"Kurulu sürüm: {eski ?? "bilinmiyor"}. Ayarların durur.\n") + (k.Acik ? "Alachemin açık; kurarken kapatılır.\n" : "") + "Yalnız senin Windows hesabına kurulur, yönetici izni istenmez.\n\nKlasör: " + yer.Program,
                    [yeni ? "Kur" : "Güncelle", "Vazgeç"], "Masaüstüne kısayol koy", masaustu);
                if (s.Dugme != 0) return 1;
                Diyalog.Bekle("Alachemin kuruluyor", "Dosyalar kopyalanıyor.", () => k.Kur(zip, Surum, s.Onay));
                s = Diyalog.Sor($"Alachemin {Surum} kuruldu", "Başlat menüsünden açabilirsin.", ["Son"], "Alachemin'i şimdi aç", true);
                if (s.Onay) Ac(yer);
            }
            Console.WriteLine($"Alachemin {Surum} kuruldu: {yer.Program}");
            if (guncelle) Ac(yer);
            return 0;
        }
        catch (Exception e)
        {
            var ileti = e is KurHatasi ? e.Message : "Beklenmeyen hata: " + e.Message;
            Console.Error.WriteLine(ileti);
            if (guncelle)
            {
                try { var g = Path.Combine(yer.Veri, "updates"); Directory.CreateDirectory(g); File.WriteAllText(Path.Combine(g, InstallSignals.FailureFile), ileti); }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
                if (k.Kurulu && !k.Acik) Ac(yer);
            }
            else if (!sessiz) Diyalog.Sor(arg.Contains("--kaldir") ? "Kaldırılamadı" : "Kurulamadı", ileti, ["Kapat"]);
            return (e as KurHatasi)?.Kod ?? 1;
        }
    }

    static void Ac(Yerler yer) { try { Process.Start(new ProcessStartInfo(yer.Exe) { UseShellExecute = true, WorkingDirectory = yer.Program })?.Dispose(); } catch (System.ComponentModel.Win32Exception) { } }
}

// Alachemin setup'ı ve kaldırıcısı.
//   Alachemin-Kur-<sürüm>.exe                        sorar, kurar ya da üstüne kurar
//   Alachemin-Kur-<sürüm>.exe --sessiz [--masaustu-yok]   sormadan
//   Alachemin-Kur-<sürüm>.exe --sessiz --guncelle    programın kendi güncellemesi: bitince programı açar; olmazsa eskisini açar, nedenini bırakır
//                                                    (--bekliyor: program açık kalıp sonucu bekliyor; 1.0.6 ve öncesi setup'ı başlatıp kendisi kapanır)
//   Alachemin.Kur.exe --kaldir [--sessiz]            programı kaldırır; veri ve modeller durur. Sessizken silmek için ayrıca --veriyi-sil, --modelleri-sil
//   Alachemin.Kur.exe --motor-koy|--motor-sil <model>    programın indirdiği modeli yerine koyar ya da siler; hatayı stderr'e yazar
//   ... --yonetici <boru>                            Program Files adımı; setup ve kaldırıcı kendisi açar (KurOrtak.cs)
// Çıkış kodları: 0 tamam, 1 olmadı ya da vazgeçildi, 3 kurulu olan daha yeni.
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Alachemin.Core.Update;
using KurOrtak;

namespace Alachemin.Kur;

static class Program
{
    public static readonly string Surum = Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);
    [DllImport("kernel32.dll")] static extern bool AttachConsole(int surec);

    [STAThread]
    static int Main(string[] arg)
    {
        if (Yardimci.Istendi(arg)) return Yardimci.Calis(arg, Yerler.Uygulama, k => { using var z = Assembly.GetExecutingAssembly().GetManifestResourceStream("program.zip") ?? throw new AdimHatasi("Bu dosya yalnız kaldırır: --kaldir"); Kurulum.Doldur(z, k); });
        Environment.CurrentDirectory = Environment.SystemDirectory; // açtığımız programlar program klasörünü çalışma klasörü olarak devralıp kilitlemesin
        AttachConsole(-1); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
        Console.SetError(new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true });
        bool sessiz = arg.Contains("--sessiz"), guncelle = arg.Contains("--guncelle");
        var yer = Yerler.Varsayilan(); var k = new Kurulum(yer);
        try
        {
            if (yer.KayitDosyasi is null) Yetki.NormalKullanici();
            if (arg.Length == 2 && arg[0] is "--motor-koy" or "--motor-sil") { sessiz = true; if (arg[0] == "--motor-koy") k.MotorKoy(arg[1]); else k.MotorSil(arg[1]); return 0; }
            if (arg.Contains("--kaldir"))
            {
                if (sessiz) { k.Kaldir(arg.Contains("--veriyi-sil"), arg.Contains("--modelleri-sil")); Console.WriteLine("Alachemin kaldırıldı."); return 0; }
                Kutu veri = Kutu.Veri("ayarların, sözlüklerin, çeviri geçmişin ve kayıtlı anahtarların", "Giriş yaptıysan görünüm ayarların hesabından geri gelir; kalanı yalnız bu bilgisayardadır.", yer.Veri), motor = yer.VeriSilinir ? Kutu.Model(yer.Motor, yer.Inen) : Kutu.Model(yer.Motor);
                using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("simge.ico")!; using var simge = new System.Drawing.Icon(s);
                using var p = new KaldirPenceresi("Alachemin", simge, yer.VeriSilinir ? [veri, motor] : [motor], () => { k.Kaldir(veri.Secili, motor.Secili); return yer.VeriSilinir ? "" : "Verilerin başka bir klasöre alınmış; oraya dokunulmadı."; });
                Application.Run(p); return p.Bitti ? 0 : 1;
            }
            using var zip = Assembly.GetExecutingAssembly().GetManifestResourceStream("program.zip") ?? throw new KurHatasi("Bu dosya yalnız kaldırır: --kaldir");
            var yeni = !k.Kurulu; var masaustu = !arg.Contains("--masaustu-yok") && (yeni || k.MasaustuVar);
            if (sessiz) k.Kur(zip, Surum, masaustu);
            else
            {
                using var p = new Sihirbaz(Surum, yeni ? null : k.KuruluSurum ?? "?", yer.Program, zip.Length >> 20, masaustu, true, yer.Tasinacak,
                    s => { yer = yer.Sec(s); k = new Kurulum(yer); return yer.Program; }, (kisayol, _) => { using var z = Assembly.GetExecutingAssembly().GetManifestResourceStream("program.zip"); k.Kur(z, Surum, kisayol); });
                Application.Run(p); if (!p.Kuruldu) return 1;
                if (p.AcIstendi) Ac(Yerler.Varsayilan());
            }
            Console.WriteLine($"Alachemin {Surum} kuruldu: {yer.Program}");
            if (guncelle) Ac(Yerler.Varsayilan());
            return 0;
        }
        catch (Exception e)
        {
            var ileti = e is KurHatasi or AdimHatasi ? e.Message : "Beklenmeyen hata: " + e.Message;
            Console.Error.WriteLine(ileti);
            if (guncelle)
            {
                try { var g = Path.Combine(yer.Veri, "updates"); Directory.CreateDirectory(g); File.WriteAllText(Path.Combine(g, InstallSignals.FailureFile), ileti); }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
                // Kendisi kapanan eski sürüm tam kapansın; yoksa "açık" sanılıp yeniden açılmaz
                for (var i = 0; i < 50 && !arg.Contains("--bekliyor") && k.Acik; i++) Thread.Sleep(200);
                if (k.Kurulu && !k.Acik) Ac(Yerler.Varsayilan());
            }
            else if (!sessiz) MessageBox.Show(ileti, arg.Contains("--kaldir") ? "Kaldırılamadı" : "Kurulamadı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return (e as KurHatasi)?.Kod ?? 1;
        }
    }

    static void Ac(Yerler yer) { try { Process.Start(new ProcessStartInfo(yer.KuruluExe) { UseShellExecute = true, WorkingDirectory = yer.KuruluKlasor })?.Dispose(); } catch (System.ComponentModel.Win32Exception) { } }
}

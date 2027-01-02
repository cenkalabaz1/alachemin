using System.Security.Cryptography;
using System.Text.Json;
using Alachemin.Core.Packs;
using Alachemin.Core.Settings;
using Alachemin.Core.Translation;
using Alachemin.Windows;

namespace Alachemin.App;

/// <summary>
/// Oyun paketi dışa/içe aktarma. Paketler bu kurulumun anahtarıyla imzalanır; içe aktarmada yayıncı
/// ilk görüşte güvenilir listesine eklenir (TOFU) ve sonraki paketlerde "tanınan yayıncı" denir.
/// </summary>
public sealed class PackService(AppServices services)
{
    private PackContents? _pending;
    private string TrustFile => Path.Combine(AppPaths.Root, "trusted-publishers.json");

    private ECDsa Signer()
    {
        var key = ECDsa.Create();
        var stored = services.Secrets.Get(SecretNames.PackSigningKey);
        if (stored is not null)
        {
            key.ImportPkcs8PrivateKey(Convert.FromBase64String(stored), out _);
            return key;
        }
        key.Dispose();
        var fresh = GamePack.NewSigner();
        services.Secrets.Set(SecretNames.PackSigningKey, Convert.ToBase64String(fresh.ExportPkcs8PrivateKey()));
        return fresh;
    }

    public string MyFingerprint()
    {
        using var key = Signer();
        return GamePack.Fingerprint(key.ExportSubjectPublicKeyInfo());
    }

    private HashSet<string> Trusted()
    {
        try
        {
            return File.Exists(TrustFile)
                ? JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(TrustFile)) ?? []
                : [];
        }
        catch (JsonException) { return []; }
    }

    private void Trust(string fingerprint)
    {
        var set = Trusted();
        if (!set.Add(fingerprint)) return;
        Directory.CreateDirectory(AppPaths.Root);
        AtomicFile.Write(TrustFile, JsonSerializer.Serialize(set));
    }

    /// <returns>Kaydedilen dosya yolu ya da kullanıcı vazgeçtiyse null.</returns>
    public string? Export()
    {
        var s = services.Settings;
        var game = string.IsNullOrWhiteSpace(s.GameName) ? "Genel" : s.GameName;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Dil.T("Oyun paketini kaydet", "Save game pack"),
            FileName = Glossary.SlugOf(game) + GamePack.Extension,
            Filter = Dil.T("Alachemin paketi", "Alachemin pack") + $" (*{GamePack.Extension})|*{GamePack.Extension}",
            AddExtension = true,
        };
        if (dialog.ShowDialog() != true) return null;

        var manifest = new PackManifest(GamePack.FormatVersion, Glossary.SlugOf(game), $"{game} paketi", game, "1",
            "Alachemin kullanıcısı", DateTime.UtcNow);
        using var signer = Signer();
        using (var file = File.Create(dialog.FileName))
            GamePack.Write(file, manifest, services.Translation.Glossary.Terms,
                new PackSettings(s.SubtitleArea, string.IsNullOrWhiteSpace(s.ExtraInstruction) ? null : s.ExtraInstruction,
                    s.WithProfileSaved(s.GameName).Profiles[AppSettings.ProfileKey(s.GameName)] with { LastUsedUtc = null }), signer);
        Log.Info($"Paket dışa aktarıldı: {Path.GetFileName(dialog.FileName)}");
        return dialog.FileName;
    }

    /// <summary>Dosya seçtirir, paketi okur ve önizleme döner (henüz uygulamaz).</summary>
    public object? Open()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Dil.T("Oyun paketi seç", "Choose a game pack"),
            Filter = Dil.T("Alachemin paketi", "Alachemin pack") + $" (*{GamePack.Extension})|*{GamePack.Extension}",
        };
        if (dialog.ShowDialog() != true) return null;
        using var file = File.OpenRead(dialog.FileName);
        if (file.Length > 4 * 1024 * 1024) throw new InvalidOperationException("Paket çok büyük.");
        try { _pending = GamePack.Read(file); }
        catch (PackException e) { throw new InvalidOperationException(e.Message, e); }
        return Preview(_pending);
    }

    private object Preview(PackContents p) => new
    {
        p.Manifest.Name,
        p.Manifest.Game,
        p.Manifest.Version,
        p.Manifest.Created,
        terms = p.Glossary.Count,
        hasArea = p.Settings.SubtitleArea is not null,
        hasInstruction = !string.IsNullOrEmpty(p.Settings.ExtraInstruction),
        hasLook = p.Settings.Look is not null,
        signature = p.Signature.ToString(),
        fingerprint = p.PublisherFingerprint,
        known = p.PublisherFingerprint is not null && (Trusted().Contains(p.PublisherFingerprint) || p.PublisherFingerprint == MyFingerprint()),
    };

    /// <summary>Önizlenen paketi uygular: oyun adı, sözlük (mevcutla birleşir; paket kazanır), alan ve talimat.</summary>
    public void Apply(bool useArea, bool useInstruction, bool useLook = false)
    {
        var p = _pending ?? throw new InvalidOperationException("Önce bir paket seç.");
        if (p.Signature == PackSignature.Invalid) throw new InvalidOperationException("Paketin imzası bozuk; uygulanmadı.");
        _pending = null;

        var s = services.Settings;
        if (useLook && p.Settings.Look is { } look)
        {
            // Profil, oyun adıyla kütüphaneye yazılır; oyun zaten etkinse görünüm hemen uygulanır.
            // Kullanıcının o oyun için seçtiği pencere ve ekran korunur (paketten gelmez).
            var own = s.Profiles.GetValueOrDefault(AppSettings.ProfileKey(p.Manifest.Game));
            var profiles = new Dictionary<string, GameProfile>(s.Profiles)
            {
                [AppSettings.ProfileKey(p.Manifest.Game)] = look with
                {
                    Name = p.Manifest.Game, SourceWindowTitle = own?.SourceWindowTitle, SourceWindowProcess = own?.SourceWindowProcess, OverlayScreen = own?.OverlayScreen,
                },
            };
            s = s with { Profiles = profiles };
            if (AppSettings.ProfileKey(s.GameName) == AppSettings.ProfileKey(p.Manifest.Game))
                s = s with { Style = look.Style, Placement = look.Placement, OverlayScale = look.OverlayScale, SubtitleArea = look.SubtitleArea, CustomBand = look.CustomBand, ExtraRegions = Alachemin.Core.Pipeline.ExtraRegions.Sanitize(look.ExtraRegions) };
        }
        // Önce oyuna geçilir: alan geçişten önce yazılsaydı önceki oyunun profiline kaydolur, yeni oyunda da kaybolurdu.
        services.SaveSettings(s with { GameName = p.Manifest.Game });
        s = services.Settings;
        if (useArea && p.Settings.SubtitleArea is { } area) s = s with { SubtitleArea = area };
        if (useInstruction && p.Settings.ExtraInstruction is { } text) s = s with { ExtraInstruction = text };
        services.SaveSettings(s);

        var merged = services.Translation.Glossary.Terms.Concat(p.Glossary);
        services.SaveGlossary(new Glossary(merged));
        if (p.Signature == PackSignature.Valid && p.PublisherFingerprint is { } fp) Trust(fp);
        Log.Info($"Paket uygulandı: {p.Manifest.Name} ({p.Glossary.Count} terim, imza {p.Signature})");
    }
}

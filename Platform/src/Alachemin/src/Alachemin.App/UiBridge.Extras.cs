using System.Text.Json;
using System.Text.Json.Nodes;
using Alachemin.Core.Output;
using Alachemin.Core.Pipeline;
using Alachemin.Core.Settings;

namespace Alachemin.App;

// WP-I: küçük boşluklar (çeviri hızı, sayaçlar, QR, güvenlik duvarı, günlük kopyalama, oyun tahmini, geçmiş kaynağı, iş parçacığı sayısı).
public sealed partial class UiBridge
{
    /// <summary>Geçmiş satırı + kaynak etiketi (kalıp / önbellek / motor adı), Geçmiş sayfasındaki süzgeç için.</summary>
    private static object HistoryRow(HistoryEntry e) => new { e.Time, e.Speaker, e.Source, e.Target, e.Engine, e.Milliseconds, origin = HistorySource.Of(e) };

    /// <summary>Çeviri hızı (mod + Gelişmiş sürgüler): yalnız bu alan yazılır; çalışan oturuma hemen uygulanır.</summary>
    private object SetSpeed(JsonNode? payload)
    {
        var speed = payload.Deserialize<TranslationSpeed>(AppSettings.JsonOptions) ?? new TranslationSpeed();
        _services.SaveSettings(_services.Settings with { Speed = speed });
        return _services.Settings.Speed;
    }

    /// <summary>Çevrimdışı motor iş parçacığı sayısı (1–8); motor yeni sayıyla yeniden yüklenir.</summary>
    private object SetThreads(JsonNode? payload)
    {
        var n = payload?["value"]?.GetValue<int>() ?? _services.Settings.OfflineThreads;
        _services.SaveSettings(_services.Settings with { OfflineThreads = n });
        return new { value = _services.Settings.OfflineThreads };
    }

    private object StatsNow()
    {
        var s = _services.Stats.Snapshot(DateTime.UtcNow);
        return new { linesPerMinute = s.LinesPerMinute, averageMs = s.AverageMs, lastMs = s.LastMs, cacheHitPercent = s.CacheHitPercent, lines = s.Lines };
    }

    /// <summary>İstenen metin için QR (SVG). Adres anahtar içerebilir; yalnız arayüz "QR göster"e basınca istenir, saklanmaz.</summary>
    private static object MakeQr(JsonNode? payload)
    {
        var text = payload?["text"]?.GetValue<string>() ?? "";
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("QR için adres yok.");
        var qr = QrEncoder.Encode(text.Trim());
        return new { svg = qr.ToSvg(), version = qr.Version };
    }

    /// <summary>
    /// Güvenlik duvarı izni: yalnız Özel ağ profilinde, uygulamanın TCP portuna gelen bağlantı. Kural varsa dokunmaz; yoksa
    /// yönetici onaylı (UAC) bir netsh süreci çalıştırılır. Yalnız arayüzdeki onaylı düğme çağırır.
    /// </summary>
    private async Task<object?> AddFirewallRule()
    {
        var port = _services.Settings.ServerPort;
        var netsh = Path.Combine(Environment.SystemDirectory, "netsh.exe");
        return await Task.Run(() =>
        {
            if (RuleExists(netsh, port)) return new { ok = true, message = $"İzin zaten var ({FirewallRule.NameFor(port)}, Özel ağ)." };
            try
            {
                using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(netsh, FirewallRule.AddArguments(port))
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                });
                if (p is null) return new { ok = false, message = "İşlem başlatılamadı." };
                if (!p.WaitForExit(30000)) return new { ok = false, message = "İşlem 30 sn içinde bitmedi." };
            }
            catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223)
            {
                return new { ok = false, message = "Yönetici izni verilmedi; kural eklenmedi." };
            }
            var ok = RuleExists(netsh, port);
            Log.Info(ok ? $"Güvenlik duvarı kuralı eklendi: {FirewallRule.NameFor(port)}" : "Güvenlik duvarı kuralı eklenemedi");
            return new { ok, message = ok ? $"İzin eklendi ({FirewallRule.NameFor(port)}, yalnız Özel ağ)." : "Kural eklenemedi; yönetici penceresini onayladın mı?" };
        });
    }

    private static bool RuleExists(string netsh, int port)
    {
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(netsh, FirewallRule.ShowArguments(port))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            });
            if (p is null) return false;
            p.StandardOutput.ReadToEnd();
            return p.WaitForExit(8000) && p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>Günlüğün son ~300 satırını (anahtarlar maskeli) panoya koyar.</summary>
    private static object CopyLog()
    {
        static string Read(string path)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r = new StreamReader(fs, System.Text.Encoding.UTF8);
                return r.ReadToEnd();
            }
            catch (FileNotFoundException) { return ""; }
            catch (DirectoryNotFoundException) { return ""; }
        }
        var text = LogTail.Last(Read(Log.FilePath + ".1"), Read(Log.FilePath));
        if (text.Length == 0) throw new InvalidOperationException("Günlük henüz boş.");
        for (var attempt = 0; ; attempt++)
        {
            try { System.Windows.Clipboard.SetDataObject(text, true); break; }
            catch (System.Runtime.InteropServices.ExternalException) when (attempt < 4) { Thread.Sleep(60); }
            catch (System.Runtime.InteropServices.ExternalException) { throw new InvalidOperationException("Pano şu an başka bir uygulama tarafından kullanılıyor; tekrar dene."); }
        }
        return new { lines = text.Count(c => c == '\n') + 1 };
    }

    /// <summary>Oyun adı boşken kaynak pencereden öneri (asla kendiliğinden kaydedilmez).</summary>
    private object GameGuessInfo()
    {
        var s = _services.Settings;
        var w = _services.Capture.Selected;
        var suggestion = string.IsNullOrWhiteSpace(s.GameName) ? GameGuess.Suggest(w?.Title ?? s.SourceWindowTitle, w?.Process ?? s.SourceWindowProcess) : null;
        return new { suggestion, current = s.GameName };
    }

    /// <summary>Oyun adını kaydeder (profil/bağlam/sözlük geçişi SaveSettings'te olur).</summary>
    private object SetGame(JsonNode? payload)
    {
        var name = payload?["name"]?.GetValue<string>()?.Trim() ?? "";
        _services.SaveSettings(_services.Settings with { GameName = name });
        return new { settings = _services.Settings, glossary = GlossaryInfo() };
    }

    /// <summary>Kütüphane: kayıtlı oyun profilleri (genel profil hariç), son kullanılan önce. Etkin oyun güncel ayarlardan gösterilir.</summary>
    private object LibraryList()
    {
        var s = _services.Settings;
        var activeKey = AppSettings.ProfileKey(s.GameName);
        var items = new List<(bool Active, DateTime LastUsed, object Item)>();
        var keys = s.Profiles.Keys.Where(k => k.Length > 0).ToList();
        if (activeKey.Length > 0 && !keys.Contains(activeKey)) keys.Add(activeKey);
        foreach (var key in keys)
        {
            s.Profiles.TryGetValue(key, out var p);
            var active = key == activeKey;
            // Etkin oyunun profili oyun değişene kadar diske yazılmaz; güncel hali ayarlardan okunur.
            var style = active ? s.Style : p!.Style;
            var glossaryFile = Path.Combine(Alachemin.Windows.AppPaths.Glossaries, Alachemin.Core.Translation.Glossary.SlugOf(p?.Name ?? s.GameName) + ".json");
            items.Add((active, (active ? DateTime.UtcNow : p!.LastUsedUtc) ?? DateTime.MinValue, new
            {
                key,
                name = active ? s.GameName : p!.Name ?? key,
                active,
                lastUsed = active ? DateTime.UtcNow : p!.LastUsedUtc,
                placement = (active ? s.Placement : p!.Placement).ToString(),
                scale = active ? s.OverlayScale : p!.OverlayScale,
                frame = style.Frame && !style.BoxFullWidth,
                fixedSize = style.FixedSize,
                font = style.FontFamily,
                regions = (active ? s.ExtraRegions : p!.ExtraRegions)?.Count ?? 0,
                terms = active ? _services.Translation.Glossary.Terms.Count : Alachemin.Core.Translation.Glossary.Load(glossaryFile).Terms.Count,
            }));
        }
        var builtin = Alachemin.Core.Packs.BuiltInGlossaries.All.Select(g =>
        {
            // Hazır sözlüğün oyunu: kütüphanede o oyuna denk gelen ad varsa o, yoksa paketin adı.
            var game = g.Matches(s.GameName) ? s.GameName : s.Profiles.Values.Select(p => p.Name).FirstOrDefault(n => g.Matches(n)) ?? g.Game;
            var user = g.Matches(s.GameName) ? _services.Translation.Glossary
                : Alachemin.Core.Translation.Glossary.Load(Path.Combine(Alachemin.Windows.AppPaths.Glossaries, Alachemin.Core.Translation.Glossary.SlugOf(game) + ".json"));
            return new { id = g.Id, name = g.Name, game, version = g.Version, description = g.Description, terms = g.Terms.Count, installed = Alachemin.Core.Packs.BuiltInGlossaries.InstalledCount(user, g), origin = g.Origin, user = g.IsUser };
        }).ToList();
        return new { items = items.OrderByDescending(i => i.Active).ThenByDescending(i => i.LastUsed).Select(i => i.Item).ToList(), builtin, max = AppSettings.MaxProfiles };
    }

    /// <summary>Kütüphaneye yeni oyun ekler ve ona geçer: yeni profil genel profilden (yoksa mevcut görünümden) başlar.</summary>
    private object LibraryAdd(JsonNode? payload)
    {
        var name = payload?["name"]?.GetValue<string>()?.Trim() ?? "";
        if (name.Length == 0) throw new ArgumentException("Oyun adı yaz.");
        if (_services.Settings.Profiles.Count >= AppSettings.MaxProfiles && !_services.Settings.Profiles.ContainsKey(AppSettings.ProfileKey(name)))
            throw new InvalidOperationException($"Kütüphane dolu (en çok {AppSettings.MaxProfiles} oyun).");
        _services.SaveSettings(_services.Settings with { GameName = name });
        _services.SaveSettings(_services.Settings.WithProfileSaved(name));
        return new { settings = _services.Settings, library = LibraryList() };
    }

    /// <summary>
    /// Hazır sözlüğü kurar: o oyuna geçilir (kütüphanede aynı oyun başka adla varsa o ad), sözlüğe eksik terimler eklenir;
    /// kullanıcının kendi terimleri değişmez. Tekrar basılırsa yalnız yeni eklenen terimler gelir (güncelleme).
    /// </summary>
    private object LibraryInstall(JsonNode? payload)
    {
        var id = payload?["id"]?.GetValue<string>() ?? "";
        var pack = Alachemin.Core.Packs.BuiltInGlossaries.Find(id) ?? throw new ArgumentException("Bilinmeyen sözlük.");
        var s = _services.Settings;
        if (!pack.Matches(s.GameName))
        {
            var game = s.Profiles.Values.Select(p => p.Name).FirstOrDefault(n => pack.Matches(n)) ?? pack.Game;
            _services.SaveSettings(s with { GameName = game });
            _services.SaveSettings(_services.Settings.WithProfileSaved(game));
        }
        var before = _services.Translation.Glossary.Terms.Count;
        var merged = Alachemin.Core.Packs.BuiltInGlossaries.Merge(_services.Translation.Glossary, pack);
        _services.SaveGlossary(merged);
        return new { added = merged.Terms.Count - before, settings = _services.Settings, glossary = GlossaryInfo(), library = LibraryList() };
    }

    /// <summary>Tüm oyunların sözlükleri bir arada (Ayarlar → Sözlükler); etkin oyunun güncel hali bellekten.</summary>
    private object GlossaryAll()
    {
        var dir = Alachemin.Windows.AppPaths.Glossaries;
        var active = Path.GetFullPath(_services.GlossaryPath);
        var list = new List<object>();
        if (Directory.Exists(dir))
            foreach (var file in Directory.EnumerateFiles(dir, "*.json").Order())
            {
                var isActive = string.Equals(Path.GetFullPath(file), active, StringComparison.OrdinalIgnoreCase);
                var g = isActive ? (_services.Settings.GameName, _services.Translation.Glossary) : Alachemin.Core.Translation.Glossary.LoadWithGame(file);
                if (g is not { } x) continue;
                list.Add(new { game = x.Item1.Length > 0 ? x.Item1 : "Genel", active = isActive, terms = x.Item2.Terms });
            }
        return list;
    }

    /// <summary>Dosyadan kütüphane ekler (.json: kütüphane biçimi ya da sözlük dışa aktarımı). İptal edilirse null.</summary>
    private object? LibraryImportFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Dil.T("Sözlük kütüphanesi seç", "Choose a glossary library"), Filter = Dil.T("Sözlük kütüphanesi", "Glossary library") + " (*.json)|*.json" };
        if (dialog.ShowDialog() != true) return null;
        if (new FileInfo(dialog.FileName).Length > Alachemin.Core.Packs.BuiltInGlossaries.MaxBytes) throw new InvalidOperationException("Dosya çok büyük (en çok 1 MB).");
        return AddLibrary(File.ReadAllText(dialog.FileName), "Dosya");
    }

    /// <summary>Adresten kütüphane indirir (yalnız https, en çok 1 MB, 20 sn). İçerik yalnız veri olarak okunur.</summary>
    private async Task<object> LibraryImportUrlAsync(JsonNode? payload)
    {
        var raw = payload?["url"]?.GetValue<string>()?.Trim() ?? "";
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException("Geçerli bir https:// adresi yaz.");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var response = await AppServices.Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"Adres yanıt vermedi ({(int)response.StatusCode}).");
        if (response.Content.Headers.ContentLength > Alachemin.Core.Packs.BuiltInGlossaries.MaxBytes) throw new InvalidOperationException("Dosya çok büyük (en çok 1 MB).");
        await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
        var buffer = new byte[Alachemin.Core.Packs.BuiltInGlossaries.MaxBytes + 1];
        var total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(total), cts.Token)) > 0)
        {
            total += read;
            if (total > Alachemin.Core.Packs.BuiltInGlossaries.MaxBytes) throw new InvalidOperationException("Dosya çok büyük (en çok 1 MB).");
        }
        return AddLibrary(System.Text.Encoding.UTF8.GetString(buffer, 0, total), uri.GetLeftPart(UriPartial.Path));
    }

    private object AddLibrary(string json, string origin)
    {
        Alachemin.Core.Packs.BuiltInGlossary lib;
        try { lib = Alachemin.Core.Packs.BuiltInGlossaries.Parse(json, origin); }
        catch (Alachemin.Core.Packs.LibraryFormatException e) { throw new InvalidOperationException(e.Message, e); }
        Alachemin.Core.Packs.BuiltInGlossaries.SaveUser(lib);
        _services.LibrariesChanged();
        Log.Info($"Kütüphane eklendi: {lib.Name} ({lib.Terms.Count} terim, kaynak: {origin})");
        return new { added = new { lib.Id, lib.Name, lib.Game, terms = lib.Terms.Count }, library = LibraryList() };
    }

    private object LibraryRemove(JsonNode? payload)
    {
        var id = payload?["id"]?.GetValue<string>() ?? "";
        if (!Alachemin.Core.Packs.BuiltInGlossaries.RemoveUser(id)) throw new InvalidOperationException("Yalnız dışarıdan eklenen kütüphaneler kaldırılabilir.");
        _services.LibrariesChanged();
        return new { library = LibraryList() };
    }

    /// <summary>
    /// Hata raporu: tam rapor masaüstüne .txt olarak kaydedilir, GitHub sayfasında kısa özetle bildirim taslağı açılır.
    /// Uygulama hiçbir sunucuya bir şey göndermez; taslağı kullanıcı kendi hesabıyla gönderir.
    /// </summary>
    private object SendReport(JsonNode? payload)
    {
        var form = payload.Deserialize<Alachemin.Core.Support.BugReportForm>(AppSettings.JsonOptions) ?? throw new ArgumentException("Form boş.");
        if (Alachemin.Core.Support.BugReport.Validate(form) is { } problem) throw new ArgumentException(problem);
        var recent = _services.History.Snapshot().Take(15).Reverse() // en yeni 15 satır, eskiden yeniye
            .Select(e => $"{e.Time:HH:mm:ss} {(e.Speaker is { Length: > 0 } s ? s + ": " : "")}{e.Source}  →  {e.Target}").ToList();
        var context = new Alachemin.Core.Support.BugReportContext(AppServices.Version, Environment.OSVersion.VersionString,
            _services.Settings.GameName ?? "", _services.Translation.EngineName ?? "-", _services.Capture.Selected?.Title ?? "", recent, form.IncludeLog ? ReadLogTail(120) : "");
        if (!form.SaveFile)
        {
            // Görüş: dosya yazılmaz, yalnız taslak açılır.
            ExternalLinks.Open(Alachemin.Core.Support.BugReport.Draft(form, context));
            Log.Info("Görüş taslağı hazırlandı");
            return new { file = (string?)null };
        }
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var name = $"Alachemin-hata-{DateTime.Now:yyyyMMdd-HHmmss}.txt";
        var file = Path.Combine(desktop, name);
        File.WriteAllText(file, Alachemin.Core.Support.BugReport.Full(form, context));
        ExternalLinks.Open(Alachemin.Core.Support.BugReport.Draft(form, context));
        Log.Info("Hata raporu hazırlandı: " + name);
        return new { file };
    }

    private static string ReadLogTail(int lines)
    {
        try
        {
            if (!File.Exists(Log.FilePath)) return "";
            using var stream = new FileStream(Log.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return Alachemin.Core.Settings.LogTail.Last(reader.ReadToEnd(), lines);
        }
        catch (IOException) { return ""; }
    }

    private object UpdateInfoNow()
    {
        var u = _services.Updates.Updater;
        return new
        {
            version = AppServices.Version,
            enabled = u.Enabled,
            server = "GitHub",
            checkOnStart = _services.Settings.UpdateCheckOnStart,
            devBuild = UpdateService.IsDevBuild,
            offered = u.Offered is { } o ? new { version = o.Version.ToString(3), notes = string.Join('\n', o.Notes), size = o.Size } : null,
            ready = u.Ready?.Version.ToString(3),
        };
    }

    private static object? UpdateTransitionNow() => UpdateService.PendingTransition() is { } t ? new { from = t.From, to = t.To, notes = t.Notes } : null;

    private static object UpdateTransitionSeen()
    {
        UpdateService.ClearTransition();
        return new { ok = true };
    }

    private object SetUpdateCheck(JsonNode? payload)
    {
        _services.SaveSettings(_services.Settings with { UpdateCheckOnStart = payload?["checkOnStart"]?.GetValue<bool>() ?? _services.Settings.UpdateCheckOnStart });
        return UpdateInfoNow();
    }

    private async Task<object?> CheckUpdateAsync()
    {
        await _services.Updates.Updater.CheckAsync();
        return UpdateInfoNow();
    }

    private async Task<object?> DownloadUpdateAsync()
    {
        var last = -1;
        var progress = new Progress<double>(p => { var pct = (int)(p * 100); if (pct != last) { last = pct; Emit("update.progress", pct); } });
        await _services.Updates.Updater.DownloadAsync(progress);
        return UpdateInfoNow();
    }

    private async Task<object?> DeleteModelAsync(JsonNode? payload)
    {
        await _services.Models.DeleteAsync(payload?["id"]?.GetValue<string>() ?? "");
        return _services.Models.Info();
    }

    private async Task<object?> ApplyUpdateAsync()
    {
        await _services.Updates.ApplyAsync();
        return null;
    }

    private Alachemin.Core.Settings.BackupContents? _pendingBackup;

    /// <summary>Tam yedek: ayarlar + tüm oyun profilleri + sözlükler + eklenen kütüphaneler. Anahtarlar, modeller, geçmiş girmez.</summary>
    private object? ExportBackup()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Dil.T("Yedeği kaydet", "Save backup"),
            FileName = $"Alachemin-yedek-{DateTime.Now:yyyyMMdd}{Alachemin.Core.Settings.Backup.Extension}",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Filter = Dil.T("Alachemin yedeği", "Alachemin backup") + $" (*{Alachemin.Core.Settings.Backup.Extension})|*{Alachemin.Core.Settings.Backup.Extension}",
            AddExtension = true,
        };
        if (dialog.ShowDialog() != true) return null;
        var current = _services.Settings.WithProfileSaved(_services.Settings.GameName);
        var glossaries = ReadFolder(Alachemin.Windows.AppPaths.Glossaries);
        var libraries = ReadFolder(Alachemin.Windows.AppPaths.Libraries);
        using (var file = File.Create(dialog.FileName))
            Alachemin.Core.Settings.Backup.Write(file, AppServices.Version, current, glossaries, libraries);
        Log.Info($"Yedek kaydedildi: {Path.GetFileName(dialog.FileName)} ({current.Profiles.Count} profil, {glossaries.Count} sözlük, {libraries.Count} kütüphane)");
        return new { path = dialog.FileName, profiles = current.Profiles.Count, glossaries = glossaries.Count, libraries = libraries.Count };
    }

    private static Dictionary<string, string> ReadFolder(string folder)
    {
        var result = new Dictionary<string, string>();
        if (!Directory.Exists(folder)) return result;
        foreach (var f in Directory.EnumerateFiles(folder, "*.json"))
        {
            var slug = Path.GetFileNameWithoutExtension(f);
            if (!Alachemin.Core.Settings.Backup.IsSafeSlug(slug) || new FileInfo(f).Length > 1024 * 1024) continue;
            result[slug] = File.ReadAllText(f);
        }
        return result;
    }

    /// <summary>Yedek seçtirir ve özetini döner (henüz uygulamaz).</summary>
    private object? OpenBackup()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Dil.T("Yedek seç", "Choose a backup"),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Filter = Dil.T("Alachemin yedeği", "Alachemin backup") + $" (*{Alachemin.Core.Settings.Backup.Extension})|*{Alachemin.Core.Settings.Backup.Extension}",
        };
        if (dialog.ShowDialog() != true) return null;
        using var file = File.OpenRead(dialog.FileName);
        if (file.Length > 64L * 1024 * 1024) throw new InvalidOperationException("Yedek çok büyük.");
        try { _pendingBackup = Alachemin.Core.Settings.Backup.Read(file); }
        catch (Alachemin.Core.Settings.BackupException e) { throw new InvalidOperationException(e.Message, e); }
        var b = _pendingBackup;
        return new
        {
            file = Path.GetFileName(dialog.FileName),
            appVersion = b.AppVersion,
            created = b.Created,
            game = b.Settings.GameName,
            profiles = b.Settings.Profiles.Values.Select(p => p.Name ?? "Genel").ToArray(),
            glossaries = b.Glossaries.Count,
            libraries = b.Libraries.Count,
        };
    }

    /// <summary>Önizlenen yedeği uygular: ayarlar değişir, aynı adlı sözlük/kütüphane dosyaları üzerine yazılır, diğerleri kalır.</summary>
    private object ApplyBackup()
    {
        var b = _pendingBackup ?? throw new InvalidOperationException("Önce bir yedek seç.");
        _pendingBackup = null;
        if (_services.SessionRunning) _services.StopSession();
        WriteFolder(Alachemin.Windows.AppPaths.Glossaries, b.Glossaries);
        WriteFolder(Alachemin.Windows.AppPaths.Libraries, b.Libraries);
        _services.LibrariesChanged();
        _services.ReplaceSettings(b.Settings);
        Log.Info($"Yedek geri yüklendi ({b.Settings.Profiles.Count} profil, {b.Glossaries.Count} sözlük, {b.Libraries.Count} kütüphane)");
        return new { settings = _services.Settings, library = LibraryList() };
    }

    private static void WriteFolder(string folder, IReadOnlyDictionary<string, string> files)
    {
        if (files.Count == 0) return;
        Directory.CreateDirectory(folder);
        foreach (var (slug, json) in files)
        {
            if (!Alachemin.Core.Settings.Backup.IsSafeSlug(slug)) continue;
            AtomicFile.Write(Path.Combine(folder, slug + ".json"), json);
        }
    }

    private object ScreensList() => new
    {
        overlay = _services.Settings.OverlayScreen,
        screens = Alachemin.Windows.Overlay.Monitors.All().Select(m => new { m.Number, m.Primary, width = m.Bounds.Width, height = m.Bounds.Height }).ToArray(),
    };

    /// <summary>Her ekranın ortasında 3 sn büyük numara gösterir.</summary>
    private object IdentifyScreens()
    {
        _ui.BeginInvoke(ScreenBadges.ShowAll);
        return ScreensList();
    }

    private object SetOverlayScreen(JsonNode? payload)
    {
        var n = payload?["screen"]?.GetValue<int>() ?? 0;
        _services.SaveSettings((_services.Settings with { OverlayScreen = n }).WithProfileSaved(_services.Settings.GameName));
        return ScreensList();
    }

    /// <summary>
    /// Bellek kullanımı: uygulama süreci (çeviri modeli dahil, bellekte tutulan kısmı) + arayüz (WebView2 süreçleri).
    /// Model: etkin motorun adı ve diskteki dosya boyutu (bulut motorunda yok).
    /// </summary>
    private object Usage()
    {
        long app;
        using (var me = System.Diagnostics.Process.GetCurrentProcess()) { me.Refresh(); app = me.WorkingSet64; }
        long ui = 0;
        try
        {
            var ids = _ui.Invoke(() => _web.Environment.GetProcessInfos().Select(p => p.ProcessId).ToList());
            foreach (var id in ids)
            {
                try { using var p = System.Diagnostics.Process.GetProcessById(id); ui += p.WorkingSet64; } catch { /* süreç kapanmış olabilir */ }
            }
        }
        catch { /* arayüz süreçleri okunamazsa yalnız uygulama sayılır */ }
        var engine = _services.Translation.EngineName ?? "";
        var parts = engine.Split(':');
        var kind = parts[0];
        var name = parts.Length > 1 ? parts[1] : kind;
        // where: local = bu bilgisayarda (uygulamanın belleğinde), server = yerel/OpenAI uyumlu sunucu, cloud = bulut, none = model yok
        var where = engine.Length == 0 || name == "nomodel" ? "none" : kind == "offline" ? "local" : kind == "llm" ? "server" : "cloud";
        long modelBytes = 0;
        if (where == "local")
        {
            try
            {
                var models = new DirectoryInfo(Alachemin.Windows.AppPaths.Models);
                // Klasör adı motor adıyla birebir olmayabilir (opus-mt-en-tr ↔ opus-mt-tc-big-en-tr): önce tam, sonra ön ek.
                var dir = models.Exists ? models.GetDirectories().FirstOrDefault(d => d.Name == name)
                          ?? models.GetDirectories().FirstOrDefault(d => d.Name.StartsWith(name.Split('-')[0], StringComparison.OrdinalIgnoreCase)) : null;
                if (dir is not null) modelBytes = dir.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            }
            catch { /* boyut okunamazsa gösterilmez */ }
        }
        return new { appBytes = app, uiBytes = ui, totalBytes = app + ui, model = where == "none" ? null : name, where, modelBytes };
    }

    /// <summary>Profili siler. Etkin oyunsa oyun adı boşalır (genel profile dönülür).</summary>
    private object LibraryDelete(JsonNode? payload)
    {
        var key = payload?["key"]?.GetValue<string>() ?? "";
        if (AppSettings.ProfileKey(key).Length == 0) throw new ArgumentException("Genel profil silinemez.");
        var s = _services.Settings;
        if (AppSettings.ProfileKey(s.GameName) == AppSettings.ProfileKey(key))
        {
            _services.SaveSettings(s with { GameName = "" });
            s = _services.Settings;
        }
        _services.SaveSettings(s.WithoutProfile(key));
        return new { settings = _services.Settings, library = LibraryList() };
    }

    /// <summary>Ek alan listesi (en çok 3): doğrulanır, etkin oyun profiline de yazılır. Çalışan oturum yeni listeyi hemen kullanır.</summary>
    private object SetRegions(JsonNode? payload)
    {
        var list = payload?["regions"].Deserialize<List<Alachemin.Core.Pipeline.ExtraRegion>>(AppSettings.JsonOptions) ?? [];
        if (list.Count > Alachemin.Core.Pipeline.ExtraRegions.Max) throw new ArgumentException($"En çok {Alachemin.Core.Pipeline.ExtraRegions.Max} ek alan olabilir.");
        _services.SaveSettings((_services.Settings with { ExtraRegions = list }).WithProfileSaved(_services.Settings.GameName));
        return _services.Settings;
    }

    /// <summary>Düğmeyle başlatılan tek seferlik iş: yanıt hemen döner (alan seçimi uzun sürebilir); hata "quick.error" olayıyla gelir.</summary>
    private static object RunQuick(Task work)
    {
        _ = work;
        return new { started = true };
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Alachemin.Core.Settings;

namespace Alachemin.App;

/// <summary>
/// Arayüz (JS) ile uygulama (C#) arasındaki köprü.
/// İstek:  { id, type, payload }      Yanıt: { id, ok, result | error }
/// Olay (C# → JS): { event, data }
/// Sır değerleri JS'e asla geri gönderilmez; yalnız "var/yok" bilgisi gider.
/// </summary>
public sealed partial class UiBridge
{
    private readonly CoreWebView2 _web;
    private readonly AppServices _services;

    private readonly System.Windows.Threading.Dispatcher _ui;

    public UiBridge(CoreWebView2 web, AppServices services)
    {
        _web = web;
        _services = services;
        _ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        _web.WebMessageReceived += OnMessage;
        _services.Capture.StatusChanged += s => Emit("capture.status", DescribeCapture(s));
        _services.Capture.PreviewReady += url => Emit("preview", url);
        _services.Subtitle += s => Emit("subtitle", s);
        _services.SessionRunningChanged += _ => Emit("session", SessionState());
        _services.UiStateChanged += () => Emit("session", SessionState());
        _services.SettingsChangedByApp += s => Emit("settings.changed", s);
        _services.Notice += Emit;
        _services.History.Added += e => Emit("history.added", HistoryRow(e));
        _services.StatsChanged += () => Emit("stats", StatsNow());
        _services.Account.Changed += s => Emit("account", s);
    }

    /// <summary>Arayüze olay gönderir; hangi iş parçacığından çağrılırsa çağrılsın arayüz iş parçacığına geçer.</summary>
    public void Emit(string name, object? data)
    {
        var json = JsonSerializer.Serialize(new { @event = name, data }, AppSettings.JsonOptions);
        if (_ui.CheckAccess()) _web.PostWebMessageAsJson(json);
        else _ui.InvokeAsync(() => _web.PostWebMessageAsJson(json));
    }

    private object DescribeCapture(Alachemin.Core.Capture.CaptureStatus s) => new
    {
        state = s.State.ToString(),
        s.Method,
        s.Message,
        s.Width,
        s.Height,
        selected = _services.Capture.Selected?.Title,
    };

    private async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        // Yalnız kendi arayüzümüzden gelen mesajlar işlenir.
        if (!e.Source.StartsWith($"https://{MainWindow.UiHost}/", StringComparison.OrdinalIgnoreCase)) return;

        JsonNode? request;
        try { request = JsonNode.Parse(e.WebMessageAsJson); }
        catch (JsonException) { return; }

        var id = request?["id"]?.GetValue<int>() ?? 0;
        var type = request?["type"]?.GetValue<string>() ?? "";
        var payload = request?["payload"];
        try
        {
            var result = Handle(type, payload);
            if (result is Task<object?> pending) result = await pending;
            Reply(id, true, result, null);
        }
        // Yanıtsız kalan istek arayüzde düğmeyi sonsuza dek kilitler: her hataya yanıt verilir.
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Log.Warn($"Köprü isteği başarısız: {type}: {error.GetType().Name}: {error.Message}");
            Reply(id, false, null, Alachemin.Core.Support.UiError.Message(error));
        }
    }

    private object? Handle(string type, JsonNode? payload) => type switch
    {
        "app.info" => new { version = AppServices.Version, dataFolder = Alachemin.Windows.AppPaths.Root },
        "app.usage" => Usage(),
        "settings.get" => _services.Settings,
        "settings.save" => SaveSettings(payload),
        "secrets.status" => SecretStatus(),
        "secrets.set" => SetSecret(payload),
        "capture.windows" => Alachemin.Windows.Capture.WindowList.EnumerateWithScreens(),
        "screens.list" => ScreensList(),
        "screens.identify" => IdentifyScreens(),
        "screens.overlay" => SetOverlayScreen(payload),
        "capture.select" => SelectWindow(payload),
        "capture.status" => DescribeCapture(_services.Capture.Status),
        "preview.set" => SetPreview(payload),
        "area.set" => SetArea(payload),
        "reader.set" => SetReader(payload),
        "session.start" => StartSession(),
        "session.stop" => StopSession(),
        "session.state" => SessionState(),
        "session.reset" => ResetSession(),
        "health.state" => HealthState(),
        "health.reconnect" => Reconnect(),
        "logs.open" => OpenLogs(),
        "update.info" => UpdateInfoNow(),
        "update.setCheck" => SetUpdateCheck(payload),
        "update.check" => CheckUpdateAsync(),
        "update.download" => DownloadUpdateAsync(),
        "update.apply" => ApplyUpdateAsync(),
        "update.failure" => _services.Updates.TakeFailure(),
        "report.categories" => Alachemin.Core.Support.BugReport.Categories,
        "report.send" => SendReport(payload),
        "history.get" => _services.History.Snapshot().Select(HistoryRow).ToArray(),
        "history.clear" => ClearHistory(),
        "history.export" => ExportHistory(),
        "translate.test" => TestTranslate(payload),
        "eval.run" => RunEval(payload),
        "overlay.set" => SetOverlay(payload),
        "overlay.style" => SetOverlayStyle(payload),
        "overlay.layout" => OverlayLayoutNow(),
        "look.set" => SetLook(payload),
        "obs.info" => _services.Obs.Info(),
        "glossary.get" => GlossaryInfo(),
        "dub.info" => _services.Dubbing.InfoAsync(),
        "model.info" => _services.Models.Info(),
        "model.download" => StartModel(payload),
        "model.select" => ModelAction(payload, _services.Models.Select),
        "model.informal" => SetInformal(payload),
        "ui.set" => SetUi(payload),
        "model.delete" => DeleteModelAsync(payload),
        "model.cancel" => CancelModel(),
        "pack.export" => new { path = _services.Packs.Export() },
        "pack.open" => _services.Packs.Open(),
        "pack.apply" => ApplyPack(payload),
        "pack.me" => new { fingerprint = _services.Packs.MyFingerprint() },
        "dub.set" => SetDubbing(payload),
        "dub.test" => TestDubbing(payload),
        "dub.config" => SetDubbingConfig(payload),
        "glossary.save" => SaveGlossary(payload),
        "obs.set" => SetObs(payload),
        "obs.rotate" => RotateObs(),
        "tv.info" => _services.Obs.TvInfo(),
        "tv.set" => SetTv(payload),
        "tv.rotate" => RotateTv(),
        "session.pause" => SetPaused(payload),
        "demo.start" => StartDemo(),
        "overlay.clickthrough" => SetClickThrough(payload),
        "overlay.edit" => SetOverlayEdit(payload),
        "stream.set" => SetStream(payload),
        "tray.set" => SetTray(payload),
        "hotkeys.set" => SetHotkey(payload),
        "hotkeys.reset" => ResetHotkeys(payload),
        "hotkeys.suspend" => SuspendHotkeys(payload),
        "speed.set" => SetSpeed(payload),
        "threads.set" => SetThreads(payload),
        "stats.get" => StatsNow(),
        "qr.make" => MakeQr(payload),
        "firewall.add" => AddFirewallRule(),
        "log.copy" => CopyLog(),
        "game.guess" => GameGuessInfo(),
        "game.set" => SetGame(payload),
        "library.list" => LibraryList(),
        "library.add" => LibraryAdd(payload),
        "library.delete" => LibraryDelete(payload),
        "library.install" => LibraryInstall(payload),
        "library.importFile" => LibraryImportFile(),
        "library.importUrl" => LibraryImportUrlAsync(payload),
        "library.remove" => LibraryRemove(payload),
        "library.server" => Box(_services.Account.LibrariesAsync()),
        "library.serverGet" => Box(LibraryFromServerAsync(Str(payload, "id"))),
        "library.serverPut" => Box(_services.Account.PutLibraryAsync(LibraryJson(Str(payload, "id")))),
        "library.serverDelete" => Box(_services.Account.DeleteLibraryAsync(Str(payload, "id"))),
        "glossary.all" => GlossaryAll(),
        "regions.set" => SetRegions(payload),
        "quick.screen" => RunQuick(_services.Quick.ScreenTranslateAsync()),
        "quick.free" => RunQuick(_services.Quick.FreeAreaAsync()),
        "quick.area" => RunQuick(_services.Quick.ExtraAreaAsync(payload?["index"]?.GetValue<int>() ?? 0)),
        "account.ping" => Box(_services.Account.PingAsync()),
        "account.state" => _services.Account.Status(),
        "account.login" => Box(_services.Account.LoginAsync(Str(payload, "username"), Str(payload, "password"), payload?["remember"]?.GetValue<bool>() != false, Str(payload, "code"))),
        "account.register" => Box(_services.Account.RegisterAsync(Str(payload, "username"), Str(payload, "name"), Str(payload, "password"),
                                   Str(payload, "email"), payload?["consent"]?.GetValue<bool>() == true)),
        "account.forgot" => Box(_services.Account.ForgotAsync(Str(payload, "username"))),
        "account.reset" => Box(_services.Account.ResetAsync(Str(payload, "username"), Str(payload, "code"), Str(payload, "password"))),
        "account.logout" => Box(_services.Account.LogoutAsync()),
        "account.pull" => Box(_services.Account.PullAsync()),
        "account.push" => Box(_services.Account.PushAsync()),
        "account.delete" => Box(_services.Account.DeleteRemoteAsync()),
        "account.password" => Box(_services.Account.ChangePasswordAsync(Str(payload, "current"), Str(payload, "password"))),
        "account.sessions" => Box(_services.Account.SessionsAsync()),
        "account.sessionClose" => Box(_services.Account.CloseSessionAsync(Str(payload, "id"))),
        "account.twoStep" => Box(_services.Account.TwoStepAsync(Str(payload, "action"), Str(payload, "password"), Str(payload, "code"))),
        "account.export" => Box(ExportAccountAsync()),
        "account.close" => Box(_services.Account.CloseAccountAsync(Str(payload, "password"))),
        "account.server" => Box(_services.Account.SetServerAsync(Str(payload, "server"))),
        _ => throw new ArgumentException($"Bilinmeyen istek: {type}"),
    };

    private AppSettings SetArea(JsonNode? payload)
    {
        var area = payload.Deserialize<Alachemin.Core.Geometry.NormRect>(AppSettings.JsonOptions);
        // Seçilen alan, etkin oyun profiline de yazılır (oyun değişince geri gelir).
        _services.SaveSettings((_services.Settings with { SubtitleArea = area.Normalized() }).WithProfileSaved(_services.Settings.GameName));
        if (_readerHooked) _services.Reader.AreaChanged();
        return _services.Settings;
    }

    private object ClearHistory()
    {
        _services.History.Clear();
        _services.Translation.ForgetAll(); // diskteki çeviri önbelleği de geçmiş metni taşır
        return new { ok = true };
    }

    /// <summary>Geçmişi (eskiden yeniye) .txt olarak kaydeder; vazgeçilirse path null döner.</summary>
    private object ExportHistory()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Dil.T("Geçmişi dışa aktar", "Export history"),
            FileName = $"alachemin-gecmis-{DateTime.Now:yyyyMMdd-HHmm}.txt",
            Filter = Dil.T("Metin dosyası", "Text file") + " (*.txt)|*.txt",
            AddExtension = true,
        };
        if (dialog.ShowDialog() != true) return new { path = (string?)null };
        var lines = _services.History.Snapshot().Reverse().Select(e =>
        {
            var who = string.IsNullOrWhiteSpace(e.Speaker) ? "" : e.Speaker + ": ";
            return $"[{e.Time:yyyy-MM-dd HH:mm:ss}] {who}{e.Source}{Environment.NewLine}    -> {e.Target}";
        });
        File.WriteAllText(dialog.FileName, string.Join(Environment.NewLine, lines) + Environment.NewLine, new System.Text.UTF8Encoding(true));
        Log.Info($"Geçmiş dışa aktarıldı: {Path.GetFileName(dialog.FileName)}");
        return new { path = dialog.FileName };
    }

    /// <summary>Sunucudaki hesap verimi .json olarak kaydeder; vazgeçilirse path null döner.</summary>
    private async Task<object> ExportAccountAsync()
    {
        var json = await _services.Account.ExportAsync();
        var dialog = new Microsoft.Win32.SaveFileDialog { Title = Dil.T("Verilerimi indir", "Download my data"), FileName = "alachemin-verilerim.json", Filter = "JSON (*.json)|*.json", AddExtension = true };
        if (dialog.ShowDialog() != true) return new { path = (string?)null };
        await File.WriteAllTextAsync(dialog.FileName, json);
        return new { path = dialog.FileName };
    }

    private bool _readerHooked;

    private object SetReader(JsonNode? payload)
    {
        var on = payload?["on"]?.GetValue<bool>() ?? false;
        var reader = _services.Reader;
        if (!_readerHooked)
        {
            _readerHooked = true;
            reader.Read += (lines, reason, ms) => Emit("ocr.lines", new { lines, reason = reason.ToString(), ms });
        }
        if (on)
        {
            if (_services.Capture.Selected is null
                && Alachemin.Windows.Capture.WindowList.FindSaved(_services.Settings.SourceWindowTitle, _services.Settings.SourceWindowProcess) is { } saved)
                _services.Capture.Select(saved);
            if (_services.Capture.Selected is null) throw new InvalidOperationException("Önce bir pencere seç.");
            reader.Start();
        }
        else if (!_services.SessionRunning) reader.Stop(); // oturum açıksa okuma sürer
        return new { running = reader.IsRunning };
    }

    private object StartSession()
    {
        _services.StartSession();
        return SessionState();
    }

    private object StopSession()
    {
        _services.StopSession();
        return SessionState();
    }

    /// <summary>Ana sayfa kartları: güncel sağlık + önceki oturum çöktüyse bir kerelik bayrak (okununca tüketilir).</summary>
    private object HealthState()
    {
        var crashed = _services.CrashedLastTime;
        _services.CrashedLastTime = false;
        return new { crashed, logFolder = Alachemin.Windows.AppPaths.Logs, health = _services.Watchdog.CurrentHealth };
    }

    private object Reconnect()
    {
        _services.Reconnect();
        return DescribeCapture(_services.Capture.Status);
    }

    private static object OpenLogs()
    {
        var folder = Alachemin.Windows.AppPaths.Logs;
        Directory.CreateDirectory(folder);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        return new { folder };
    }

    private object ResetSession()
    {
        _services.ResetSession();
        return SessionState();
    }

    private object SessionState() => new
    {
        running = _services.SessionRunning,
        engine = _services.Translation.EngineName,
        current = _services.SessionRunning ? _services.Session.Current : Alachemin.Core.Pipeline.SubtitleState.Empty,
        overlay = _services.Overlay?.Enabled ?? _services.Settings.Outputs.HasFlag(OutputTargets.Overlay), // kısayol ayarı değiştirmeden gizleyebilir
        hotkeys = _services.HotkeyInfo(),
        paused = _services.Paused,
        demo = _services.DemoRunning,
        clickThrough = _services.Settings.OverlayClickThrough,
        editing = _services.Overlay?.Editing ?? false,
        streamWindow = _services.Settings.StreamWindow,
        streamBackground = _services.Settings.StreamBackground,
        minimizeToTray = _services.Settings.MinimizeToTray,
    };

    private object SetPaused(JsonNode? payload)
    {
        _services.SetPaused(payload?["on"]?.GetValue<bool>() ?? !_services.Paused);
        return SessionState();
    }

    private object StartDemo()
    {
        _services.StartDemo();
        return SessionState();
    }

    private object SetClickThrough(JsonNode? payload)
    {
        _services.SetClickThrough(payload?["on"]?.GetValue<bool>() ?? true);
        return SessionState();
    }

    private object SetOverlayEdit(JsonNode? payload)
    {
        var on = payload?["on"]?.GetValue<bool>() ?? true;
        if (on != (_services.Overlay?.Editing ?? false)) _services.ToggleOverlayEdit();
        return SessionState();
    }

    /// <summary>Yayın penceresi: aç/kapa ve zemin rengi (yeşil/mavi/siyah).</summary>
    private object SetStream(JsonNode? payload)
    {
        var s = _services.Settings;
        var bg = payload?["background"]?.GetValue<string>() ?? s.StreamBackground;
        if (!StreamChroma.IsKnown(bg)) throw new ArgumentException("Zemin rengi yeşil, mavi ya da siyah olmalı.");
        _services.SaveSettings(s with { StreamWindow = payload?["on"]?.GetValue<bool>() ?? s.StreamWindow, StreamBackground = bg });
        return SessionState();
    }

    private object SetTray(JsonNode? payload)
    {
        _services.SaveSettings(_services.Settings with { MinimizeToTray = payload?["on"]?.GetValue<bool>() ?? false });
        return SessionState();
    }

    private object SetHotkey(JsonNode? payload)
    {
        var action = payload?["action"]?.GetValue<string>() ?? "";
        var gesture = payload?["gesture"]?.GetValue<string>() ?? "";
        _services.SetShortcut(action, gesture);
        return _services.HotkeyInfo();
    }

    private object ResetHotkeys(JsonNode? payload)
    {
        _services.ResetShortcut(payload?["action"]?.GetValue<string>());
        return _services.HotkeyInfo();
    }

    /// <summary>Tuş yakalanırken kısayollar geçici bırakılır (basılan birleşim eylemi tetiklemesin); bitince geri alınır.</summary>
    private object SuspendHotkeys(JsonNode? payload)
    {
        if (payload?["on"]?.GetValue<bool>() ?? false) Shortcuts.Suspend(_services);
        else _services.RebindHotkeys();
        return _services.HotkeyInfo();
    }

    private async Task<object?> SetObs(JsonNode? payload)
    {
        var on = payload?["on"]?.GetValue<bool>() ?? false;
        var port = payload?["port"]?.GetValue<int>() ?? _services.Settings.ServerPort;
        if (port is < 1024 or > 65535) throw new ArgumentException("Port 1024–65535 arasında olmalı.");
        var outputs = on ? _services.Settings.Outputs | OutputTargets.Obs : _services.Settings.Outputs & ~OutputTargets.Obs;
        _services.SaveSettings(_services.Settings with { Outputs = outputs, ServerPort = port });
        await _services.Obs.RestartAsync();
        return _services.Obs.Info();
    }

    /// <summary>TV çıkışı = sunucuyu yerel ağa açmak. Kapatınca sunucu yeniden yalnız 127.0.0.1'i dinler.</summary>
    private async Task<object?> SetTv(JsonNode? payload)
    {
        var on = payload?["on"]?.GetValue<bool>() ?? false;
        var outputs = on ? _services.Settings.Outputs | OutputTargets.Tv : _services.Settings.Outputs & ~OutputTargets.Tv;
        _services.SaveSettings(_services.Settings with { Outputs = outputs, ServerLan = on });
        await _services.Obs.RestartAsync();
        Log.Info(on ? "Sunucu yerel ağa açıldı (TV)" : "Sunucu yerel ağa kapatıldı");
        return _services.Obs.TvInfo();
    }

    private async Task<object?> RotateTv()
    {
        await _services.Obs.RotateTvKeyAsync();
        return _services.Obs.TvInfo();
    }

    private async Task<object?> RotateObs()
    {
        await _services.Obs.RotateKeyAsync();
        Log.Info("OBS erişim anahtarı yenilendi");
        return _services.Obs.Info();
    }

    private bool _modelHooked;

    private void HookModel()
    {
        if (!_modelHooked) { _modelHooked = true; _services.Models.Changed += info => Emit("model", info); }
    }

    private object StartModel(JsonNode? payload)
    {
        HookModel();
        _services.Models.Start(payload?["id"]?.GetValue<string>() ?? "");
        return _services.Models.Info();
    }

    private object ModelAction(JsonNode? payload, Action<string> act)
    {
        HookModel();
        act(payload?["id"]?.GetValue<string>() ?? "");
        return _services.Models.Info();
    }

    /// <summary>Görünüm (tema/vurgu/yoğunluk) ve arayüz dili: yalnız bu alanlar yazılır, diğer ayarlara dokunulmaz.</summary>
    private AppSettings SetUi(JsonNode? payload)
    {
        var s = _services.Settings;
        _services.SaveSettings(s with
        {
            UiTheme = payload?["theme"]?.GetValue<string>() ?? s.UiTheme,
            UiAccent = payload?["accent"]?.GetValue<string>() ?? s.UiAccent,
            UiDensity = payload?["density"]?.GetValue<string>() ?? s.UiDensity,
            UiLanguage = payload?["language"]?.GetValue<string>() ?? s.UiLanguage,
        });
        return _services.Settings;
    }

    private object SetInformal(JsonNode? payload)
    {
        HookModel();
        _services.SaveSettings(_services.Settings with { InformalAddress = payload?["on"]?.GetValue<bool>() ?? true });
        _services.ModelChanged();
        return _services.Models.Info();
    }

    private object CancelModel()
    {
        _services.Models.Cancel();
        return _services.Models.Info();
    }

    private object ApplyPack(JsonNode? payload)
    {
        _services.Packs.Apply(payload?["area"]?.GetValue<bool>() ?? false, payload?["instruction"]?.GetValue<bool>() ?? false, payload?["look"]?.GetValue<bool>() ?? false);
        return new { settings = _services.Settings, glossary = GlossaryInfo() };
    }

    private object SetDubbing(JsonNode? payload)
    {
        var on = payload?["on"]?.GetValue<bool>() ?? false;
        if (on && !_services.Dubbing.Speaker.IsAvailable) throw new InvalidOperationException(_services.Dubbing.Speaker.UnavailableReason);
        _services.SaveSettings(_services.Settings with { Dubbing = on });
        if (!on) _services.Dubbing.Stop();
        return _services.Dubbing.InfoAsync();
    }

    private object SetDubbingConfig(JsonNode? payload)
    {
        var options = payload.Deserialize<DubbingSettings>(AppSettings.JsonOptions) ?? new DubbingSettings();
        _services.SaveSettings(_services.Settings with { DubbingOptions = options }); // SaveSettings düzeltir; hemen geçerli
        return _services.Dubbing.InfoAsync();
    }

    private object TestDubbing(JsonNode? payload)
    {
        var text = payload?["text"]?.GetValue<string>()?.Trim();
        if (string.IsNullOrEmpty(text)) text = "Merhaba, ben Alachemin. Altyazıları senin için okuyorum.";
        if (!_services.Dubbing.Speaker.IsAvailable) throw new InvalidOperationException(_services.Dubbing.Speaker.UnavailableReason);
        _services.Dubbing.Say(text.Length > 300 ? text[..300] : text);
        return _services.Dubbing.InfoAsync();
    }

    private object GlossaryInfo() => new
    {
        game = _services.Settings.GameName,
        file = Path.GetFileName(_services.GlossaryPath),
        terms = _services.Translation.Glossary.Terms,
        max = Alachemin.Core.Translation.Glossary.MaxTerms,
    };

    private object SaveGlossary(JsonNode? payload)
    {
        var terms = payload?["terms"].Deserialize<List<Alachemin.Core.Translation.GlossaryTerm>>(AppSettings.JsonOptions)
                    ?? throw new ArgumentException("Terim listesi boş.");
        if (terms.Count > Alachemin.Core.Translation.Glossary.MaxTerms) throw new ArgumentException($"En çok {Alachemin.Core.Translation.Glossary.MaxTerms} terim olabilir.");
        _services.SaveGlossary(new Alachemin.Core.Translation.Glossary(terms));
        return GlossaryInfo();
    }

    /// <summary>Katman yeri ve yazı ölçeği; yanıt önizlemedeki "Çeviri burada" kutusunun yeridir.</summary>
    private object SetOverlayStyle(JsonNode? payload)
    {
        var s = _services.Settings;
        var placement = Enum.TryParse<OverlayPlacement>(payload?["placement"]?.GetValue<string>(), out var p) ? p : s.Placement;
        var scale = payload?["scale"] is { } sc ? sc.GetValue<int>() : s.OverlayScale;
        _services.SaveSettings(s with { Placement = placement, OverlayScale = scale });
        return OverlayLayoutNow();
    }

    /// <summary>Altyazı görünümü ve gösterim süresi: yalnız bu iki alan yazılır (arayüzdeki ayar kopyası bayat olsa da diğerleri bozulmaz).</summary>
    private object SetLook(JsonNode? payload)
    {
        var s = _services.Settings;
        var style = payload?["style"].Deserialize<SubtitleStyle>(AppSettings.JsonOptions) ?? s.Style;
        var timing = payload?["timing"].Deserialize<DisplayTiming>(AppSettings.JsonOptions) ?? s.Timing;
        _services.SaveSettings(s with { Style = style, Timing = timing });
        return new { style = _services.Settings.Style, timing = _services.Settings.Timing };
    }

    private object OverlayLayoutNow()
    {
        var s = _services.Settings;
        var geometry = _services.Session.Current.Geometry;
        var l = Alachemin.Core.Pipeline.OverlayLayout.Compute(s.SubtitleArea, geometry, s.Placement, s.OverlayScale, s.CustomBand, s.Style.FixedSize, s.Style.MaxLines);
        return new { band = l.Band, lineHeight = l.LineHeight, anchor = l.Anchor.ToString(), measured = geometry is not null, placement = s.Placement.ToString(), scale = s.OverlayScale };
    }

    private object SetOverlay(JsonNode? payload)
    {
        var on = payload?["on"]?.GetValue<bool>() ?? false;
        var outputs = on ? _services.Settings.Outputs | OutputTargets.Overlay : _services.Settings.Outputs & ~OutputTargets.Overlay;
        _services.SaveSettings(_services.Settings with { Outputs = outputs });
        _services.OverlayEnabledChanged();
        return SessionState();
    }

    /// <summary>Çeviri sayfasındaki "Dene" düğmesi: seçili motorla tek satır çevirir (bağlam/önbellek kullanılmaz).</summary>
    /// <summary>
    /// Ölçüm: satır dizisini oturumdaki gibi sırayla çevirir (ayrı çeviri hizmeti; açık oturuma dokunmaz).
    /// join/context/postedit kapatılarak "önce" hâli de ölçülür. Satır: { t: metin, s?: konuşmacı, gap?: sn }.
    /// </summary>
    private async Task<object?> RunEval(JsonNode? payload)
    {
        var lines = payload?["lines"]?.AsArray() ?? throw new ArgumentException("lines gerekli.");
        var join = payload?["join"]?.GetValue<bool>() ?? true;
        var service = new Alachemin.Core.Translation.TranslationService(s =>
            Alachemin.Core.Translation.TranslatorFactory.Create(s, _services.Secrets, AppServices.Http, _services.Models.Engine))
        {
            SendContext = payload?["context"]?.GetValue<bool>() ?? true,
            PostEdit = payload?["postedit"]?.GetValue<bool>() ?? true,
            UseIdioms = payload?["idioms"]?.GetValue<bool>() ?? true,
        };
        // Ölçüm için motor/model geçici olarak değiştirilebilir; kayıtlı ayara dokunulmaz.
        var settings = _services.Settings;
        if (payload?["engine"]?.GetValue<string>() is { } eng && Enum.TryParse<TranslatorKind>(eng, true, out var kind))
            settings = settings with { Translator = kind };
        if (payload?["model"]?.GetValue<string>() is { Length: > 0 } model) settings = settings with { ClaudeModel = model };
        service.Configure(settings);
        service.SetGlossary(_services.Translation.Glossary);
        var joiner = new Alachemin.Core.Pipeline.SentenceJoiner();
        var now = DateTime.UtcNow;
        var results = new List<object>();
        long id = 0;
        foreach (var node in lines)
        {
            var text = node?["t"]?.GetValue<string>() ?? "";
            var speaker = node?["s"]?.GetValue<string>();
            now = now.AddSeconds(node?["gap"]?.GetValue<double>() ?? 2);
            id++;
            var source = join ? joiner.Prepare(id, text, speaker, now) : text;
            var r = await service.TranslateAsync(id, source, speaker, CancellationToken.None);
            results.Add(new { line = text, sent = source, output = r.Text, ms = r.Milliseconds });
        }
        return new { engine = service.EngineName, results };
    }

    private async Task<object?> TestTranslate(JsonNode? payload)
    {
        var text = payload?["text"]?.GetValue<string>()?.Trim();
        if (string.IsNullOrEmpty(text)) throw new ArgumentException("Denemek için bir cümle yaz.");
        if (text.Length > 500) text = text[..500];
        var (speaker, body) = Alachemin.Core.Pipeline.TextTools.SplitSpeaker(text);
        var r = await _services.Translation.TranslateOnceAsync(body, speaker, CancellationToken.None);
        return new { text = r.Text, engine = r.Engine, ms = r.Milliseconds, terms = _services.Translation.Glossary.Find(body).Count };
    }

    private object SelectWindow(JsonNode? payload)
    {
        var handle = payload?["handle"]?.GetValue<long>() ?? 0;
        var window = Alachemin.Windows.Capture.WindowList.EnumerateWithScreens().FirstOrDefault(w => w.Handle == handle)
                     ?? throw new InvalidOperationException("Pencere artık yok; listeyi yenile.");
        _services.Capture.Select(window);
        _services.SaveSettings((_services.Settings with { SourceWindowTitle = window.Title, SourceWindowProcess = window.Process }).WithProfileSaved(_services.Settings.GameName));
        if (payload?["keepGame"]?.GetValue<bool>() != true) _services.DetectGameFromWindow();
        return new { settings = _services.Settings, status = DescribeCapture(_services.Capture.Status) };
    }

    private object SetPreview(JsonNode? payload)
    {
        var on = payload?["on"]?.GetValue<bool>() ?? false;
        var hub = _services.Capture;
        // Uygulama yeniden açıldıysa ya da oyun kapanıp açıldıysa kayıtlı pencereyi bul. Ana sayfanın yinelenen
        // sorusunda (again) yalnız aynı başlık aranır: aynı programın ilgisiz bir penceresi ekrana gelmesin.
        if (on && (hub.Selected is null || hub.Status.State == Alachemin.Core.Capture.CaptureState.Lost)
               && (payload?["again"]?.GetValue<bool>() == true
                   ? Alachemin.Windows.Capture.WindowList.FindByTitle(_services.Settings.SourceWindowTitle)
                   : Alachemin.Windows.Capture.WindowList.FindSaved(_services.Settings.SourceWindowTitle, _services.Settings.SourceWindowProcess)) is { } saved)
            hub.Select(saved);
        _services.Capture.SetDemand("preview", on);
        return DescribeCapture(_services.Capture.Status);
    }

    /// <summary>Yalnız arayüz formlarının alanları alınır; ekrandaki kopya bayatsa öbür ayarlar (TV yayını, kısayollar…) geri dönmez.</summary>
    private AppSettings SaveSettings(JsonNode? payload)
    {
        _services.SaveSettings(_services.Settings.WithUiEdits(payload as JsonObject ?? throw new ArgumentException("Ayar verisi boş.")));
        return _services.Settings;
    }

    private Dictionary<string, bool> SecretStatus() =>
        SecretNames.UserEditable.ToDictionary(n => n, n => _services.Secrets.Has(n));

    private Dictionary<string, bool> SetSecret(JsonNode? payload)
    {
        var name = payload?["name"]?.GetValue<string>() ?? "";
        if (!SecretNames.IsUserEditable(name)) throw new ArgumentException("Bu anahtar arayüzden değiştirilemez.");
        var value = payload?["value"]?.GetValue<string>()?.Trim();
        _services.Secrets.Set(name, string.IsNullOrEmpty(value) ? null : value);
        _services.SecretsChanged();
        Log.Info($"Anahtar güncellendi: {name} ({(string.IsNullOrEmpty(value) ? "silindi" : "kaydedildi")})");
        return SecretStatus();
    }

    private void Reply(int id, bool ok, object? result, string? error)
    {
        var json = JsonSerializer.Serialize(new { id, ok, result, error }, AppSettings.JsonOptions);
        _web.PostWebMessageAsJson(json);
    }
}

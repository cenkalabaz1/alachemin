using Alachemin.Core.Geometry;
using Alachemin.Core.Pipeline;
using Alachemin.Core.Settings;
using Xunit;

namespace Alachemin.Core.Tests;

public class HotkeyGestureTests
{
    [Theory]
    [InlineData("Ctrl+Alt+T", HotkeyGesture.Control | HotkeyGesture.Alt, (uint)'T')]
    [InlineData("alt+ctrl+t", HotkeyGesture.Control | HotkeyGesture.Alt, (uint)'T')]
    [InlineData(" Ctrl + Shift + F5 ", HotkeyGesture.Control | HotkeyGesture.Shift, 0x74u)]
    [InlineData("Win+Space", HotkeyGesture.Win, 0x20u)]
    [InlineData("Ctrl+9", HotkeyGesture.Control, (uint)'9')]
    public void Parse_reads_modifiers_and_key(string text, uint mods, uint key)
    {
        var g = HotkeyGesture.Parse(text);
        Assert.Equal(new HotkeyGesture(mods, key), g);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("T")]            // değiştiricisiz
    [InlineData("Shift+T")]      // Shift tek başına yetmez
    [InlineData("Ctrl+Alt")]     // tuşsuz
    [InlineData("Ctrl+A+B")]     // iki tuş
    [InlineData("Ctrl+Alt+?")]   // tanınmayan tuş
    [InlineData("Ctrl++T")]
    [InlineData("Ctrl+F25")]
    public void Parse_rejects_invalid(string? text) => Assert.Null(HotkeyGesture.Parse(text));

    [Theory]
    [InlineData("Ctrl+Alt+T")]
    [InlineData("Ctrl+Shift+F12")]
    [InlineData("Ctrl+Alt+Win+PageDown")]
    public void ToString_roundtrips(string text) => Assert.Equal(text, HotkeyGesture.Parse(text)!.Value.ToString());

    [Fact]
    public void ToString_uses_canonical_modifier_order()
        => Assert.Equal("Ctrl+Alt+Shift+K", HotkeyGesture.Parse("shift+alt+ctrl+k")!.Value.ToString());
}

public class HotkeyMapTests
{
    [Fact]
    public void Defaults_are_unique()
    {
        var d = HotkeyMap.Defaults();
        Assert.Equal(HotkeyActions.All.Length, d.Count);
        Assert.Equal(d.Count, d.Values.Distinct().Count());
        Assert.Equal("Ctrl+Alt+B", d[HotkeyActions.Toggle]);
        Assert.Equal("Ctrl+Alt+H", d[HotkeyActions.Overlay]);
        Assert.Equal("Ctrl+Alt+R", d[HotkeyActions.Reset]);
        Assert.Equal("Ctrl+Alt+D", d[HotkeyActions.Pause]);
        Assert.Equal("Ctrl+Alt+C", d[HotkeyActions.ClickThrough]);
        Assert.Equal("Ctrl+Alt+K", d[HotkeyActions.Move]);
    }

    [Fact]
    public void Defaults_avoid_TabletDeck_and_Turkish_AltGr_characters()
    {
        // TabletDeck: G oyun modu, P hızlı panel, O odak. Türkçe Q'da AltGr (= Ctrl+Alt): Q @, E €, T ₺, S ß, 0 } 1 > 2 £ 3 # 4 $ 5 ½ 7 { 8 [ 9 ].
        // Bilerek kalan: A (æ).
        foreach (var (action, text) in HotkeyMap.Defaults())
        {
            var g = HotkeyGesture.Parse(text)!.Value;
            if (g.Modifiers == (HotkeyGesture.Control | HotkeyGesture.Alt)) Assert.False("GPOQETS012345789".Contains((char)g.Key), action + " " + text);
        }
    }

    [Fact]
    public void Old_defaults_move_once_and_custom_keys_stay()
    {
        var old = new AppSettings
        {
            SchemaVersion = 1,
            Shortcuts = new() { [HotkeyActions.Toggle] = "Ctrl+Alt+T", [HotkeyActions.Pause] = "Ctrl+Shift+F9", [HotkeyActions.Move] = "Ctrl+Alt+O", [HotkeyActions.Screen] = "Ctrl+Alt+E", [HotkeyActions.Reset] = "Ctrl+Alt+K",
                [HotkeyActions.Area1] = "Ctrl+Alt+1", [HotkeyActions.Area2] = "Ctrl+Alt+2", [HotkeyActions.Area3] = "Ctrl+Alt+9" },
        }.Sanitized();
        Assert.Equal("Ctrl+Alt+B", old.Shortcuts[HotkeyActions.Toggle]);
        Assert.Equal("Ctrl+Alt+F", old.Shortcuts[HotkeyActions.Screen]);
        Assert.Equal("Ctrl+Alt+F1", old.Shortcuts[HotkeyActions.Area1]);
        Assert.Equal("Ctrl+Alt+F2", old.Shortcuts[HotkeyActions.Area2]);
        Assert.Equal("Ctrl+Alt+9", old.Shortcuts[HotkeyActions.Area3]);
        Assert.Equal("Ctrl+Shift+F9", old.Shortcuts[HotkeyActions.Pause]);
        Assert.Equal("Ctrl+Alt+K", old.Shortcuts[HotkeyActions.Reset]); // kullanıcınınki kalır
        Assert.Equal("Ctrl+Alt+O", old.Shortcuts[HotkeyActions.Move]);  // yeni tuşu dolu: eskisi kalır
        // Yükseltmeden sonra eski tuşu bilerek seçen kullanıcıya dokunulmaz.
        var chosen = (old with { Shortcuts = new(old.Shortcuts) { [HotkeyActions.Toggle] = "Ctrl+Alt+T" } }).Sanitized();
        Assert.Equal("Ctrl+Alt+T", chosen.Shortcuts[HotkeyActions.Toggle]);
    }

    [Fact]
    public void Old_defaults_coming_from_account_move_too()
    {
        var personal = new System.Text.Json.Nodes.JsonObject { ["shortcuts"] = new System.Text.Json.Nodes.JsonObject { ["pause"] = "Ctrl+Alt+P", ["move"] = "Ctrl+Alt+Z" } };
        var s = Alachemin.Core.Account.PersonalSettings.Apply(new AppSettings(), personal);
        Assert.Equal("Ctrl+Alt+D", s.Shortcuts[HotkeyActions.Pause]);
        Assert.Equal("Ctrl+Alt+Z", s.Shortcuts[HotkeyActions.Move]);
    }

    [Fact]
    public void Sanitize_fills_missing_and_invalid_with_defaults()
    {
        var s = HotkeyMap.Sanitize(new Dictionary<string, string> { [HotkeyActions.Toggle] = "nonsense", ["bogus"] = "Ctrl+Alt+Q" });
        Assert.Equal(HotkeyMap.Defaults(), s);
    }

    [Fact]
    public void Sanitize_keeps_custom_and_canonicalizes()
    {
        var s = HotkeyMap.Sanitize(new Dictionary<string, string> { [HotkeyActions.Pause] = "shift+ctrl+f9" });
        Assert.Equal("Ctrl+Shift+F9", s[HotkeyActions.Pause]);
    }

    [Fact]
    public void Sanitize_duplicate_goes_back_to_default()
    {
        // Pause, Toggle'ın tuşunu istiyor: Toggle önce işlenir, Pause varsayılanına döner.
        var s = HotkeyMap.Sanitize(new Dictionary<string, string> { [HotkeyActions.Pause] = "Ctrl+Alt+B" });
        Assert.Equal("Ctrl+Alt+B", s[HotkeyActions.Toggle]);
        Assert.Equal("Ctrl+Alt+D", s[HotkeyActions.Pause]);
        Assert.Equal(s.Count, s.Values.Distinct().Count());
    }

    [Fact]
    public void Sanitize_leaves_action_unbound_when_default_is_taken_too()
    {
        // Toggle, Pause'un varsayılanını alıyor; Pause da aynı tuşu istiyor ve varsayılanı da o: tuşsuz kalır.
        var s = HotkeyMap.Sanitize(new Dictionary<string, string>
        {
            [HotkeyActions.Toggle] = "Ctrl+Alt+D", [HotkeyActions.Pause] = "Ctrl+Alt+D",
        });
        Assert.Equal("Ctrl+Alt+D", s[HotkeyActions.Toggle]);
        Assert.Equal("", s[HotkeyActions.Pause]);
    }

    [Fact]
    public void Check_reports_conflict_invalid_and_ok()
    {
        var cur = HotkeyMap.Defaults();
        Assert.Contains("Katmanı gizle", HotkeyMap.Check(cur, HotkeyActions.Pause, "Ctrl+Alt+H"));
        Assert.NotNull(HotkeyMap.Check(cur, HotkeyActions.Pause, "P"));
        Assert.NotNull(HotkeyMap.Check(cur, "bogus", "Ctrl+Alt+Q"));
        Assert.Null(HotkeyMap.Check(cur, HotkeyActions.Pause, "Ctrl+Alt+Q"));
        Assert.Null(HotkeyMap.Check(cur, HotkeyActions.Pause, "Ctrl+Alt+D")); // kendi tuşu çakışma değil
    }

    [Fact]
    public void AppSettings_sanitize_repairs_hotkeys_and_stream_background()
    {
        var s = (new AppSettings { Shortcuts = new() { [HotkeyActions.Move] = "x" }, StreamBackground = "pink" }).Sanitized();
        Assert.Equal("Ctrl+Alt+K", s.Shortcuts[HotkeyActions.Move]);
        Assert.Equal("green", s.StreamBackground);
        Assert.Equal("blue", (new AppSettings { StreamBackground = "blue" }).Sanitized().StreamBackground);
        Assert.True(new AppSettings().OverlayClickThrough);
        Assert.False(new AppSettings().MinimizeToTray);
    }
}

public class CustomPlacementTests
{
    [Fact]
    public void ToWindowBand_is_relative_to_window()
    {
        var win = new PixelRect(100, 50, 1000, 500);
        var band = OverlayLayout.ToWindowBand(new PixelRect(300, 300, 500, 100), win);
        Assert.Equal(0.2, band.Left, 6);
        Assert.Equal(0.5, band.Top, 6);
        Assert.Equal(0.7, band.Right, 6);
        Assert.Equal(0.7, band.Bottom, 6);
    }

    [Fact]
    public void ToWindowBand_clamps_outside_window()
    {
        var band = OverlayLayout.ToWindowBand(new PixelRect(-200, 400, 2000, 300), new PixelRect(0, 0, 1000, 500));
        Assert.Equal(0, band.Left);
        Assert.Equal(1, band.Right);
        Assert.Equal(1, band.Bottom);
    }

    [Fact]
    public void Custom_placement_uses_band_and_follows_window_size()
    {
        var custom = new NormRect(0.2, 0.5, 0.7, 0.7);
        var l = OverlayLayout.Compute(NormRect.SubtitleBand, null, OverlayPlacement.Custom, 100, custom);
        Assert.Equal(custom, l.Band);
        // Aynı oran, farklı pencere boyutunda farklı piksel verir (pencereyle birlikte taşınır).
        Assert.Equal(new PixelRect(200, 250, 500, 100), l.Band.ToPixels(1000, 500));
        Assert.Equal(new PixelRect(400, 500, 1000, 200), l.Band.ToPixels(2000, 1000));
    }

    [Fact]
    public void Custom_without_band_falls_back_to_bottom()
    {
        var custom = OverlayLayout.Compute(NormRect.SubtitleBand, null, OverlayPlacement.Custom, 100, null);
        var bottom = OverlayLayout.Compute(NormRect.SubtitleBand, null, OverlayPlacement.Bottom, 100);
        Assert.Equal(bottom.Band, custom.Band);
    }

    [Fact]
    public void Profile_carries_custom_band()
    {
        var band = new NormRect(0.2, 0.5, 0.7, 0.7);
        // A oyununda özel konum; oyun adı B'ye değişince A'nın görünümü profile yazılır.
        var inB = (new AppSettings { GameName = "Oyun B", Placement = OverlayPlacement.Custom, CustomBand = band }).SwitchedGame("Oyun A");
        var b = inB with { Placement = OverlayPlacement.Cover, CustomBand = null };
        var backInA = (b with { GameName = "Oyun A" }).SwitchedGame("Oyun B");
        Assert.Equal(OverlayPlacement.Custom, backInA.Placement);
        Assert.Equal(band, backInA.CustomBand);
    }

    [Fact]
    public void Profile_json_without_custom_band_still_loads()
    {
        var json = """{"style":{},"placement":"Top","overlayScale":100,"subtitleArea":{"left":0,"top":0,"right":1,"bottom":1}}""";
        var p = System.Text.Json.JsonSerializer.Deserialize<GameProfile>(json, AppSettings.JsonOptions)!;
        Assert.Null(p.CustomBand);
        Assert.Equal(OverlayPlacement.Top, p.Placement);
    }
}

public class StreamChromaTests
{
    [Theory]
    [InlineData("green", "#00B140")]
    [InlineData("blue", "#0047BB")]
    [InlineData("black", "#000000")]
    [InlineData("nope", "#00B140")]
    public void Hex_maps_names(string name, string hex) => Assert.Equal(hex, StreamChroma.Hex(name));
}

public class DemoAndPauseTests
{
    [Fact]
    public void Demo_script_has_about_eight_lines_with_a_speaker_label()
    {
        Assert.InRange(DemoScript.Lines.Count, 6, 10);
        Assert.All(DemoScript.Lines, l => { Assert.False(string.IsNullOrWhiteSpace(l.Text)); Assert.True(l.Seconds > 0); });
        Assert.Contains(DemoScript.Lines, l => TextTools.SplitSpeaker(l.Text).Speaker is not null);
        Assert.Contains(DemoScript.Lines, l => TextTools.SplitSpeaker(l.Text).Speaker is null);
    }

    private static SubtitleState Ready(long id, string text) =>
        new(id, SubtitleStatus.Ready, "src", null, text, null, "t", 1, false);

    [Fact]
    public void Frozen_gate_keeps_line_past_max_and_ignores_new_lines()
    {
        var now = DateTime.UtcNow;
        var emitted = new List<SubtitleState>();
        var gate = new DisplayGate(() => new DisplayTiming { MinSeconds = 1, MaxSeconds = 5, HoldSeconds = 0 }, () => now, emitted.Add);
        gate.Feed(Ready(1, "bir"));
        Assert.Single(emitted);
        gate.Frozen = true;
        now = now.AddSeconds(60);
        gate.Tick();
        gate.Feed(Ready(2, "iki"));
        gate.Feed(SubtitleState.Empty);
        Assert.Single(emitted); // ne kalktı ne değişti
    }

    [Fact]
    public void Unfrozen_gate_restarts_timers_and_shows_fed_state()
    {
        var now = DateTime.UtcNow;
        var emitted = new List<SubtitleState>();
        var gate = new DisplayGate(() => new DisplayTiming { MinSeconds = 1, MaxSeconds = 5, HoldSeconds = 0 }, () => now, emitted.Add);
        gate.Feed(Ready(1, "bir"));
        gate.Frozen = true;
        now = now.AddSeconds(60);
        gate.Frozen = false;
        gate.Tick(); // süre baştan sayılır: hemen kalkmaz
        Assert.Single(emitted);
        now = now.AddSeconds(2);
        gate.Feed(Ready(2, "iki"));
        Assert.Equal("iki", emitted[^1].Target);
        now = now.AddSeconds(6);
        gate.Tick();
        Assert.Equal(SubtitleStatus.Empty, emitted[^1].Status); // en uzun süre dolunca kalkar
    }
}

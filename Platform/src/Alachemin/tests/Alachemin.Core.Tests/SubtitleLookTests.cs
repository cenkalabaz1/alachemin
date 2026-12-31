using Alachemin.Core.Geometry;
using Alachemin.Core.Pipeline;
using Alachemin.Core.Settings;
using Xunit;

namespace Alachemin.Core.Tests;

public class SubtitleStyleTests
{
    [Fact]
    public void Sanitized_clamps_and_falls_back()
    {
        var s = new SubtitleStyle { FontFamily = "Comic Evil", TextColor = "red", OutlineStrength = 99, BoxOpacity = -5, MaxLines = 9 }.Sanitized();
        Assert.Equal("Segoe UI", s.FontFamily);
        Assert.Equal("#FFFFFF", s.TextColor);
        Assert.Equal(10, s.OutlineStrength);
        Assert.Equal(0, s.BoxOpacity);
        Assert.Equal(3, s.MaxLines);
        Assert.Equal("Bahnschrift", new SubtitleStyle { FontFamily = "bahnschrift", TextColor = "#aabbcc" }.Sanitized().FontFamily);
        Assert.Equal("#AABBCC", new SubtitleStyle { TextColor = "#aabbcc" }.Sanitized().TextColor);
    }

    [Fact]
    public void Timing_sanitized_keeps_max_at_least_min_and_hold_capped()
    {
        var t = new DisplayTiming { MinSeconds = 5, MaxSeconds = 2, HoldSeconds = 9, CharsPerSecond = 1 }.Sanitized();
        Assert.Equal(5, t.MaxSeconds);
        Assert.Equal(3, t.HoldSeconds);
        Assert.Equal(5, t.CharsPerSecond);
        Assert.Equal(0, new DisplayTiming { MaxSeconds = 0 }.Sanitized().MaxSeconds);
        Assert.Equal(0, new DisplayTiming { CharsPerSecond = 0 }.Sanitized().CharsPerSecond);
        Assert.Equal(1.2, new DisplayTiming { MinSeconds = double.NaN }.Sanitized().MinSeconds);
    }

    [Fact]
    public void AppSettings_sanitizes_nested_and_roundtrips_json()
    {
        var s = new AppSettings { Style = new SubtitleStyle { MaxLines = 0 }, Timing = new DisplayTiming { HoldSeconds = 50 } }.Sanitized();
        Assert.Equal(1, s.Style.MaxLines);
        Assert.Equal(3, s.Timing.HoldSeconds);
        var back = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(s.WithProfileSaved("Zelda"), AppSettings.JsonOptions), AppSettings.JsonOptions)!;
        Assert.Equal(1, back.Style.MaxLines);
        Assert.True(back.Profiles.ContainsKey("zelda"));
    }

    [Fact]
    public void Speaker_color_is_stable_case_insensitive_and_in_palette()
    {
        var a = SpeakerPalette.ColorFor("Anya");
        Assert.Equal(a, SpeakerPalette.ColorFor("  anya "));
        Assert.Contains(a, SpeakerPalette.Colors);
        Assert.Equal(SpeakerPalette.Default, SpeakerPalette.ColorFor(null));
        Assert.True(new[] { "Anya", "Jason", "Lucia", "Marcus", "Elena", "Tomas" }.Select(SpeakerPalette.ColorFor).Distinct().Count() > 2);
    }
}

public class GameProfileTests
{
    [Fact]
    public void Switching_game_saves_old_look_and_loads_new_profile()
    {
        var a = new AppSettings { GameName = "Alpha", Placement = OverlayPlacement.Top, OverlayScale = 150, Style = new SubtitleStyle { MaxLines = 1 } };
        var b = a with { GameName = "Beta", Placement = OverlayPlacement.Bottom, OverlayScale = 80 }; // UI'dan gelen: eski görünüm + yeni ad
        // Beta'nın profili yok, genel de yok: mevcut görünüm kalır, Alpha'nınki kaydedilir.
        var s1 = (a with { GameName = "Beta" }).SwitchedGame("Alpha");
        Assert.Equal(OverlayPlacement.Top, s1.Placement);
        Assert.Equal(150, s1.Profiles["alpha"].OverlayScale);

        // Beta'da ayarla, Alpha'ya dön: Alpha'nın profili geri gelir.
        var s2 = (s1 with { Placement = OverlayPlacement.Bottom, OverlayScale = 80 }) with { GameName = "ALPHA" };
        var back = s2.SwitchedGame("Beta");
        Assert.Equal(OverlayPlacement.Top, back.Placement);
        Assert.Equal(150, back.OverlayScale);
        Assert.Equal(1, back.Style.MaxLines);
        Assert.Equal(80, back.Profiles["beta"].OverlayScale);
        Assert.NotNull(b);
    }

    [Fact]
    public void Empty_game_name_is_global_fallback()
    {
        var g = new AppSettings { GameName = "", OverlayScale = 120 };
        var inGame = (g with { GameName = "Gamma" }).SwitchedGame("");
        Assert.Equal(120, inGame.OverlayScale); // Gamma'nın profili yok → genel
        var edited = inGame with { OverlayScale = 70, GameName = "" };
        var global = edited.SwitchedGame("Gamma");
        Assert.Equal(120, global.OverlayScale);
        Assert.Equal(70, global.Profiles["gamma"].OverlayScale);
    }

    [Fact]
    public void Profiles_are_capped_and_keys_normalized()
    {
        var many = Enumerable.Range(0, 150).ToDictionary(i => "Game" + i, _ => new GameProfile(new SubtitleStyle(), OverlayPlacement.Cover, 100, NormRect.SubtitleBand));
        var s = new AppSettings { Profiles = many }.Sanitized();
        Assert.Equal(AppSettings.MaxProfiles, s.Profiles.Count);
        Assert.All(s.Profiles.Keys, k => Assert.Equal(k.ToLowerInvariant(), k));
    }
}

public class DisplayGateTests
{
    private sealed class Rig
    {
        public DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        public DisplayTiming Timing = new() { MinSeconds = 1.2, MaxSeconds = 8, CharsPerSecond = 15, HoldSeconds = 0.5 };
        public List<SubtitleState> Out = [];
        public DisplayGate Gate;
        public Rig() { Gate = new DisplayGate(() => Timing, () => Now, Out.Add); }
        public void At(double sec) { Now = Now.AddSeconds(sec); Gate.Tick(); }
        public SubtitleState Last => Out[^1];
    }

    private static SubtitleState Ready(long id, string text) =>
        new(id, SubtitleStatus.Ready, "src", null, text, null, "t", 0, false);

    [Fact]
    public void Short_text_stays_for_minimum_even_when_original_is_gone()
    {
        var r = new Rig();
        r.Gate.Feed(Ready(1, "Merhaba"));
        r.Gate.Feed(SubtitleState.Empty);
        r.At(0.5);
        Assert.Equal(SubtitleStatus.Ready, r.Last.Status);
        r.At(0.6); // 1.1 sn
        Assert.Equal(SubtitleStatus.Ready, r.Last.Status);
        r.At(0.2); // 1.3 sn >= 1.2
        Assert.Equal(SubtitleStatus.Empty, r.Last.Status);
    }

    [Fact]
    public void Long_text_extends_by_reading_speed()
    {
        var r = new Rig();
        var text = new string('a', 60); // 60/15 = 4 sn
        r.Gate.Feed(Ready(1, text));
        r.Gate.Feed(SubtitleState.Empty);
        r.At(3.9);
        Assert.Equal(SubtitleStatus.Ready, r.Last.Status);
        r.At(0.2);
        Assert.Equal(SubtitleStatus.Empty, r.Last.Status);
    }

    [Fact]
    public void Hold_after_original_disappears()
    {
        var r = new Rig();
        r.Gate.Feed(Ready(1, "Merhaba"));
        r.At(5); // minimum çoktan doldu, orijinal hâlâ ekranda
        Assert.Equal(SubtitleStatus.Ready, r.Last.Status);
        r.Gate.Feed(SubtitleState.Empty);
        r.At(0.4);
        Assert.Equal(SubtitleStatus.Ready, r.Last.Status);
        r.At(0.2); // 0.6 >= 0.5
        Assert.Equal(SubtitleStatus.Empty, r.Last.Status);
    }

    [Fact]
    public void Max_display_hides_even_if_original_stays_and_does_not_reappear()
    {
        var r = new Rig();
        var s = Ready(1, "Merhaba");
        r.Gate.Feed(s);
        r.At(7.9);
        Assert.Equal(SubtitleStatus.Ready, r.Last.Status);
        r.At(0.2);
        Assert.Equal(SubtitleStatus.Empty, r.Last.Status);
        var count = r.Out.Count;
        r.Gate.Feed(s with { FromCache = true }); // aynı satır yeniden bildirilse de belirmez
        r.At(1);
        Assert.Equal(SubtitleStatus.Empty, r.Last.Status);
        Assert.Equal(count, r.Out.Count);
        r.Gate.Feed(Ready(2, "Yeni")); // yeni satır gösterilir
        Assert.Equal("Yeni", r.Last.Target);
    }

    [Fact]
    public void Max_zero_means_unlimited()
    {
        var r = new Rig { Timing = new DisplayTiming { MaxSeconds = 0 } };
        r.Gate.Feed(Ready(1, "Merhaba"));
        r.At(600);
        Assert.Equal(SubtitleStatus.Ready, r.Last.Status);
    }

    [Fact]
    public void New_line_waits_until_minimum_of_current_is_met()
    {
        var r = new Rig();
        r.Gate.Feed(Ready(1, "Birinci"));
        r.At(0.3);
        r.Gate.Feed(Ready(2, "İkinci"));
        Assert.Equal("Birinci", r.Last.Target);
        r.At(0.5);
        Assert.Equal("Birinci", r.Last.Target);
        r.At(0.5); // 1.3 sn
        Assert.Equal("İkinci", r.Last.Target);
    }

    [Fact]
    public void Same_line_translation_update_shows_immediately()
    {
        var r = new Rig();
        r.Gate.Feed(Ready(1, "Taslak"));
        r.At(0.2);
        r.Gate.Feed(Ready(1, "Düzeltilmiş"));
        Assert.Equal("Düzeltilmiş", r.Last.Target);
    }

    [Fact]
    public void Translating_without_text_keeps_previous_on_screen()
    {
        var r = new Rig();
        r.Gate.Feed(Ready(1, "Birinci"));
        r.At(2);
        r.Gate.Feed(new SubtitleState(2, SubtitleStatus.Translating, "x", null, null, null, "t", 0, false));
        Assert.Equal("Birinci", r.Last.Target);
    }

    [Fact]
    public void ClearNow_skips_all_waits()
    {
        var r = new Rig();
        r.Gate.Feed(Ready(1, "Merhaba"));
        r.Gate.ClearNow();
        Assert.Equal(SubtitleStatus.Empty, r.Last.Status);
    }

    [Fact]
    public void Max_caps_reading_extension()
    {
        var r = new Rig { Timing = new DisplayTiming { MaxSeconds = 3, CharsPerSecond = 5 } };
        r.Gate.Feed(Ready(1, new string('a', 100))); // 20 sn gerekir ama en çok 3
        r.Gate.Feed(SubtitleState.Empty);
        r.At(3.1);
        Assert.Equal(SubtitleStatus.Empty, r.Last.Status);
    }
}

public class OverlayFitTests
{
    private static readonly PixelRect Screen = new(0, 0, 1920, 1080);
    private static readonly PixelRect Win = new(100, 100, 1280, 720);

    [Fact]
    public void Narrow_band_is_widened_to_320_around_center()
    {
        var r = OverlayLayout.FitPixels(new PixelRect(500, 700, 100, 120), Win, Screen);
        Assert.Equal(320, r.Width);
        Assert.Equal(390, r.X);
        Assert.Equal(700, r.Y);
    }

    [Fact]
    public void Normal_band_is_unchanged()
    {
        var t = new PixelRect(200, 700, 800, 120);
        Assert.Equal(t, OverlayLayout.FitPixels(t, Win, Screen));
    }

    [Fact]
    public void Mostly_offscreen_falls_back_to_default_spot_on_screen()
    {
        var r = OverlayLayout.FitPixels(new PixelRect(1900, 500, 400, 120), Win, Screen); // yalnız 20 px görünür
        Assert.True(r.X >= 0 && r.X + r.Width <= 1920);
        Assert.True(r.Y >= 0 && r.Y + r.Height <= 1080);
        Assert.True(r.Width >= 320);
        Assert.True(r.Y > Win.Y + Win.Height / 2); // pencerenin alt yarısı
    }

    [Fact]
    public void Barely_visible_at_80px_is_kept()
    {
        var t = new PixelRect(1840, 500, 400, 120); // 80 px görünür
        Assert.Equal(t, OverlayLayout.FitPixels(t, Win, Screen));
    }
}

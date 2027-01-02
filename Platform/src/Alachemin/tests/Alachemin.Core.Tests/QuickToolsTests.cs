using System.Text.Json;
using Alachemin.Core.Geometry;
using Alachemin.Core.Pipeline;
using Alachemin.Core.Reading;
using Alachemin.Core.Settings;
using Xunit;

namespace Alachemin.Core.Tests;

// WP-H: ek alanlar, tam ekran çevirisi blok toplama, yazı boyu sığdırma, serbest alan.
public class BlockGrouperTests
{
    private static OcrLine L(string t, double x, double y, double w = 0.3, double h = 0.03) => new(t, x, y, w, h);

    [Fact]
    public void Stacked_lines_become_one_block_in_reading_order()
    {
        var blocks = BlockGrouper.Group([L("second line", 0.10, 0.54), L("first line", 0.10, 0.50)]);
        var b = Assert.Single(blocks);
        Assert.Equal("first line second line", b.Text);
        Assert.Equal(0.50, b.Box.Top, 3);
        Assert.Equal(0.57, b.Box.Bottom, 3);
    }

    [Fact]
    public void Far_apart_lines_stay_separate()
    {
        var blocks = BlockGrouper.Group([L("top", 0.1, 0.1), L("bottom", 0.1, 0.8)]);
        Assert.Equal(2, blocks.Count);
        Assert.Equal("top", blocks[0].Text); // üstten alta
    }

    [Fact]
    public void Gap_just_inside_and_outside_the_limit()
    {
        // satır yüksekliği 0.03, sınır 0.8 × 0.03 = 0.024 boşluk
        Assert.Single(BlockGrouper.Group([L("a a a", 0.1, 0.10), L("b b b", 0.1, 0.10 + 0.03 + 0.02)]));
        Assert.Equal(2, BlockGrouper.Group([L("a a a", 0.1, 0.10), L("b b b", 0.1, 0.10 + 0.03 + 0.03)]).Count);
    }

    [Fact]
    public void Very_different_text_sizes_do_not_merge()
    {
        var blocks = BlockGrouper.Group([L("BIG TITLE", 0.1, 0.10, 0.4, 0.08), L("small body", 0.1, 0.19, 0.3, 0.025)]);
        Assert.Equal(2, blocks.Count);
    }

    [Fact]
    public void Lines_without_horizontal_overlap_stay_separate_columns()
    {
        var blocks = BlockGrouper.Group([L("left column", 0.05, 0.5, 0.2), L("right column", 0.60, 0.53, 0.2)]);
        Assert.Equal(2, blocks.Count);
    }

    [Fact]
    public void Chain_links_three_lines_into_one_block()
    {
        var blocks = BlockGrouper.Group([L("one", 0.1, 0.10), L("two", 0.1, 0.14), L("three", 0.1, 0.18)]);
        Assert.Equal("one two three", Assert.Single(blocks).Text);
    }

    [Fact]
    public void Same_row_fragments_join_left_to_right()
    {
        // iki parça yan yana, aralarında yarım satır boşluk
        var blocks = BlockGrouper.Group([L("world", 0.28, 0.5, 0.1), L("hello", 0.10, 0.5, 0.17)]);
        Assert.Equal("hello world", Assert.Single(blocks).Text);
    }

    [Fact]
    public void Empty_and_degenerate_lines_are_skipped()
    {
        Assert.Empty(BlockGrouper.Group([]));
        Assert.Empty(BlockGrouper.Group([new OcrLine("  ", 0.1, 0.1, 0.2, 0.03), new OcrLine("x", 0.1, 0.1, 0, 0.03)]));
    }

    [Fact]
    public void Blocks_are_ordered_top_to_bottom_then_left_to_right()
    {
        var blocks = BlockGrouper.Group([L("c", 0.6, 0.8), L("b", 0.6, 0.1), L("a", 0.05, 0.1)]);
        Assert.Equal(["a", "b", "c"], blocks.Select(b => b.Text));
    }
}

public class FitFontTests
{
    [Fact]
    public void WrapLines_counts_words_and_splits_long_words()
    {
        Assert.Equal(0, FitFont.WrapLines("", 10));
        Assert.Equal(1, FitFont.WrapLines("hello world", 11));
        Assert.Equal(2, FitFont.WrapLines("hello world", 10));
        Assert.Equal(3, FitFont.WrapLines("abcdefghij", 4)); // 4+4+2
    }

    [Fact]
    public void Fit_never_exceeds_max_or_box_height()
    {
        var size = FitFont.Fit("Merhaba", 600, 200, 9, 40);
        Assert.Equal(40, size);
        var small = FitFont.Fit("Merhaba", 600, 20, 9, 40);
        Assert.True(small <= Math.Floor(20 / FitFont.LineHeight));
    }

    [Fact]
    public void Fit_shrinks_for_longer_text_and_text_always_fits_when_above_min()
    {
        const double w = 240, h = 60;
        var shortSize = FitFont.Fit("Kısa metin", w, h);
        var longText = "Bu oldukça uzun bir cümle ve kutuya sığması için yazının küçülmesi gerekiyor.";
        var longSize = FitFont.Fit(longText, w, h);
        Assert.True(longSize < shortSize);
        if (longSize > 9)
        {
            var perLine = (int)Math.Floor(w / (longSize * FitFont.CharWidth));
            Assert.True(FitFont.WrapLines(longText, perLine) * longSize * FitFont.LineHeight <= h);
        }
    }

    [Fact]
    public void Fit_returns_min_when_nothing_fits_or_box_is_empty()
    {
        Assert.Equal(9, FitFont.Fit(new string('x', 500), 50, 20));
        Assert.Equal(9, FitFont.Fit("x", 0, 20));
    }
}

public class FreeAreaTests
{
    [Fact]
    public void FromDrag_normalizes_and_orders_corners()
    {
        var r = FreeArea.FromDrag(300, 200, 100, 50, 1000, 500)!.Value;
        Assert.Equal(0.1, r.Left, 6);
        Assert.Equal(0.3, r.Right, 6);
        Assert.Equal(0.1, r.Top, 6);
        Assert.Equal(0.4, r.Bottom, 6);
    }

    [Fact]
    public void FromDrag_clamps_to_window_and_rejects_clicks()
    {
        var r = FreeArea.FromDrag(-50, -50, 2000, 100, 1000, 500)!.Value;
        Assert.Equal(0, r.Left);
        Assert.Equal(1, r.Right);
        Assert.Null(FreeArea.FromDrag(100, 100, 105, 300, 1000, 500)); // çok dar
        Assert.Null(FreeArea.FromDrag(100, 100, 300, 100, 1000, 500)); // çok alçak
        Assert.Null(FreeArea.FromDrag(0, 0, 100, 100, 0, 500));
    }

    [Fact]
    public void ResultSize_is_bounded_and_grows_with_text()
    {
        var (w1, h1) = FreeArea.ResultSize("kısa", 20, 100, 1920);
        Assert.Equal(280, w1);
        var (w2, h2) = FreeArea.ResultSize(string.Join(' ', Enumerable.Repeat("uzun bir cümle", 20)), 20, 5000, 1920);
        Assert.Equal((int)(1920 * 0.7), w2);
        Assert.True(h2 > h1);
    }

    [Fact]
    public void NearSelection_prefers_below_then_above_and_stays_in_bounds()
    {
        var bounds = new PixelRect(0, 0, 1000, 600);
        var below = FreeArea.NearSelection(new PixelRect(400, 100, 200, 50), 280, 80, bounds);
        Assert.Equal(158, below.Y);
        Assert.Equal(360, below.X); // seçime ortalı
        var above = FreeArea.NearSelection(new PixelRect(400, 520, 200, 50), 280, 80, bounds);
        Assert.Equal(520 - 8 - 80, above.Y);
        var edge = FreeArea.NearSelection(new PixelRect(0, 100, 50, 50), 280, 80, bounds);
        Assert.Equal(0, edge.X);
        Assert.True(edge.X + edge.Width <= 1000 && edge.Y + edge.Height <= 600);
    }
}

public class ExtraRegionTests
{
    private static ExtraRegion R(string name, ExtraRegionMode mode = ExtraRegionMode.Hotkey) => new(name, new NormRect(0.1, 0.1, 0.4, 0.3), mode);

    [Fact]
    public void Sanitize_keeps_at_most_three_and_skips_nulls()
    {
        var list = ExtraRegions.Sanitize([R("a"), null, R("b"), R("c"), R("d")]);
        Assert.Equal(["a", "b", "c"], list.Select(r => r.Name));
        Assert.Empty(ExtraRegions.Sanitize(null));
    }

    [Fact]
    public void Sanitize_names_blank_trims_long_and_separates_duplicates()
    {
        var list = ExtraRegions.Sanitize([R("  "), R("Görev"), R("görev"), R(new string('x', 40))]);
        Assert.Equal("Ek alan 1", list[0].Name);
        Assert.Equal("Görev", list[1].Name);
        Assert.Equal("görev 2", list[2].Name);
        Assert.Equal(3, list.Count); // 4. alan sınırı aşar
        var long1 = ExtraRegions.Sanitize([R(new string('x', 40))]);
        Assert.Equal(ExtraRegions.MaxNameLength, long1[0].Name.Length);
    }

    [Fact]
    public void Sanitize_fixes_area_and_mode()
    {
        var bad = new ExtraRegion("x", new NormRect(1.4, -2, 0.9, 0.9001), (ExtraRegionMode)99);
        var r = ExtraRegions.Sanitize([bad])[0];
        Assert.Equal(ExtraRegionMode.Hotkey, r.Mode);
        Assert.InRange(r.Area.Left, 0, 1);
        Assert.True(r.Area.Width >= NormRect.MinSpan - 1e-9 && r.Area.Height >= NormRect.MinSpan - 1e-9);
    }

    [Fact]
    public void CheckAdd_stops_at_the_limit()
    {
        Assert.Null(ExtraRegions.CheckAdd([R("a"), R("b")]));
        Assert.NotNull(ExtraRegions.CheckAdd([R("a"), R("b"), R("c")]));
    }

    [Fact]
    public void Settings_roundtrip_json_and_sanitize()
    {
        var s = new AppSettings { ExtraRegions = [R("Görev", ExtraRegionMode.Continuous), R("Telefon")] };
        var json = JsonSerializer.Serialize(s, AppSettings.JsonOptions);
        Assert.Contains("\"Continuous\"", json);
        var back = JsonSerializer.Deserialize<AppSettings>(json, AppSettings.JsonOptions)!.Sanitized();
        Assert.Equal(2, back.ExtraRegions.Count);
        Assert.Equal(ExtraRegionMode.Continuous, back.ExtraRegions[0].Mode);
        Assert.Equal("Telefon", back.ExtraRegions[1].Name);
    }

    [Fact]
    public void Old_settings_without_the_field_load_with_no_regions()
    {
        var back = JsonSerializer.Deserialize<AppSettings>("{\"gameName\":\"x\"}", AppSettings.JsonOptions)!.Sanitized();
        Assert.Empty(back.ExtraRegions);
    }

    [Fact]
    public void Extra_regions_follow_the_game_profile()
    {
        var a = new AppSettings { GameName = "Alpha", ExtraRegions = [R("Görev")] };
        var switched = (a with { GameName = "Beta", ExtraRegions = [] }).WithProfileSaved("Beta");
        // Alpha profilini kaydet, sonra Beta'ya geç: Beta boş, Alpha'ya dönünce alanlar geri gelir.
        var withAlpha = a.WithProfileSaved("Alpha");
        var toBeta = (withAlpha with { GameName = "Beta" }).SwitchedGame("Alpha");
        Assert.Single(toBeta.Profiles["alpha"].ExtraRegions!);
        // Beta profili yok, genel profil yok: mevcut görünüm (alanlar) kalır.
        var backToAlpha = (switched with { GameName = "Alpha", Profiles = withAlpha.Profiles }).SwitchedGame("Beta");
        Assert.Single(backToAlpha.ExtraRegions);
        Assert.Equal("Görev", backToAlpha.ExtraRegions[0].Name);
    }

    [Fact]
    public void Profile_saved_before_this_feature_gives_no_regions()
    {
        var oldProfile = new GameProfile(new SubtitleStyle(), OverlayPlacement.Cover, 100, NormRect.SubtitleBand);
        var s = new AppSettings { GameName = "Old", ExtraRegions = [R("x")], Profiles = new() { ["old"] = oldProfile } };
        var after = (s with { GameName = "Other" }).SwitchedGame("Elsewhere");
        Assert.NotNull(after); // geçiş çökmez
        var loaded = (s with { GameName = "Old" }).SwitchedGame("Elsewhere");
        Assert.Empty(loaded.ExtraRegions);
    }
}

public class QuickHotkeyTests
{
    [Fact]
    public void New_actions_have_unique_valid_defaults()
    {
        foreach (var a in new[] { HotkeyActions.Area1, HotkeyActions.Area2, HotkeyActions.Area3, HotkeyActions.Screen, HotkeyActions.FreeArea })
        {
            Assert.Contains(a, HotkeyActions.All);
            Assert.NotNull(HotkeyGesture.Parse(HotkeyActions.Default(a)));
            Assert.NotEqual(a, HotkeyActions.Label(a));
        }
        var d = HotkeyMap.Defaults();
        Assert.Equal(d.Count, d.Values.Distinct().Count());
        Assert.Equal("Ctrl+Alt+F", d[HotkeyActions.Screen]);
    }

    [Fact]
    public void Saved_map_from_before_gets_defaults_for_new_actions()
    {
        var old = new Dictionary<string, string> { [HotkeyActions.Toggle] = "Ctrl+Alt+Z" };
        var fixedMap = HotkeyMap.Sanitize(old);
        Assert.Equal("Ctrl+Alt+Z", fixedMap[HotkeyActions.Toggle]);
        Assert.Equal("Ctrl+Alt+A", fixedMap[HotkeyActions.FreeArea]);
        Assert.Equal("Ctrl+Alt+F1", fixedMap[HotkeyActions.Area1]);
    }
}

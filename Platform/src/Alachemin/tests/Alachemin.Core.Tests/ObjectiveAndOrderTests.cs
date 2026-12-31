using Alachemin.Core.Geometry;
using Alachemin.Core.Pipeline;
using Alachemin.Core.Reading;
using Alachemin.Core.Settings;
using Xunit;

namespace Alachemin.Core.Tests;

/// <summary>Canlı denemede (01.12.2026) görülen: görev ipucu konuşmacı sanıldı, vurgulu sözcükler başa geçti, çeviri küçük kaldı.</summary>
public class ObjectiveAndOrderTests
{
    [Theory]
    [InlineData("Follow Mutandis: Follow the Mutandis agent")]
    [InlineData("Go to: the marker")]
    [InlineData("Find Kyle: in the barn")]
    public void Objective_label_is_not_a_speaker(string text)
    {
        var (speaker, body) = TextTools.SplitSpeaker(text);
        Assert.Null(speaker);
        Assert.Equal(text, body);
    }

    [Fact]
    public void Real_speaker_still_splits() =>
        Assert.Equal(("Mutandis Agent", "It'll be worth your while."), TextTools.SplitSpeaker("Mutandis Agent: It'll be worth your while."));

    [Fact]
    public void Highlighted_words_on_same_row_are_read_left_to_right()
    {
        // OCR vurgulu kısmı ayrı kutu olarak, biraz yukarıda ve önce verdi.
        var lines = new List<OcrLine>
        {
            new("Mutandis agent", 0.50, 0.900, 0.08, 0.022),
            new("Follow the", 0.43, 0.903, 0.07, 0.020),
        };
        Assert.Equal("Follow the Mutandis agent", TextTools.JoinLines(BlockGrouper.InReadingOrder(lines)));
    }

    [Fact]
    public void Separate_rows_stay_top_to_bottom()
    {
        var lines = new List<OcrLine>
        {
            new("second line", 0.40, 0.93, 0.2, 0.02),
            new("first line", 0.45, 0.90, 0.1, 0.02),
        };
        Assert.Equal("first line second line", TextTools.JoinLines(BlockGrouper.InReadingOrder(lines)));
    }

    [Fact]
    public void Small_source_text_does_not_shrink_translation_below_minimum()
    {
        var geo = new SourceGeometry(new NormRect(0.4, 0.9, 0.6, 0.92), 0.02, 1);
        var l = OverlayLayout.Compute(new NormRect(0.1, 0.7, 0.9, 0.97), geo, OverlayPlacement.Above, 100);
        Assert.Equal(OverlayLayout.MinLineHeight, l.LineHeight, 6);
        Assert.True(l.Band.Bottom <= 0.9, "Üstte modunda çeviri oyun yazısını kapatmamalı");
    }

    [Fact]
    public void Default_placement_is_above() => Assert.Equal(OverlayPlacement.Above, new AppSettings().Placement);
}

/// <summary>Sabit boy + sabit çerçeve (01.12.2026): çeviri satırdan satıra boy değiştirmesin.</summary>
public class StableSizeTests
{
    private static readonly NormRect Area = new(0.1, 0.7, 0.9, 0.97);

    [Theory]
    [InlineData(0.015)]
    [InlineData(0.03)]
    [InlineData(0.06)]
    public void Fixed_size_ignores_measured_game_text(double measured)
    {
        var geo = new SourceGeometry(new NormRect(0.4, 0.9, 0.6, 0.9 + measured), measured, 1);
        var l = OverlayLayout.Compute(Area, geo, OverlayPlacement.Above, 100, null, fixedSize: true, maxLines: 3);
        Assert.Equal(OverlayLayout.FixedLineHeight, l.LineHeight, 6);
    }

    [Fact]
    public void Band_fits_max_lines_plus_speaker_so_text_never_shrinks()
    {
        var l = OverlayLayout.Compute(Area, null, OverlayPlacement.Above, 100, null, fixedSize: true, maxLines: 3);
        Assert.True(l.Band.Height >= l.LineHeight * OverlayLayout.NeededLines(3) - 1e-9);
    }

    [Fact]
    public void Defaults_are_fixed_size_and_frame()
    {
        var st = new SubtitleStyle();
        Assert.True(st.FixedSize);
        Assert.True(st.Frame);
    }

    [Fact]
    public void Old_settings_without_new_fields_get_frame_and_fixed_size()
    {
        var st = System.Text.Json.JsonSerializer.Deserialize<SubtitleStyle>("{\"fontFamily\":\"Arial\",\"boxFullWidth\":false}", AppSettings.JsonOptions)!;
        Assert.True(st.FixedSize);
        Assert.True(st.Frame);
    }
}

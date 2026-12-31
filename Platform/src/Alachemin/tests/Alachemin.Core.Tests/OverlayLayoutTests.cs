using Alachemin.Core.Geometry;
using Alachemin.Core.Pipeline;
using Alachemin.Core.Settings;
using Xunit;

namespace Alachemin.Core.Tests;

public class OverlayLayoutTests
{
    private static readonly NormRect Area = new(0.1, 0.7, 0.9, 1.0);
    private static readonly SourceGeometry Geo = new(new NormRect(0.3, 0.84, 0.7, 0.89), 0.045, 1);

    [Fact]
    public void Cover_centers_on_original_text()
    {
        var l = OverlayLayout.Compute(Area, Geo, OverlayPlacement.Cover, 100);
        Assert.Equal(0.865, (l.Band.Top + l.Band.Bottom) / 2, 3);
        Assert.Equal(BandAnchor.Center, l.Anchor);
    }

    [Fact]
    public void Above_ends_before_original_text()
    {
        var l = OverlayLayout.Compute(Area, Geo, OverlayPlacement.Above, 100);
        Assert.True(l.Band.Bottom <= 0.84);
    }

    [Theory]
    [InlineData(OverlayPlacement.Cover)]
    [InlineData(OverlayPlacement.Above)]
    [InlineData(OverlayPlacement.Bottom)]
    [InlineData(OverlayPlacement.Top)]
    public void Band_stays_inside_window(OverlayPlacement p)
    {
        var edge = new SourceGeometry(new NormRect(0.3, 0.95, 0.7, 0.995), 0.045, 1);
        var l = OverlayLayout.Compute(Area, edge, p, 200);
        Assert.InRange(l.Band.Top, 0, 1);
        Assert.InRange(l.Band.Bottom, 0, 1);
    }

    [Fact]
    public void Scale_multiplies_line_height_and_has_default_without_measurement()
    {
        Assert.Equal(0.09, OverlayLayout.Compute(Area, Geo, OverlayPlacement.Cover, 200).LineHeight, 6);
        Assert.Equal(OverlayLayout.DefaultLineHeight, OverlayLayout.Compute(Area, null, OverlayPlacement.Cover, 100).LineHeight, 6);
    }
}

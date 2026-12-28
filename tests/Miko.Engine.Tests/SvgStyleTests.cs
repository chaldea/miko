using Miko.Common;
using Miko.Graphics;
using Xunit;

namespace Miko.Engine.Tests;

public class SvgStyleTests
{
    [Theory]
    [InlineData(126)] // Default 48 dp at 420 dpi
    [InlineData(147)] // Item 56 dp at 420 dpi
    public void IonicThumbnailKeepsBothBlueRingsAndBackground(int size)
    {
        using var surface = GraphicsDevice.Software.CreateSurface(size, size)!;
        var data = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "thumbnail.svg"));
        using var image = surface.Context.Graphics.DecodeImage(data);
        Assert.NotNull(image);
        Assert.True(image.IsVector);
        surface.Context.DrawImage(image, new RectF(0, 0, size, size));

        // Sample the horizontal radius well away from antialiased edges.
        var background = Color.FromHex("#c5dbff");
        var ring = Color.FromHex("#82aeff");
        int y = size / 2;
        Assert.Equal(background, surface.GetPixel(1, y));
        Assert.Equal(ring, surface.GetPixel(size / 5, y));
        Assert.Equal(background, surface.GetPixel(size * 3 / 10, y));
        Assert.Equal(ring, surface.GetPixel(size * 3 / 8, y));
        Assert.Equal(background, surface.GetPixel(size / 2, y));
    }

    [Fact]
    public void ClassRulesUseDocumentOrderBetweenAttributesAndInlineStyles()
    {
        using var surface = GraphicsDevice.Software.CreateSurface(50, 10)!;
        using var image = surface.Context.Graphics.DecodeImage("""
            <svg viewBox="0 0 50 10">
              <style>.early { fill: red; }</style>
              <rect class="late early" width="10" height="10" fill="white"/>
              <rect class="late" x="10" width="10" height="10" style="fill:#0f0"/>
              <g class="alias"><rect x="20" width="10" height="10"/></g>
              <rect class="later" x="30" width="10" height="10"/>
              <rect class="early" x="40" width="10" height="10"/>
              <style>/* shared palette */ .late, .alias { fill: blue }</style>
            </svg>
            """u8);
        Assert.NotNull(image);
        surface.Context.DrawImage(image, new RectF(0, 0, 50, 10));
        Assert.Equal(Color.Blue, surface.GetPixel(5, 5));
        Assert.Equal(Color.Green, surface.GetPixel(15, 5));
        Assert.Equal(Color.Blue, surface.GetPixel(25, 5));
        Assert.Equal(Color.Black, surface.GetPixel(35, 5));
        Assert.Equal(Color.Red, surface.GetPixel(45, 5));
    }
}

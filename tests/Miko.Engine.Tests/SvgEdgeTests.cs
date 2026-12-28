using Miko.Common;
using Miko.Graphics;
using Miko.Platform.Resources;
using Xunit;

namespace Miko.Engine.Tests;

public class SvgEdgeTests
{
    [Theory]
    [InlineData(48, 144)] // 3x device preview
    [InlineData(56, 147)] // 2.625x device preview
    public async Task SimulatorPreviewPreservesRingEdges(int size, int pixels)
    {
        var image = await new ResourceManager().LoadAsync(Path.Combine(AppContext.BaseDirectory, "thumbnail.svg"));
        Assert.NotNull(image);
        using var app = GraphicsDevice.Software.CreateSurface(pixels, pixels)!;
        app.Context.DrawImage(image, new(0, 0, pixels, pixels));
        using var snapshot = app.Snapshot();
        using var preview = GraphicsDevice.Software.CreateSurface(size, size)!;
        preview.Context.DrawImage(snapshot, new(0, 0, size, size), ImageSampling.Cubic);
        CheckRingEdges(preview, size);
    }

    [Fact]
    public void PreviewSharesFractionalTexelsBetweenAdjacentPixels()
    {
        using var app = GraphicsDevice.Software.CreateSurface(5, 1)!;
        app.Context.Clear(Color.Transparent);
        app.Context.FillRect(new(0, 0, 1, 1), Color.Red);
        app.Context.FillRect(new(2, 0, 1, 1), Color.Red);
        using var snapshot = app.Snapshot();
        using var preview = GraphicsDevice.Software.CreateSurface(2, 1)!;
        preview.Context.Clear(Color.Transparent);
        preview.Context.DrawImage(snapshot, new(0, 0, 2, 1), ImageSampling.Cubic);

        // Each output covers 2.5 texels and shares half of the middle texel.
        Assert.Equal(new Color(255, 0, 0, 153), preview.GetPixel(0, 0));
        Assert.Equal(new Color(255, 0, 0, 51), preview.GetPixel(1, 0));
    }

    [Theory]
    [InlineData(48)]
    [InlineData(126)]
    [InlineData(147)]
    public async Task LoadedThumbnailKeepsAntialiasedRingsAtDisplaySize(int size)
    {
        var loader = new ResourceManager();
        var image = await loader.LoadAsync(Path.Combine(AppContext.BaseDirectory, "thumbnail.svg"));
        Assert.NotNull(image);
        using var surface = GraphicsDevice.Software.CreateSurface(size, size)!;
        surface.Context.DrawImage(image, new RectF(0, 0, size, size));
        Assert.True(image.IsVector);
        CheckRingEdges(surface, size);
    }

    private static void CheckRingEdges(RenderSurface surface, int size)
    {
        // Count high-contrast jumps along both axes inside the thumbnail.
        // Sampling the old 512px snapshot skips most of the ring transitions.
        int jumps = 0, transitions = 0;
        for (int y = 1; y < size - 1; y++)
        for (int x = 1; x < size - 1; x++)
        {
            int red = surface.GetPixel(x, y).R;
            if (red > 131 && red < 196) transitions++;
            if (Math.Abs(red - surface.GetPixel(x + 1, y).R) > 60) jumps++;
            if (Math.Abs(red - surface.GetPixel(x, y + 1).R) > 60) jumps++;
        }
        Assert.True(transitions > 4 * size && jumps < 2 * size,
            $"At {size}px: {transitions} transition pixels, {jumps} near-binary edges");
    }

    [Theory]
    [InlineData("""<circle cx="8" cy="8" r="6"/>""")]
    [InlineData("""<path d="M2 8A6 6 0 1 1 14 8A6 6 0 1 1 2 8Z"/>""")]
    [InlineData("""<path d="M2 8C2 4.6863 4.6863 2 8 2S14 4.6863 14 8 11.3137 14 8 14 2 11.3137 2 8Z"/>""")]
    public void EnlargedCurvesStayWithinOnePixelOfTheCircle(string shape)
    {
        using var surface = GraphicsDevice.Software.CreateSurface(512, 512)!;
        var data = System.Text.Encoding.UTF8.GetBytes($"<svg viewBox='0 0 16 16'>{shape}</svg>");
        using var image = surface.Context.Graphics.DecodeImage(data);
        Assert.NotNull(image);
        surface.Context.DrawImage(image, new RectF(0, 0, 16, 16));
        surface.Context.Clear(Color.Transparent);
        surface.Context.Scale(2, 2);
        surface.Context.DrawImage(image, new RectF(0, 0, 256, 256));

        int wrong = 0;
        for (int y = 0; y < 512; y++)
        for (int x = 0; x < 512; x++)
        {
            double dx = x + .5 - 256, dy = y + .5 - 256;
            double distance = Math.Sqrt(dx * dx + dy * dy) - 192;
            if (Math.Abs(distance) >= 1 && surface.GetPixel(x, y).A != (distance < 0 ? 255 : 0)) wrong++;
        }
        Assert.Equal(0, wrong);
    }

    [Fact]
    public void ShallowEdgeRetainsFractionalCoverage()
    {
        using var surface = GraphicsDevice.Software.CreateSurface(64, 8)!;
        using var image = surface.Context.Graphics.DecodeImage(
            """<svg viewBox="0 0 64 8"><path d="M0 2L64 3V8H0Z"/></svg>"""u8);
        Assert.NotNull(image);
        surface.Context.DrawImage(image, new RectF(0, 0, 64, 8));
        for (int x = 0; x < 64; x++)
        {
            double coverage = 255 * (1 - (x + .5) / 64);
            Assert.InRange(Math.Abs(surface.GetPixel(x, 2).A - coverage), 0, 8);
        }
    }
}

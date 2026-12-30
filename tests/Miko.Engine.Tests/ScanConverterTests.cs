using Miko.Graphics.Default;
using Xunit;

namespace Miko.Engine.Tests;

public class ScanConverterTests
{
    [Theory]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [InlineData(32, false)]
    [InlineData(32, true)]
    public void RoundJoinsMatchSeparateSegmentsAcrossClippedRows(int samples, bool evenOdd)
    {
        using var path = new RasterPath();
        using var segments = new RasterPath();
        for (int j = 0; j < 2; j++)
        {
            float y = j * 8 + .5f / samples;
            path.MoveTo(-2, y);
            for (int i = 1; i <= 17; i++)
            {
                var a = path.Current;
                float x = i * 2.25f, end = y + (i % 3 == 0 ? -4 : 13);
                path.LineTo(x, end);
                segments.MoveTo(a.X, a.Y);
                segments.LineTo(x, end);
            }
        }

        using var paint = new RasterPaint
        {
            Style = RasterPaintStyle.Stroke, StrokeCap = RasterStrokeCap.Round,
            StrokeWidth = 3.125f, EvenOdd = evenOdd, CoverageSamples = samples
        };
        using var expected = new RasterBitmap(38, 24);
        using var actual = new RasterBitmap(38, 24);
        using var canvas = new RasterCanvas(actual);
        canvas.ClipRect(new(1, 1, 37, 23));
        canvas.DrawPath(path, paint);
        // Narrow damage clips use the direct edge scan. Keep the two caps at
        // each join in the reference, including for even-odd cancellation.
        for (int y = 1; y < 23; y++)
        {
            using var clipped = new RasterCanvas(expected);
            clipped.ClipRect(new(1, y, 37, y + 1));
            clipped.DrawPath(segments, paint);
        }
        Assert.Contains(actual.Pixels, pixel => pixel != 0);
        Assert.Equal(expected.Pixels, actual.Pixels);
    }

    [Fact]
    public void GlyphMaskMatchesAlphaOfPaintedOutline()
    {
        using var path = new RasterPath();
        path.MoveTo(-3, -5);
        path.QuadTo(3, -9, 15, 2);
        path.LineTo(4, 14);
        path.Close();
        using var bitmap = new RasterBitmap(32, 32);
        using var canvas = new RasterCanvas(bitmap);
        canvas.Translate(5, 10);
        canvas.Scale(1.5f);
        canvas.DrawPath(path, new());
        var coverage = RasterCanvas.GlyphCoverage(path, -5, -10, 32, 32, 1.5f);
        Assert.Equal(Array.ConvertAll(bitmap.Pixels, p => (byte)(p >> 24)), coverage);
    }
}

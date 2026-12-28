using System.Numerics;
using Miko.Graphics;
using Miko.Graphics.Default;
using Xunit;

namespace Miko.Engine.Tests;

public class TextureCompositionTests
{
    private sealed class Recorder : GpuDevice
    {
        private int next;
        internal readonly HashSet<nint> Live = [];
        internal readonly List<(GpuBatch Batch, GpuVertex[] Vertices)> Draws = [];
        internal readonly Dictionary<nint, Array> Uploads = [];

        protected override GpuTexture Allocate(int width, int height, bool renderable, bool alpha)
        {
            Live.Add(++next);
            return new(next, width, height, renderable ? next : 0);
        }

        protected override void Delete(GpuTexture texture) => Assert.True(Live.Remove(texture.Handle));
        protected override void Update(GpuTexture t, int x, int y, int width, int height, Array data, bool alpha)
            => Uploads[t.Handle] = data is byte[] bytes ? bytes[..(width * height)] : data;
        protected override void Submit(GpuBatch batch, GpuVertex[] data, int count)
        {
            Assert.Contains(batch.Target.Handle, Live);
            Assert.NotEqual(batch.Target.Handle, batch.Source.Handle);
            Draws.Add((batch, data[..count]));
        }
        protected override void Download(GpuTexture texture, uint[] destination)
            => throw new InvalidOperationException("Drawing must not read back a GPU surface.");
        protected override void Commit() { }
    }

    private sealed class Frame(Recorder owner) : TextureImage(owner, new(4000, 3840, 2160))
    {
        internal override GpuMode Mode => GpuMode.External;
        public override bool ReadPixels(Span<byte> destination, ImagePixelFormat format, int rowBytes = 0)
            => throw new InvalidOperationException("Drawing must not read decoder pixels.");
    }

    [Fact]
    public void RotatedVideoKeepsTransformedCorners()
    {
        using var device = new Recorder();
        using var surface = device.CreateSurface(16, 16)!;
        var context = (DefaultDrawingContext)surface.Context;
        context.Clear(Miko.Common.Color.White);
        context.Translate(8, 2);
        context.Rotate(45);
        context.DrawImage(new Frame(device), new(0, 0, 8, 8));
        surface.Flush();
        var vertices = Assert.Single(device.Draws, x => x.Batch.External).Vertices;
        Assert.Equal(new Vector4(0, -.75f, 0, 0), vertices[0].PositionUv);
        Assert.InRange(vertices[5].MaskUv.W, 13.31f, 13.32f);
        Assert.Empty(device.Uploads);
    }

    [Fact]
    public void BackgroundVideoAndBatchedControlsStayInOrderWithoutFrameUploads()
    {
        using var device = new Recorder();
        using var surface = device.CreateSurface(12, 10)!;
        var context = (DefaultDrawingContext)surface.Context;
        context.Canvas.Clear(RasterColors.White);
        context.Save();
        context.ClipRect(new(3, 2, 6, 6));
        context.Translate(0, 10);
        context.Scale(1, -1);
        context.Painter.DrawImage(new Frame(device), new(1, 1, 10, 8));
        context.Restore();
        context.FillRect(new(4, 4, 1, 1), new(255, 0, 0));
        context.FillRect(new(5, 5, 1, 1), new(0, 255, 0));
        surface.Flush();
        Assert.Equal(3, device.Draws.Count);
        Assert.Equal(Vector4.One, device.Draws[0].Vertices[0].Color);
        var video = device.Draws[1];
        Assert.True(video.Batch.External);
        Assert.Equal(new Vector4(3, 2, 9, 8), video.Vertices[0].Clip);
        Assert.Equal(9, video.Vertices[0].MaskUv.W);
        Assert.Equal(1, video.Vertices[5].MaskUv.W);
        Assert.Equal(12, device.Draws[2].Vertices.Length);
        Assert.Empty(device.Uploads);
    }

    [Fact]
    public void RoundedGroupAndPageFadeStayOnDevice()
    {
        using var device = new Recorder();
        using var surface = device.CreateSurface(16, 16)!;
        var context = (DefaultDrawingContext)surface.Context;
        var canvas = context.Canvas;
        canvas.Clear(RasterColors.White);
        context.Save();
        context.ClipRoundRect(new(2, 2, 12, 12), 5);
        canvas.SaveLayer(new RasterPaint { Color = new(0, 0, 0, 128) });
        context.DrawImage(new Frame(device), new(2, 2, 12, 12));
        context.FillRect(new(4, 4, 2, 2), new(255, 0, 0));
        canvas.Restore();
        context.Restore();
        using var snapshot = canvas.CapturePage(canvas.TotalMatrix)!;
        canvas.Clear(RasterColors.White);
        Assert.True(snapshot.TryBlend(canvas, .5f));
        surface.Flush();
        var group = Assert.Single(device.Draws, d => d.Batch.Mask.Handle != 0);
        Assert.Equal(128f / 255, group.Vertices[0].Color.W);
        var mask = Assert.IsType<byte[]>(device.Uploads[group.Batch.Mask.Handle]);
        Assert.Equal(0, mask[0]);
        Assert.Equal(255, mask[6 * 12 + 6]);
        Assert.Equal(Assert.Single(device.Draws, d => d.Batch.External).Batch.Target, group.Batch.Source);
        Assert.Equal(group.Batch.Target, device.Draws[^1].Batch.Source);
        Assert.Equal(127f / 255, device.Draws[^1].Vertices[0].Color.W);
    }

    [Fact]
    public void ImageUploadsOnceAndSnapshotSurvivesCachePurge()
    {
        var device = new Recorder();
        using var surface = device.CreateSurface(32, 32)!;
        var context = (DefaultDrawingContext)surface.Context;
        using var image = device.CreateImage(1, 1, ImagePixelFormat.Rgba8888, new byte[] { 0, 0, 255, 255 })!;
        context.DrawImage(image, new(0, 0, 8, 8));
        context.DrawImage(image, new(8, 0, 8, 8));
        using var snapshot = surface.Snapshot();
        device.PurgeAllResources();
        Assert.Single(device.Uploads);
        context.DrawImage(snapshot, new(0, 0, 32, 32));
        surface.Flush();
        Assert.Contains(device.Draws[^1].Batch.Source.Handle, device.Live);
        device.Dispose();
        Assert.Empty(device.Live);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void FractionalClipUploadMatchesSoftwareCoverage(bool nested, bool difference)
    {
        const int w = 83, h = 49;
        using var device = new Recorder();
        using var surface = device.CreateSurface(w, h)!;
        using var bitmap = new RasterBitmap(w, h);
        using var software = new RasterCanvas(bitmap);
        foreach (var canvas in new[] { software, ((DefaultDrawingContext)surface.Context).Canvas })
        {
            if (nested)
                canvas.ClipRoundRect(new(new(1.5f, 2, 78, 45.75f), 12), true);
            Assert.True(canvas.TryClipRounded(new(.25f, .75f, 82.25f, 48.25f), 18, 6, 0, 15));
            if (difference)
                canvas.ClipRect(new(20.25f, 9, 60, 32), RasterClipOperation.Difference, true);
            canvas.Clear(RasterColors.White);
        }
        surface.Flush();
        var draw = Assert.Single(device.Draws, d => d.Batch.Mask.Handle != 0);
        var data = Assert.IsType<byte[]>(device.Uploads[draw.Batch.Mask.Handle]);
        int left = difference ? 1 : 0, top = difference ? 2 : 0;
        for (int y = 0; y < draw.Batch.Mask.Height; y++)
        for (int x = 0; x < draw.Batch.Mask.Width; x++)
            Assert.Equal(bitmap.GetPixel(x + left, y + top).Alpha, data[y * draw.Batch.Mask.Width + x]);
    }

    [Fact]
    public void ScrollingRoundedClipReusesIntegerOffsetsButKeepsFractionalEdges()
    {
        using var device = new Recorder();
        using var surface = device.CreateSurface(1080, 2400)!;
        var canvas = ((DefaultDrawingContext)surface.Context).Canvas;
        foreach (float offset in new[] { -63f, 14f, 14.5f })
        {
            canvas.Save();
            canvas.Translate(0, offset);
            canvas.ClipRoundRect(new(new(26, .25f, 1054, 473), 24), true);
            canvas.Clear(RasterColors.White);
            canvas.Restore();
            surface.Flush();
        }
        var masks = device.Draws.Where(d => d.Batch.Mask.Handle != 0).Select(d => d.Batch.Mask).ToArray();
        Assert.Equal(3, masks.Length);
        Assert.Equal(masks[0], masks[1]);
        Assert.NotEqual(masks[1], masks[2]);
        Assert.Equal(2, device.Uploads.Count);
        Assert.NotEqual(((byte[])device.Uploads[masks[0].Handle])[500],
            ((byte[])device.Uploads[masks[2].Handle])[500]);
    }

    [Fact]
    public void RepeatedGlyphsShareOneAtlasAndBatch()
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Inter.ttf"));
        using var face = RasterTypeface.FromStream(input);
        using var font = new RasterFont(face!, 16);
        using var device = new Recorder();
        using var surface = device.CreateSurface(96, 32)!;
        var canvas = ((DefaultDrawingContext)surface.Context).Canvas;
        canvas.DrawText("AAA", 4, 22, RasterTextAlign.Left, font, new());
        surface.Flush();
        var text = Assert.Single(device.Draws, draw => draw.Vertices[0].Parameters.X == (int)GpuMode.Glyph);
        Assert.Equal(18, text.Vertices.Length);
        Assert.Equal(Assert.Single(device.Uploads).Key, text.Batch.Source.Handle);
        Assert.True(text.Batch.Nearest);
    }

    [Fact]
    public void FilteredBackdropDoesNotDownloadOrUploadTheWindow()
    {
        using var device = new Recorder();
        using var surface = device.CreateSurface(32, 32)!;
        var context = (DefaultDrawingContext)surface.Context;
        context.DrawImage(new Frame(device), new(0, 0, 32, 32));
        var matrix = RasterColorFilter.CreateColorMatrix(
            [0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 1, 0]);
        var effect = RasterImageFilter.CreateColorFilter(matrix, RasterImageFilter.CreateBlur(2, 2));
        context.Canvas.SaveLayer(new RasterCanvasSaveLayerRec(new(4, 4, 28, 28), new(), effect, default));
        context.Canvas.Restore();
        surface.Flush();
        Assert.Equal(2, device.Draws.Count(draw => draw.Vertices[0].Parameters.X == (int)GpuMode.Blur));
        var filter = Assert.Single(device.Draws, draw => draw.Batch.Rows != null);
        Assert.Equal(24, filter.Batch.Target.Width);
        Assert.Empty(device.Uploads);
    }

    [Fact]
    public void ScrollingBoxReusesBoundedShadowInsteadOfBuildingAWindowMask()
    {
        using var device = new Recorder();
        using var surface = device.CreateSurface(1080, 2400)!;
        var canvas = ((DefaultDrawingContext)surface.Context).Canvas;
        var box = new RasterRect(10, 10, 110, 50);
        for (int i = 0; i < 2; i++)
        {
            Assert.True(canvas.TryDrawBoxShadow(box, box, 4, 4, 4, 4, 0, RasterColors.White, 3));
            surface.Flush();
            canvas.Translate(0, 5);
        }
        Assert.Equal(2, device.Draws.Count(draw => draw.Vertices[0].Parameters.X == (int)GpuMode.Blur));
        Assert.NotEmpty(device.Uploads);
        Assert.All(device.Uploads.Values, upload => Assert.InRange(upload.Length, 1, 118 * 58));
        Assert.Equal(118, device.Draws[^1].Batch.Source.Width);
    }
}

using Miko.Graphics;
using Miko.Graphics.Default;
using Xunit;

namespace Miko.Engine.Tests;

public class VideoRasterTests
{
    [Fact]
    public void BgrxFramesIgnorePaddingAndKeepAnIndependentOpaqueCopy()
    {
        // Two rows with a padded stride. Five columns exercise both vector and scalar conversion.
        byte[] bytes = new byte[44];
        for (int y = 0; y < 2; y++)
        for (int x = 0; x < 5; x++)
        {
            int offset = 24 * y + 4 * x;
            bytes[offset] = (byte)(x + 1);
            bytes[offset + 1] = (byte)(y + 10);
            bytes[offset + 2] = 100;
        }
        using var image = GraphicsDevice.Software.CreateImage(5, 2, ImagePixelFormat.Bgrx8888, bytes, 24)!;
        Array.Clear(bytes);
        byte[] rgba = new byte[40];
        Assert.True(image.ReadPixels(rgba, ImagePixelFormat.Rgba8888));
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(100, rgba[i * 4]);
            Assert.Equal(10 + i / 5, rgba[i * 4 + 1]);
            Assert.Equal(1 + i % 5, rgba[i * 4 + 2]);
            Assert.Equal(255, rgba[i * 4 + 3]);
        }
    }

    [Fact]
    public void OpaqueVideoFramesDoNotAllocateAResizedBitmapPerFrame()
    {
        using var surface = GraphicsDevice.Software.CreateSurface(640, 360)!;
        var painter = ((DefaultDrawingContext)surface.Context).Painter;
        var data = new byte[16 * 9 * 4];
        void Draw(byte red)
        {
            data[0] = red;
            using var frame = GraphicsDevice.Software.CreateImage(16, 9, ImagePixelFormat.Rgbx8888, data)!;
            painter.DrawImage(frame, new(0, 0, 640, 360));
        }

        Draw(42);
        Assert.Equal(42, surface.GetPixel(1, 1).R);
        long start = GC.GetAllocatedBytesForCurrentThread();
        Draw(175);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(175, surface.GetPixel(1, 1).R);
        Assert.True(allocated < 16_384, $"Allocated {allocated} bytes for a 16x9 video frame.");
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-0.35f, 0.2f, false)]
    [InlineData(0.25f, -0.45f, true)]
    public void VideoScalingPreservesCropOrientationAndGroupOpacity(float dx, float dy, bool flip)
    {
        byte[] data = [20, 0, 0, 0, 90, 0, 0, 0, 160, 0, 0, 0, 230, 0, 0, 0];
        using var image = GraphicsDevice.Software.CreateImage(2, 2, ImagePixelFormat.Rgbx8888, data)!;
        using var target = new RasterBitmap(12, 10);
        using var canvas = new RasterCanvas(target);
        canvas.Clear(RasterColors.White);
        canvas.ClipRect(new(1, 2, 10, 8));
        canvas.SaveLayer(new RasterPaint { Color = new(0, 0, 0, 128) });
        canvas.Translate(dx, dy + (flip ? 10 : 0));
        if (flip) canvas.Scale(1, -1);
        canvas.DrawImage(DefaultImage.Require(image).ToSKImage()!, new(0, 0, 12, 10), RasterSamplingOptions.Default);
        canvas.Restore();
        for (int y = 0; y < 10; y++)
        for (int x = 0; x < 12; x++)
        {
            int row = (y < 5) ^ flip ? 0 : 1;
            var pixel = new RasterColor(data[row * 8 + (x < 6 ? 0 : 4)], 0, 0);
            uint expected = x >= 1 && x < 10 && y >= 2 && y < 8
                ? RasterColor.Over(RasterColor.Scale(pixel.Packed, 128), RasterColors.White.Packed)
                : RasterColors.White.Packed;
            Assert.Equal(expected, target.Pixels[y * 12 + x]);
        }
    }
}

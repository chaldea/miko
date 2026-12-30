using Miko.Graphics;
using Miko.Graphics.Default;
using Miko.Platform.Resources;
using Xunit;

namespace Miko.Engine.Tests;

public class WebpTests
{
    // 3x2 synthetic images encoded with libwebp, independent of the decoder under test.
    private const string Lossy = "UklGRkAAAABXRUJQVlA4IDQAAAAQAgCdASoDAAIAAIAIJaACdLoB+AH6AAPIAP755wP/tyHl+FT/9ww//6dgQvZzC/+m8AAA";
    private const string Lossless = "UklGRjoAAABXRUJQVlA4TC0AAAAvAkAAEBcgEEhxKKMtICjyfzQhQUL0/1mrgKDouuUCuu+gIG0DFptodyL6HwcA";

    [Fact]
    public async Task ResourceLoaderDefersPackagedWebpUntilItIsPainted()
    {
        var assemblies = new ResourceAssemblyProvider();
        assemblies.AddAssembly(typeof(WebpTests).Assembly);
        var loader = new ResourceManager(assemblyProvider: assemblies);
        using var image = Assert.IsType<DefaultImage>(await loader.LoadAsync("res://poster.webp"));
        Assert.Equal((3, 2), (image.Width, image.Height));
        Assert.NotNull(image.Bitmap);
        Assert.True(image.Bitmap.IsDeferred);
        using var surface = GraphicsDevice.Software.CreateSurface(3, 2)!;
        surface.Context.DrawImage(image, new Miko.Common.RectF(0, 0, 3, 2));
        Assert.False(image.Bitmap.IsDeferred);
        Assert.InRange(surface.GetPixel(0, 0).R, 250, 255);
    }

    [Theory]
    [InlineData(Lossy)]
    [InlineData(Lossless)]
    public void PackagedWebpDecodesOnFirstDrawAndRetainsIntrinsicSize(string encoded)
    {
        using var stream = new MemoryStream(Convert.FromBase64String(encoded));
        using var bitmap = RasterBitmap.DecodeResource(stream);
        Assert.NotNull(bitmap);
        Assert.Equal((3, 2), (bitmap.Width, bitmap.Height));
        Assert.True(bitmap.IsDeferred);
        var color = bitmap.DecodeForDisplay(1, 1).GetPixel(0, 0);
        Assert.InRange(color.Red, 250, 255);
        Assert.InRange(color.Green, 29, 35);
        Assert.InRange(color.Blue, 5, 11);
        Assert.Equal(255, color.Alpha);
        Assert.False(bitmap.IsDeferred);
        Assert.Same(bitmap, bitmap.DecodeForDisplay(3, 2));
    }

    [Fact]
    public void AlphaIsPremultipliedOnceAndReadBackAsStraightRgba()
    {
        var bytes = Convert.FromBase64String(Lossless);
        using var image = DefaultGraphicsFactory.Instance.DecodeImage(bytes);
        Assert.NotNull(image);
        var pixels = new byte[24];
        Assert.True(image.ReadPixels(pixels, ImagePixelFormat.Rgba8888));
        Assert.Equal(new byte[] { 0, 128, 255, 128 }, pixels[4..8]);
        Assert.Equal(new byte[4], pixels[12..16]);
    }

    [Fact]
    public void OversizedWebpIsRejectedBeforeAllocatingPixels()
    {
        var bytes = Convert.FromBase64String(Lossy);
        // The two 14-bit VP8 dimensions follow the start code.
        bytes[26] = bytes[28] = 0xff;
        bytes[27] = bytes[29] = 0x3f;
        using var stream = new MemoryStream(bytes);
        Assert.Null(RasterBitmap.DecodeResource(stream));
        Assert.Null(RasterBitmap.Decode(bytes));
    }

    [Fact]
    public void TruncatedOrUnrelatedRiffDataDoesNotCreateAnImage()
    {
        var bytes = Convert.FromBase64String(Lossy);
        Assert.Null(DefaultGraphicsFactory.Instance.DecodeImage(bytes.AsSpan(0, 36)));
        Assert.Null(DefaultGraphicsFactory.Instance.DecodeImage("RIFF1234WAVE"u8));
        Assert.Null(DefaultGraphicsFactory.Instance.DecodeImage("RIFF1234WEBP"u8));
    }

    // The digest covers every premultiplied RGBA byte. The samples include a
    // rightmost 4x4 block, an odd-width frame, compressed ALPH and a VP8L palette.
    [Theory]
    [InlineData(
        "UklGRgoBAABXRUJQVlA4IP4AAACwBACdASoQABAAAgA0JbACdDiAOeW9gD9l/SqKWB4mvmj2AP1H3zk2o9ojyafgAPjZUgR/" +
        "/JL/MX3GlBBuT3qbwG/4Sn38855MhTH/xRRkf/+KnneeX6VZqUzlXmPU+0KLuClewSPggQ3L+jvpdtg5gfNuRlpR6MD+uMrf" +
        "VHlZIUcDmf6fUoWNc7MiUmc+MPNguPml0NeS5idX+APHbCa72i34oj/njli/18wnz+jPePPqcyGe5FTt2Esq32M8d/ZfvY1F" +
        "zCa24bisHeZnO9M5rCIAoNkoUY8sqgBn/l2Lkh0ObidY4oswXd9+ZEP/iZIEwPscdHIOqzBedMAAAA==",
        "894FA7B599D43C9434A4DCFD6C5E1622985489300795D151C3577B4B00070F60")]
    [InlineData(
        "UklGRpIAAABXRUJQVlA4WAoAAAAQAAAAEAAAEQAAQUxQSBIAAAABuYzof0BMmgz7h/eMmIA0vwBWUDggWgAAABAEAJ0BKhEA" +
        "EgA+MRSIQqIhIRQGqCADBLKAWI+MANULZcG7m2SqAmoAAP7/wzgO0jCor743hdUsTtgrpc0udPpW4z289Z4lDzlDw3uOQzBB" +
        "RapmPgOPXw8AAA==",
        "C237FD85E20B008F4770ED9169A152A589AA5BE930DE69CAA98609CAF1CDACFC")]
    [InlineData(
        "UklGRjQAAABXRUJQVlA4TCcAAAAvEEAEELmM6H/sIqL/AaVtGzDp+P/t0kKFAAKgoJmAFZgAgJ/L/wAA",
        "AF0ECC05971B6763BEFB37F21FAE811B842F4D8EA7B51A2A9192A7D989125245")]
    [InlineData(
        "UklGRrIAAABXRUJQVlA4TKUAAAAvEEAEEG+gKLYNakYGHb5rVcQlhgIKWBpFlEa2Gs1QBYpm6BuFxV7RUXfSgZpItprqh/I7" +
        "SOTgBIkowwmlmgBAGtbJyUcIEtjEekRwW8LfMEHGcpentWrP5c6XXO3fBTT6TiT1G1HKT4D82nhfwmtQVds29MzDnwoqqKCC" +
        "LCqooIIKKqggzhsiRPR/Gma7e71flQQKipNAwbASKOgggYMsgYLjBTwA",
        "66B839174033371B3F58EA7B4ED2DB89A6B83C9AF9656D7CBCF21B2E8CADDD62")]
    public void DecodedPixelsMatchReference(string data, string expected)
    {
        using var image = RasterBitmap.Decode(Convert.FromBase64String(data));
        Assert.NotNull(image);
        var pixels = System.Runtime.InteropServices.MemoryMarshal.AsBytes(image.Pixels.AsSpan());
        Assert.Equal(expected, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels)));
    }

    [Theory]
    [InlineData(0, new byte[] { 10, 20, 30, 40, 50, 60 })]
    [InlineData(1, new byte[] { 10, 10, 10, 30, 10, 10 })]
    [InlineData(2, new byte[] { 10, 10, 10, 30, 30, 30 })]
    [InlineData(3, new byte[] { 10, 10, 10, 30, 0, 0 })]
    public void RawAlphaFiltersUseReconstructedNeighbors(int filter, byte[] residuals)
    {
        var color = Convert.FromBase64String(Lossy);
        byte[] data =
        [
            .. "RIFF"u8, 98, 0, 0, 0, .. "WEBPVP8X"u8, 10, 0, 0, 0,
            16, 0, 0, 0, 2, 0, 0, 1, 0, 0,
            .. "ALPH"u8, 7, 0, 0, 0, (byte)(filter << 2), .. residuals, 0,
            .. color.AsSpan(12)
        ];
        using var image = RasterBitmap.Decode(data);
        Assert.NotNull(image);
        for (int i = 0; i < 6; i++)
            Assert.Equal((uint)(10 * (i + 1)), image.Pixels[i] >> 24);
    }

    [Fact]
    public void AnimationStillUsesCanvasSizeAndFirstFrameOffset()
    {
        var color = Convert.FromBase64String(Lossy);
        byte[] data =
        [
            .. "RIFF"u8, 120, 0, 0, 0, .. "WEBPVP8X"u8, 10, 0, 0, 0,
            2, 0, 0, 0, 5, 0, 0, 4, 0, 0,
            .. "ANIM"u8, 6, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            .. "ANMF"u8, 76, 0, 0, 0, 1, 0, 0, 1, 0, 0, 2, 0, 0, 1, 0, 0, 100, 0, 0, 2,
            .. color.AsSpan(12)
        ];
        using var image = RasterBitmap.Decode(data);
        Assert.NotNull(image);
        Assert.Equal((6, 5), (image.Width, image.Height));
        for (int y = 0; y < image.Height; y++)
        for (int x = 0; x < image.Width; x++)
        {
            bool inside = x >= 2 && x < 5 && y >= 2 && y < 4;
            Assert.Equal(inside ? 255u : 0u, image.Pixels[y * 6 + x] >> 24);
        }

        data[52] = 2; // x = 4 would put the right edge outside the canvas.
        Assert.Null(RasterBitmap.Decode(data));
    }

    [Theory]
    [InlineData(Lossy, 30)]
    [InlineData(Lossless, 25)]
    public void InvalidBodyFailsSynchronouslyAndIsNotRetriedOnDraw(string data, int start)
    {
        var bytes = Convert.FromBase64String(data);
        bytes.AsSpan(start).Fill(0xff);
        Assert.Null(RasterBitmap.Decode(bytes));
        using var stream = new MemoryStream(bytes);
        using var image = RasterBitmap.DecodeResource(stream);
        Assert.NotNull(image);
        Assert.True(image.IsDeferred);
        Assert.Same(image, image.DecodeForDisplay(3, 2));
        Assert.False(image.IsDeferred);
        Assert.All(image.Pixels, p => Assert.Equal(0u, p));
    }

    [Fact]
    public void CorruptChunkLengthAndUnsupportedLosslessVersionFailSizeProbe()
    {
        var bytes = Convert.FromBase64String(Lossless);
        bytes[19] = 0xff;
        Assert.Null(RasterBitmap.DecodeResource(new MemoryStream(bytes)));
        bytes[19] = 0;
        bytes[24] |= 0x20;
        Assert.Null(RasterBitmap.DecodeResource(new MemoryStream(bytes)));
    }
}

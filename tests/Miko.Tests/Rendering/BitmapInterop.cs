using Miko.Graphics.Default;
using SkiaSharp;

namespace Miko.Tests.Rendering;

internal static class BitmapInterop
{
    // Feed identical pixels to Skia sampling tests and their reference sampler.
    internal static SKBitmap ToSkiaBitmap(this RasterBitmap source)
    {
        var bitmap = new SKBitmap(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(source.Pixels.AsSpan()).CopyTo(bitmap.GetPixelSpan());
        return bitmap;
    }
}

using System.Runtime.InteropServices;

namespace Miko.Graphics;

// CAMetalDrawable textures can be private. Copy from a shared MTLBuffer on the host's
// command queue, ahead of its present command. The command buffer retains the staging buffer.
internal static unsafe class MetalPresenter
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    [DllImport(ObjC, EntryPoint = "sel_registerName")]
    private static extern nint Selector(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint Buffer(nint receiver, nint selector, nint length, nint options);
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Triple(nint X, nint Y, nint Z);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void Copy(nint receiver, nint selector, nint buffer, nint offset, nint stride, nint imageBytes,
        Triple size, nint texture, nint slice, nint level, Triple origin);

    internal static void CopyPixels(SKBitmap bitmap, nint contents, int stride)
    {
        byte* dst = (byte*)contents;
        var pixels = bitmap.Pixels.AsSpan();
        for (int y = 0; y < bitmap.Height; y++)
        {
            var row = new Span<uint>(dst + y * stride, bitmap.Width);
            SKBitmap.CopyBgraRow(pixels.Slice(y * bitmap.Width, bitmap.Width), row);
        }
    }

    internal static void Upload(nint device, nint queue, nint texture, SKBitmap bitmap)
    {
        int stride = checked((bitmap.Width * 4 + 255) & ~255);
        int length = checked(stride * bitmap.Height);
        nint buffer = Buffer(device, Selector("newBufferWithLength:options:"), length, 0);
        if (buffer == 0) throw new OutOfMemoryException();
        try
        {
            CopyPixels(bitmap, Send(buffer, Selector("contents")), stride);
            var command = Send(queue, Selector("commandBuffer"));
            var blit = Send(command, Selector("blitCommandEncoder"));
            Copy(blit, Selector("copyFromBuffer:sourceOffset:sourceBytesPerRow:sourceBytesPerImage:sourceSize:toTexture:destinationSlice:destinationLevel:destinationOrigin:"),
                buffer, 0, stride, length, new(bitmap.Width, bitmap.Height, 1), texture, 0, 0, default);
            Send(blit, Selector("endEncoding"));
            Send(command, Selector("commit"));
        }
        finally { Send(buffer, Selector("release")); }
    }
}

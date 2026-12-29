using System.Runtime.InteropServices;

namespace Miko.Graphics;

// CAMetalDrawable textures can be private. Copy from a shared MTLBuffer on the host's
// command queue, ahead of its present command. The command buffer retains the staging buffer.
internal sealed class MetalPresenter(IGraphicsFactory graphics, nint deviceHandle, nint queueHandle) : GraphicsDevice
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

    private Action? _upload;
    public override GraphicsBackend Backend => GraphicsBackend.Metal;
    public override RenderSurface? CreateSurface(int width, int height, bool subpixelText = false)
        => width > 0 && height > 0 ? graphics.CreateSurface(width, height) : null;

    public override RenderSurface? CreateMetalSurface(IntPtr texture, int width, int height)
    {
        var surface = CreateSurface(width, height);
        if (surface != null) _upload = () => Upload(deviceHandle, queueHandle, texture, surface);
        return surface;
    }

    public override void Flush()
    {
        var upload = _upload;
        _upload = null;
        upload?.Invoke();
    }

    public override void Dispose() => _upload = null;

    internal static void Upload(nint device, nint queue, nint texture, RenderSurface bitmap)
    {
        int stride = checked((bitmap.Width * 4 + 255) & ~255);
        int length = checked(stride * bitmap.Height);
        nint buffer = Buffer(device, Selector("newBufferWithLength:options:"), length, 0);
        if (buffer == 0) throw new OutOfMemoryException();
        try
        {
            bitmap.CopyBgra(Send(buffer, Selector("contents")), stride);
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

using System.Runtime.InteropServices;

namespace Miko.Graphics;

internal sealed class GlPresentation(IGraphicsFactory graphics, Func<string, IntPtr>? resolve) : GraphicsDevice
{
    private Action? _present;
    public static GraphicsDevice Create(IGraphicsFactory graphics, Func<string, IntPtr>? resolve = null)
        => graphics is IGraphicsDeviceFactory gpu ? gpu.CreateOpenGl(resolve) : new GlPresentation(graphics, resolve);

    public override GraphicsBackend Backend => GraphicsBackend.OpenGl;
    public override WindowRenderTarget CreateWindowRenderTarget() => new GlTarget(this, resolve);
    public override RenderSurface? CreateSurface(int width, int height, bool subpixelText = false)
        => width > 0 && height > 0 ? graphics.CreateSurface(width, height) : null;
    internal void SetPresenter(Action present) => _present = present;
    public override void Flush()
    {
        var present = _present;
        _present = null;
        present?.Invoke();
    }
    public override void Dispose() => _present = null;
}

// Upload one premultiplied RGBA buffer and flip Y during the framebuffer blit (GL 3 / GLES 3).
internal sealed class GlTarget : WindowRenderTarget
{
    private readonly GlPresentation device;
    private readonly Func<string, IntPtr>? resolve;
    private readonly IntPtr library;
    private RenderSurface? surface;
    private uint texture, source, target;
    private int textureWidth, textureHeight;
    private bool disposed;

    internal GlTarget(GlPresentation device, Func<string, IntPtr>? resolve)
    {
        this.device = device;
        this.resolve = resolve;
        if (resolve == null) library = NativeLibrary.Load("libGLESv3.so");
    }
    private delegate void Bind(uint target, uint value);
    private delegate void Generate(int count, out uint id);
    private delegate void Delete(int count, ref uint id);
    private delegate void Upload(uint target, int level, int formatOrX, int widthOrY, int heightOrWidth,
        int borderOrHeight, uint format, uint type, IntPtr pixels);
    private delegate void Attach(uint target, uint attachment, uint texTarget, uint texture, int level);
    private delegate void Blit(int x0, int y0, int x1, int y1, int dx0, int dy0, int dx1, int dy1, uint mask, uint filter);
    private readonly Dictionary<string, Delegate> functions = new();

    private T Proc<T>(string name) where T : Delegate
    {
        if (functions.TryGetValue(name, out var cached)) return (T)cached;
        var address = resolve?.Invoke(name) ?? NativeLibrary.GetExport(library, name);
        if (address == 0) throw new EntryPointNotFoundException(name);
        var function = Marshal.GetDelegateForFunctionPointer<T>(address);
        functions.Add(name, function);
        return function;
    }
    public override RenderSurface? Acquire(int width, int height, uint framebuffer, int sampleCount = 0, int stencilBits = 8)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (width <= 0 || height <= 0) return null;
        target = framebuffer;
        if (surface == null || surface.Width != width || surface.Height != height)
        {
            surface?.Dispose();
            surface = device.CreateSurface(width, height);
        }
        device.SetPresenter(Present);
        return surface;
    }
    private void Present()
    {
        if (surface == null) return;
        const uint Tex2D = 0x0DE1, Read = 0x8CA8, Draw = 0x8CA9;
        int w = surface.Width, h = surface.Height;
        var bind = Proc<Bind>("glBindFramebuffer");
        var bindTexture = Proc<Bind>("glBindTexture");
        if (texture == 0)
        {
            uint id;
            Proc<Generate>("glGenTextures")(1, out id);
            texture = id;
            Proc<Generate>("glGenFramebuffers")(1, out id);
            source = id;
        }
        bindTexture(Tex2D, texture);
        bind(Read, source);
        var pin = surface.PinRgba();
        try
        {
            var data = pin.AddrOfPinnedObject();
            if (textureWidth != w || textureHeight != h)
            {
                Proc<Upload>("glTexImage2D")
                    (Tex2D, 0, 0x8058, w, h, 0, 0x1908, 0x1401, data);
                Proc<Attach>("glFramebufferTexture2D")
                    (Read, 0x8CE0, Tex2D, texture, 0);
                textureWidth = w;
                textureHeight = h;
            }
            else
            {
                // The framebuffer attachment and texture storage survive swaps.
                Proc<Upload>("glTexSubImage2D")
                    (Tex2D, 0, 0, 0, w, h, 0x1908, 0x1401, data);
            }
        }
        finally { pin.Free(); }
        bind(Draw, target);
        Proc<Blit>("glBlitFramebuffer")
            (0, 0, w, h, 0, h, w, 0, 0x4000, 0x2600);
        bind(Read, target);
        bindTexture(Tex2D, 0);
    }
    public override void Dispose()
    {
        if (disposed) return;
        disposed = true;
        surface?.Dispose();
        surface = null;
        if (texture != 0)
        {
            uint id = texture;
            Proc<Delete>("glDeleteTextures")(1, ref id);
            id = source;
            Proc<Delete>("glDeleteFramebuffers")(1, ref id);
            texture = 0;
        }
        if (library != 0) NativeLibrary.Free(library);
    }
}

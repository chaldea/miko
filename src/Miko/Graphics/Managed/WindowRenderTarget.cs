using System.Runtime.InteropServices;

namespace Miko.Graphics;

// Upload one premultiplied RGBA buffer and flip Y during the framebuffer blit (GL 3 / GLES 3).
public sealed unsafe class WindowRenderTarget : IDisposable
{
    private readonly GraphicsDevice device;
    private readonly Func<string, IntPtr>? resolve;
    private readonly IntPtr library;
    private RenderSurface? surface;
    private uint texture, source, target;
    private int textureWidth, textureHeight;
    private bool disposed;

    internal WindowRenderTarget(GraphicsDevice device, Func<string, IntPtr>? resolve)
    {
        this.device = device;
        this.resolve = resolve;
        if (resolve == null) library = NativeLibrary.Load("libGLESv3.so");
    }
    private IntPtr Proc(string name)
    {
        var address = resolve?.Invoke(name) ?? NativeLibrary.GetExport(library, name);
        return address != 0 ? address : throw new EntryPointNotFoundException(name);
    }
    public RenderSurface? Acquire(int width, int height, uint framebuffer, int sampleCount = 0, int stencilBits = 8)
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
        var bind = (delegate* unmanaged<uint, uint, void>)Proc("glBindFramebuffer");
        var bindTexture = (delegate* unmanaged<uint, uint, void>)Proc("glBindTexture");
        if (texture == 0)
        {
            uint id;
            ((delegate* unmanaged<int,uint*,void>)Proc("glGenTextures"))(1, &id);
            texture = id;
            ((delegate* unmanaged<int,uint*,void>)Proc("glGenFramebuffers"))(1, &id);
            source = id;
        }
        bindTexture(Tex2D, texture);
        bind(Read, source);
        fixed (uint* data = surface.Surface.Bitmap.Pixels)
        {
            if (textureWidth != w || textureHeight != h)
            {
                ((delegate* unmanaged<uint,int,int,int,int,int,uint,uint,void*,void>)Proc("glTexImage2D"))
                    (Tex2D, 0, 0x8058, w, h, 0, 0x1908, 0x1401, data);
                ((delegate* unmanaged<uint,uint,uint,uint,int,void>)Proc("glFramebufferTexture2D"))
                    (Read, 0x8CE0, Tex2D, texture, 0);
                textureWidth = w;
                textureHeight = h;
            }
            else
            {
                // The framebuffer attachment and texture storage survive swaps.
                ((delegate* unmanaged<uint,int,int,int,int,int,uint,uint,void*,void>)Proc("glTexSubImage2D"))
                    (Tex2D, 0, 0, 0, w, h, 0x1908, 0x1401, data);
            }
        }
        bind(Draw, target);
        ((delegate* unmanaged<int,int,int,int,int,int,int,int,uint,uint,void>)Proc("glBlitFramebuffer"))
            (0, 0, w, h, 0, h, w, 0, 0x4000, 0x2600);
        bind(Read, target);
        bindTexture(Tex2D, 0);
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        surface?.Dispose();
        surface = null;
        if (texture != 0)
        {
            uint id = texture;
            ((delegate* unmanaged<int,uint*,void>)Proc("glDeleteTextures"))(1, &id);
            id = source;
            ((delegate* unmanaged<int,uint*,void>)Proc("glDeleteFramebuffers"))(1, &id);
            texture = 0;
        }
        if (library != 0) NativeLibrary.Free(library);
    }
}

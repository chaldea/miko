using Miko.Graphics.Default;
using Miko.Rendering;

namespace Miko.Graphics;

public enum GraphicsBackend { Software, OpenGl, Metal }
public readonly record struct GraphicsCacheUsage(long RasterCacheBytes, long FontCacheBytes, int FontCacheCount);

/// <summary>Optional hardware acceleration implemented by a renderer. Hosts supply the native handles.</summary>
public interface IGraphicsDeviceFactory
{
    GraphicsDevice CreateOpenGl(Func<string, IntPtr>? resolve);
    GraphicsDevice CreateMetal(IntPtr device, IntPtr commandQueue);
}

/// <summary>CPU device by default. Platform hosts can provide presentation or a hardware device.</summary>
public class GraphicsDevice : IDisposable
{
    public const long DefaultResourceCacheLimit = 64L * 1024 * 1024;
    public static GraphicsDevice Software { get; } = new();
    public virtual GraphicsBackend Backend => GraphicsBackend.Software;
    public virtual long ResourceCacheLimit { get; set; }
    public virtual GpuResourceCacheUsage ResourceUsage => default;
    public static GraphicsCacheUsage GetSharedCacheUsage() => default;
    public virtual void Flush() { }
    public virtual void ResetContext() { }
    public virtual void PurgeUnlockedResources() { }
    public virtual void PurgeAllResources() => SKCanvas.ClearShadowCache();
    public virtual void Abandon() => Dispose();
    public virtual void Dispose() { }
    public virtual WindowRenderTarget CreateWindowRenderTarget() => throw new InvalidOperationException("A software device has no window framebuffer.");
    public virtual RenderSurface? CreateMetalSurface(IntPtr texture, int width, int height) => null;
    public virtual RenderSurface? CreateSurface(int width, int height, bool subpixelText = false)
        => width <= 0 || height <= 0 ? null : new DefaultSurface(SKSurface.Create(new(width, height)), width, height);
    public virtual Image? CreateImage(int width, int height, ImagePixelFormat format, ReadOnlySpan<byte> pixels, int rowBytes = 0)
        => DefaultImage.FromPixels(width, height, format, pixels, rowBytes);
    public virtual Image? CreateImage(int width, int height, ImagePixelFormat format, IntPtr pixels, int rowBytes)
        => DefaultImage.FromPixels(width, height, format, pixels, rowBytes);
    public virtual Image? WrapGlTexture(uint target, uint id, uint glFormat, int width, int height, ImagePixelFormat format) => null;
    public virtual Image? WrapMetalTexture(IntPtr texture, int width, int height, ImagePixelFormat format) => null;
}

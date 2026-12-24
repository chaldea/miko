using Miko.Graphics.Skia;
using Miko.Rendering;

namespace Miko.Graphics
{
    public enum GraphicsBackend { Software, OpenGl, Metal }
    public readonly record struct GraphicsCacheUsage(long RasterCacheBytes, long FontCacheBytes, int FontCacheCount);

    // The device only presents pixels. CPU offscreen surfaces never initialize a native API.
    public sealed class GraphicsDevice : IDisposable
    {
        public const long DefaultResourceCacheLimit = 64L * 1024 * 1024;
        public static GraphicsDevice Software { get; } = new(GraphicsBackend.Software);
        private readonly Func<string, IntPtr>? _resolve;
        private readonly IntPtr _metal, _queue;
        private Action? _present;
        private bool _disposed;
        public GraphicsBackend Backend { get; }
        private GraphicsDevice(GraphicsBackend backend, Func<string, IntPtr>? resolve = null, IntPtr metal = default, IntPtr queue = default)
            => (Backend, _resolve, _metal, _queue) = (backend, resolve, metal, queue);
        public static GraphicsDevice CreateOpenGl(Func<string, IntPtr>? getProcAddress = null) => new(GraphicsBackend.OpenGl, getProcAddress);
        public static GraphicsDevice CreateMetal(IntPtr device, IntPtr commandQueue) => new(GraphicsBackend.Metal, null, device, commandQueue);
        public long ResourceCacheLimit { get; set; }
        public GpuResourceCacheUsage ResourceUsage => default;
        public static GraphicsCacheUsage GetSharedCacheUsage() => default;
        public void Flush()
        {
            var present = _present;
            _present = null;
            present?.Invoke();
        }
        public void ResetContext() { }
        public void PurgeUnlockedResources() { }
        public void PurgeAllResources() => SKCanvas.ClearShadowCache();
        public void Abandon() => Dispose();
        public void Dispose()
        {
            if (this == Software) return;
            _disposed = true;
            _present = null;
        }
        internal void SetPresenter(Action present) => _present = present;
        public WindowRenderTarget CreateWindowRenderTarget()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (Backend != GraphicsBackend.OpenGl) throw new InvalidOperationException();
            return new(this, _resolve);
        }
        internal void UploadMetalSurface(IntPtr texture, RenderSurface surface)
            => MetalPresenter.Upload(_metal, _queue, texture, surface.Surface.Bitmap);
        public RenderSurface? CreateMetalSurface(IntPtr texture, int width, int height)
        {
            if (Backend != GraphicsBackend.Metal || texture == IntPtr.Zero) return null;
            var surface = CreateSurface(width, height);
            if (surface != null) _present = () => UploadMetalSurface(texture, surface);
            return surface;
        }
        public RenderSurface? CreateSurface(int width, int height, bool subpixelText = false)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return width <= 0 || height <= 0 ? null : new RenderSurface(SKSurface.Create(new(width, height)), width, height);
        }
        public Image? CreateImage(int width, int height, ImagePixelFormat format, ReadOnlySpan<byte> pixels, int rowBytes = 0)
            => SkiaImage.FromPixels(width, height, format, pixels, rowBytes);
        public Image? CreateImage(int width, int height, ImagePixelFormat format, IntPtr pixels, int rowBytes)
            => SkiaImage.FromPixels(width, height, format, pixels, rowBytes);
        // Signal CPU fallback to hardware video sources.
        public Image? WrapGlTexture(uint target, uint id, uint glFormat, int width, int height, ImagePixelFormat format) => null;
        public Image? WrapMetalTexture(IntPtr texture, int width, int height, ImagePixelFormat format) => null;
    }
}

namespace Miko.Rendering
{
    public readonly record struct GpuResourceCacheUsage(int ResourceCount, long ResourceBytes);
}

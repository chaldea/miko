using System.Runtime.InteropServices;
using Miko.Common;

namespace Miko.Graphics.Default;

internal sealed class DefaultSurface : RenderSurface
{
    private readonly SKSurface _surface;
    private readonly DefaultDrawingContext _context;
    private readonly IDisposable? _target;
    private bool _disposed;

    /// <param name="target">与表面同生共死的后端对象（如包装的渲染目标），在表面之后释放。</param>
    internal DefaultSurface(SKSurface surface, int width, int height, IDisposable? target = null)
    {
        _surface = surface;
        _context = new DefaultDrawingContext(surface.Canvas);
        _target = target;
        Width = width;
        Height = height;
    }

    /// <summary>像素宽度。</summary>
    public override int Width { get; }

    /// <summary>像素高度。</summary>
    public override int Height { get; }

    /// <summary>在本表面上绘制的上下文（逻辑坐标初始等于像素坐标）。</summary>
    public override IDrawingContext Context => _context;

    public override GCHandle PinRgba()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return GCHandle.Alloc(_surface.Bitmap.Pixels, GCHandleType.Pinned);
    }

    public override unsafe void CopyBgra(IntPtr address, int stride)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (address == 0 || stride < checked(Width * 4)) throw new ArgumentException("Invalid destination.");
        var pixels = _surface.Bitmap.Pixels.AsSpan();
        for (int y = 0; y < Height; y++)
            SKBitmap.CopyBgraRow(pixels.Slice(y * Width, Width), new Span<uint>((byte*)address + y * stride, Width));
    }

    /// <summary>把已记录的绘制命令提交给后端（GPU 表面在合成或呈现之前调用）。</summary>
    public override void Flush() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>当前内容的快照（独立于之后的绘制）。调用方拥有返回值。</summary>
    public override Image Snapshot() => new DefaultImage(_surface.Snapshot());

    /// <summary>
    /// 把当前内容编码为 PNG。按像素读回再编码，GPU 表面（包括复用的窗口表面）也总是拿到最新一帧。
    /// </summary>
    public override byte[] EncodePng()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _surface.Bitmap.EncodePng();
    }

    /// <summary>
    /// 读取整张表面的 RGBA8888 像素（每像素依次 R、G、B、A，alpha 未预乘，行紧密排列）。
    /// 供平台宿主把帧复制到外部像素缓冲（例如浏览器的 <c>ImageData</c>），无需 PNG 编解码。
    /// </summary>
    /// <param name="pixels">目标缓冲，至少要有 <c>Width * Height * 4</c> 字节。</param>
    public override void ReadRgba8888(byte[] pixels)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(pixels);
        var required = checked(Width * Height * 4);
        if (pixels.Length < required)
            throw new ArgumentException($"The pixel buffer must contain at least {required} bytes.", nameof(pixels));

        _surface.Bitmap.Read(pixels);
    }

    /// <summary>读取一个像素（alpha 未预乘）。坐标越界时抛出 <see cref="ArgumentOutOfRangeException"/>。</summary>
    public override Color GetPixel(int x, int y)
    {
        if ((uint)x >= (uint)Width) throw new ArgumentOutOfRangeException(nameof(x));
        if ((uint)y >= (uint)Height) throw new ArgumentOutOfRangeException(nameof(y));

        ObjectDisposedException.ThrowIf(_disposed, this);
        var c = _surface.Bitmap.GetPixel(x, y);
        return new Color(c.Red, c.Green, c.Blue, c.Alpha);
    }

    public override void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // 先上下文与表面、后渲染目标：表面引用渲染目标，反序释放会访问已销毁的目标。
        _context.Dispose();
        _surface.Dispose();
        _target?.Dispose();
    }
}

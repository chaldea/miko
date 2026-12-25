using Miko.Common;
using System.Runtime.InteropServices;

namespace Miko.Graphics;

/// <summary>A backend-owned drawing surface. Window targets retain ownership of acquired surfaces.</summary>
public abstract class RenderSurface : IDisposable
{
    public abstract int Width { get; }
    public abstract int Height { get; }
    public abstract IDrawingContext Context { get; }
    public abstract void Flush();
    public abstract Image Snapshot();
    public abstract byte[] EncodePng();
    public abstract void ReadRgba8888(byte[] pixels);
    public abstract Color GetPixel(int x, int y);
    public abstract void Dispose();

    /// <summary>Pin premultiplied RGBA for a platform upload. The caller must free the handle.</summary>
    public virtual GCHandle PinRgba() => throw new NotSupportedException();

    /// <summary>Copy premultiplied BGRA to a host staging buffer of at least Height * stride bytes.</summary>
    public virtual void CopyBgra(IntPtr address, int stride) => throw new NotSupportedException();
}

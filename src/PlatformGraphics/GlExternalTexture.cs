using System.Numerics;
using Miko.Graphics.Default;

namespace Miko.Graphics;

// The decoder owns the external texture and
// keeps the latched buffer alive until UpdateTexImage on the rendering thread.
internal sealed partial class GlPresentation
{
    public override Image? WrapGlTexture(uint target, uint id, uint glFormat, int width, int height, ImagePixelFormat format)
        => target == 0x8D65 && format == ImagePixelFormat.Rgbx8888
            ? WrapExternal(id, width, height, Matrix3x2.Identity)
            : target == Texture2D && id != 0 && width > 0 && height > 0
                ? new TextureImage(this, new((nint)id, width, height)) : null;

    // Both producers describe bottom-left GL texture coordinates. Convert our
    // top-left UVs before applying the producer's crop, rotation and Y transform.
    private static readonly Matrix3x2 ToGl = new(1, 0, 0, -1, 0, 1);

    internal Image? WrapSurfaceTexture(uint id, int width, int height, Matrix3x2 transform)
        => WrapExternal(id, width, height, ToGl * transform);

    internal Image? WrapNativeImage(uint id, int width, int height, Matrix4x4 m)
        => WrapExternal(id, width, height, ToGl * new Matrix3x2(m.M11, m.M12, m.M21, m.M22, m.M41, m.M42));

    private Image? WrapExternal(uint id, int width, int height, Matrix3x2 uv)
        => _present != null && id != 0 && width > 0 && height > 0
            ? new GlTarget.ExternalImage(this, id, width, height, uv) : null;
}

internal sealed partial class GlTarget
{
    internal sealed class ExternalImage(GlPresentation device, uint id, int width, int height, Matrix3x2 uv)
        : TextureImage(device, new((nint)id, width, height))
    {
        internal uint Id => id;
        internal override Matrix3x2 Uv => uv;
        internal override GpuMode Mode => GpuMode.External;
    }
}

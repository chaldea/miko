using Miko.Common;

namespace Miko.Rendering;

internal static class RasterConversions
{
    internal static SKColor ToSKColor(this Color c) => c.ToRasterColor();
    internal static SKRect ToSKRect(this RectF r) => r.ToRasterRect();
}

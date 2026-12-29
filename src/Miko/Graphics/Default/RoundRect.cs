using System.Runtime.CompilerServices;
namespace Miko.Graphics.Default;

internal sealed partial class RasterCanvas
{
    // The interior of an axis-aligned rounded rectangle is a single span per row.
    // Only edge pixels need coverage and the solid interior can use the runtime's vectorized Fill.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool FillRounded(RasterRect rect, float radiusX, float radiusY, RasterPaint paint)
    {
        if (!AxisAligned || paint.Style != RasterPaintStyle.Fill || paint.Shader != null ||
            paint.MaskFilter != null || paint.ImageFilter != null || paint.BlendMode != RasterBlendMode.SrcOver)
            return false;
        var bounds = state.Matrix.MapRect(rect);
        if (!(bounds.Width > 0 && bounds.Height > 0)) return true;
        var area = Outset(bounds, 0).Intersect(state.Clip);
        if (!(area.Width > 0 && area.Height > 0)) return true;
        float scale = radiusX > 0 && radiusY > 0 ? rect.RadiusScale(2 * radiusX, 2 * radiusY) : 0;
        float rx = radiusX * scale * Math.Abs(state.Matrix.ScaleX);
        float ry = radiusY * scale * Math.Abs(state.Matrix.ScaleY);
        uint color = paint.Color.Packed;
        if (gpu != null)
        {
            var local = new System.Numerics.Matrix3x2(area.Width, 0, 0, area.Height,
                area.Left - bounds.Left - bounds.Width / 2, area.Top - bounds.Top - bounds.Height / 2);
            DrawGpu(GpuDevice.Rect(area), area, color, GpuMode.Rounded, uv: local,
                param: new(rx, ry), extent: new(bounds.Width / 2, bounds.Height / 2));
            return true;
        }
        for (int y = (int)area.Top; y < area.Bottom; y++)
        {
            float top = Math.Max(bounds.Top, y), bottom = Math.Min(bounds.Bottom, y + 1);
            float height = bottom - top;
            float distance = Math.Min((top + bottom) / 2 - bounds.Top, bounds.Bottom - (top + bottom) / 2);
            float inset = 0;
            if (distance < ry && ry > 0)
            {
                float t = 1 - distance / ry;
                inset = rx * (1 - MathF.Sqrt(Math.Max(0, 1 - t * t)));
            }
            float left = Math.Max(area.Left, bounds.Left + inset), right = Math.Min(area.Right, bounds.Right - inset);
            if (!paint.IsAntialias)
            {
                if (height < .5f) continue;
                height = 1;
                left = MathF.Round(left);
                right = MathF.Round(right);
            }
            if (!(right > left)) continue;
            int x = (int)left, end = (int)right;
            if (x != left)
            {
                EdgePixel(x, y, (Math.Min(x + 1, right) - left) * height, color);
                x++;
            }
            if (end > x)
            {
                uint pixel = height == 1 ? color : RasterColor.Scale(color, (uint)(height * 255 + .5f));
                FillRow(x, y, end - x, pixel);
            }
            if (end >= x && right > end) EdgePixel(end, y, (right - end) * height, color);
        }
        return true;
    }

    private void EdgePixel(int x, int y, float fraction, uint color)
        => Put(state.Buffer.Index(x, y), x, y, RasterColor.Scale(color, (uint)(fraction * 255 + .5f)));
}

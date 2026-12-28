using System.Numerics;

namespace Miko.Graphics.Default;

internal sealed partial class RasterCanvas
{
    // When shrinking a snapshot, a single bilinear lookup can miss most of a
    // pixel's footprint (at 3x it selects only the middle of nine texels).
    // Integrate premultiplied coverage, bounding the work for very large images.
    private bool TryGetFootprint(int width, int height, RasterRect dst, out Vector2 footprint)
    {
        footprint = default;
        if (!AxisAligned || state.Matrix.ScaleX <= 0 || state.Matrix.ScaleY <= 0 ||
            !(dst.Width > 0 && dst.Height > 0) || dst.Width > width || dst.Height > height ||
            (dst.Width == width && dst.Height == height)) return false;
        footprint = Vector2.Min(new(width / dst.Width, height / dst.Height), new Vector2(4));
        return true;
    }

    private void DrawDownsampled(RasterBitmap source, RasterRect dst, RasterRect clip,
        Vector2 footprint, RasterColorFilter? filter)
    {
        var pixels = source.Pixels;
        float dx = source.Width / dst.Width, dy = source.Height / dst.Height;
        float area = footprint.X * footprint.Y;
        for (int y = (int)clip.Top; y < clip.Bottom; y++)
        {
            float top = (y + .5f - dst.Top) * dy - footprint.Y * .5f, bottom = top + footprint.Y;
            for (int x = (int)clip.Left; x < clip.Right; x++)
            {
                float left = (x + .5f - dst.Left) * dx - footprint.X * .5f, right = left + footprint.X;
                Vector4 sum = default;
                for (int j = (int)MathF.Floor(top); j < bottom; j++)
                {
                    float wy = Math.Min(bottom, j + 1) - Math.Max(top, j);
                    int row = Math.Clamp(j, 0, source.Height - 1) * source.Width;
                    for (int i = (int)MathF.Floor(left); i < right; i++)
                    {
                        float wx = Math.Min(right, i + 1) - Math.Max(left, i);
                        uint p = pixels[row + Math.Clamp(i, 0, source.Width - 1)];
                        sum += new Vector4(p & 255, p >> 8 & 255, p >> 16 & 255, p >> 24) * (wx * wy);
                    }
                }
                var c = sum / area + new Vector4(.5f);
                uint value = (uint)c.X | (uint)c.Y << 8 | (uint)c.Z << 16 | (uint)c.W << 24;
                Put(state.Buffer.Index(x, y), x, y, filter?.Apply(value) ?? value);
            }
        }
    }
}

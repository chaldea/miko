using System.Numerics;
using System.Runtime.CompilerServices;

namespace Miko.Graphics.Default;

internal sealed partial class RasterCanvas
{
    // A convex rounded rectangle intersects each subscanline in one interval. Store
    // the four intervals instead of a width * height plane for each scroll offset.
    private struct ClipRow
    {
        public Vector4 Left, Right;
        public int Start, End;

        // The same fully covered interval used by the software renderer.
        // A fractional top/bottom row can have no opaque interval at all.
        public readonly void WriteCoverage(Span<byte> destination)
        {
            int x = 0;
            if (Start < End)
            {
                for (; x < Start; x++) destination[x] = (byte)At(x);
                destination[Start..End].Fill(255);
                x = End;
            }
            for (; x < destination.Length; x++) destination[x] = (byte)At(x);
        }

        public readonly uint At(int x)
        {
            if (x >= Start && x < End) return 255;
            var p = new Vector4(x);
            var coverage = Vector4.Clamp(Right - p, Vector4.Zero, Vector4.One) -
                Vector4.Clamp(Left - p, Vector4.Zero, Vector4.One);
            return (uint)Math.Max(0, (coverage.X + coverage.Y + coverage.Z + coverage.W) * 63.75f + .5f);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static ClipRow[] RoundedCoverage(RasterPath path, int width, int height)
    {
        var rows = new ClipRow[height];
        var points = path.Contours[0];
        var a = points[^1];
        foreach (var b in points)
        {
            if (a.Y != b.Y)
            {
                var start = a.Y < b.Y ? a : b;
                var end = a.Y < b.Y ? b : a;
                float slope = (b.X - a.X) / (b.Y - a.Y);
                // Same half-open interval and sample centers as Scan. The clockwise
                // contour travels up the left side and down the right side.
                int first = Math.Max(0, (int)MathF.Ceiling(start.Y * 4 - .5f));
                int limit = Math.Min(height * 4, (int)MathF.Ceiling(end.Y * 4 - .5f));
                for (int i = first; i < limit; i++)
                {
                    float x = Math.Clamp(start.X + ((i + .5f) * .25f - start.Y) * slope, 0, width);
                    ref var row = ref rows[i >> 2];
                    if (a.Y < b.Y) row.Right[i & 3] = x;
                    else row.Left[i & 3] = x;
                }
            }
            a = b;
        }
        foreach (ref var row in rows.AsSpan())
        {
            var l = row.Left;
            var r = row.Right;
            row.Start = (int)MathF.Ceiling(Math.Max(Math.Max(l.X, l.Y), Math.Max(l.Z, l.W)));
            row.End = (int)Math.Min(Math.Min(r.X, r.Y), Math.Min(r.Z, r.W));
        }
        return rows;
    }
}

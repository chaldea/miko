using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

using Row = System.Runtime.Intrinsics.Vector64<byte>;
using Signed = System.Runtime.Intrinsics.Vector128<short>;

namespace Miko.Graphics.Default;

internal ref partial struct Vp8Decoder
{
    // Intra prediction uses unfiltered samples. Apply the loop filter only
    // after reconstruction, visiting vertical edges before horizontal ones.
    private void Filter()
    {
        for (int row = 0; row < rows; row++)
        for (int col = 0; col < columns; col++)
        {
            int flags = filters[row * columns + col];
            int level = flags & 63;
            if (level == 0) continue;
            int limit = level;
            if (sharpness != 0)
                limit = Math.Clamp(level >> (sharpness > 4 ? 2 : 1), 1, 9 - sharpness);
            int threshold = level >= 40 ? 2 : level >= 15 ? 1 : 0;
            int edge = level * 2 + limit;
            bool inner = (flags & 64) != 0;
            FilterPlane(luma, col, row, yStride, 16, limit, edge, threshold, inner, simpleFilter);
            if (simpleFilter) continue;
            FilterPlane(blue, col, row, uvStride, 8, limit, edge, threshold, inner, false);
            FilterPlane(red, col, row, uvStride, 8, limit, edge, threshold, inner, false);
        }
    }

    private static void FilterPlane(Span<byte> plane, int col, int row, int stride, int n,
        int limit, int edge, int threshold, bool inner, bool simple)
    {
        int pos = (row * n + 1) * stride + col * n + 1;
        if (col != 0) FilterEdge(plane, pos, stride, 1, n, limit, edge + 4, threshold, true, simple);
        if (inner)
            for (int i = 4; i < n; i += 4)
                FilterEdge(plane, pos + i, stride, 1, n, limit, edge, threshold, false, simple);
        if (row != 0) FilterEdge(plane, pos, 1, stride, n, limit, edge + 4, threshold, true, simple);
        if (inner)
            for (int i = 4; i < n; i += 4)
                FilterEdge(plane, pos + i * stride, 1, stride, n, limit, edge, threshold, false, simple);
    }

    // Process eight samples along an edge. Vertical edges use an 8x8
    // transpose so both directions use exactly the same filter and rounding.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Transpose(ref Row a, ref Row b, ref Row c, ref Row d,
        ref Row e, ref Row f, ref Row g, ref Row h)
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void Interleave(ref Row x, ref Row y)
        {
            var pair = Vector128.Shuffle(Vector128.Create(x, y),
                Vector128.Create((byte)0, 8, 1, 9, 2, 10, 3, 11, 4, 12, 5, 13, 6, 14, 7, 15));
            x = pair.GetLower();
            y = pair.GetUpper();
        }

        Interleave(ref a, ref e);
        Interleave(ref b, ref f);
        Interleave(ref c, ref g);
        Interleave(ref d, ref h);
        Interleave(ref a, ref c);
        Interleave(ref b, ref d);
        Interleave(ref e, ref g);
        Interleave(ref f, ref h);
        Interleave(ref a, ref b);
        Interleave(ref c, ref d);
        Interleave(ref e, ref f);
        Interleave(ref g, ref h);
    }

    private static void FilterEdge(Span<byte> plane, int pos, int step, int d, int n,
        int limit, int edge, int threshold, bool outer, bool simple)
    {
        static Signed Widen(Row row) => Vector128.WidenLower(row.ToVector128Unsafe()).AsInt16();
        static Row Pack(Signed x) => Vector128.NarrowWithSaturation(Vector128.Max(x, Signed.Zero).AsUInt16(),
            Vector128<ushort>.Zero).GetLower();
        static Signed ClipSigned(Signed x) => Vector128.Clamp(x, Vector128.Create<short>(-128), Vector128.Create<short>(127));
        static Signed Abs(Signed x) => Vector128.Abs(x);

        int stride = Math.Max(step, d);
        for (int i = 0; i < n; i += 8)
        {
            int start = pos + i * step - 4 * d;
            var a = Vector64.Create<byte>(plane.Slice(start, 8));
            var b = Vector64.Create<byte>(plane.Slice(start + stride, 8));
            var c = Vector64.Create<byte>(plane.Slice(start + 2 * stride, 8));
            var p = Vector64.Create<byte>(plane.Slice(start + 3 * stride, 8));
            var q = Vector64.Create<byte>(plane.Slice(start + 4 * stride, 8));
            var f = Vector64.Create<byte>(plane.Slice(start + 5 * stride, 8));
            var g = Vector64.Create<byte>(plane.Slice(start + 6 * stride, 8));
            var h = Vector64.Create<byte>(plane.Slice(start + 7 * stride, 8));
            if (d == 1) Transpose(ref a, ref b, ref c, ref p, ref q, ref f, ref g, ref h);

            var p0 = Widen(p);
            var p1 = Widen(c);
            var p2 = Widen(b);
            var q0 = Widen(q);
            var q1 = Widen(f);
            var q2 = Widen(g);
            var diff = q0 - p0;
            var cross = p1 - q1;
            var mask = Vector128.LessThanOrEqual(Abs(diff) * 2 + (Abs(cross) >> 1), Vector128.Create<short>((short)edge));
            var high = Signed.AllBitsSet;
            if (!simple)
            {
                var variance = Vector128.Max(Abs(p0 - p1), Abs(q0 - q1));
                var near = Vector128.Max(Abs(p1 - p2), Abs(q1 - q2));
                var far = Vector128.Max(Abs(p2 - Widen(a)), Abs(q2 - Widen(h)));
                var gradient = Vector128.Max(variance, Vector128.Max(near, far));
                mask &= Vector128.LessThanOrEqual(gradient, Vector128.Create<short>((short)limit));
                high = Vector128.GreaterThan(variance, Vector128.Create<short>((short)threshold));
            }
            if (mask == Signed.Zero) continue;

            var delta = (diff * 3 + (ClipSigned(cross) & (outer ? Signed.AllBitsSet : high))) & mask;
            var down = ClipSigned(delta + Vector128.Create<short>(3)) >> 3;
            var up = ClipSigned(delta + Vector128.Create<short>(4)) >> 3;
            var second = ((up + Signed.One) >> 1) & ~high;
            if (outer && !simple)
            {
                var smooth = ClipSigned(delta) & ~high;
                var first = (smooth * 27 + Vector128.Create<short>(63)) >> 7;
                down = (down & high) | first;
                up = (up & high) | first;
                second = (smooth * 18 + Vector128.Create<short>(63)) >> 7;
                var third = (smooth * 9 + Vector128.Create<short>(63)) >> 7;
                b = Pack(p2 + third);
                g = Pack(q2 - third);
            }
            p = Pack(p0 + down);
            q = Pack(q0 - up);
            c = Pack(p1 + second);
            f = Pack(q1 - second);
            if (d == 1)
            {
                Transpose(ref a, ref b, ref c, ref p, ref q, ref f, ref g, ref h);
                a.CopyTo(plane[start..]);
                h.CopyTo(plane[(start + 7 * stride)..]);
            }
            b.CopyTo(plane[(start + stride)..]);
            c.CopyTo(plane[(start + 2 * stride)..]);
            p.CopyTo(plane[(start + 3 * stride)..]);
            q.CopyTo(plane[(start + 4 * stride)..]);
            f.CopyTo(plane[(start + 5 * stride)..]);
            g.CopyTo(plane[(start + 6 * stride)..]);
        }
    }

    // Bilinear chroma expansion at the centers of 4:2:0 samples, with
    // replicated edges. BT.601 limited-range conversion in fixed point.
    private void ConvertPixels(Span<uint> pixels, int width, int height)
    {
        for (int y = 0; y < height; y++)
        {
            int row = (1 + y / 2) * uvStride + 1;
            int next = y == 0 || (y == height - 1 && (y & 1) != 0) ? row :
                row + ((y & 1) == 0 ? -uvStride : uvStride);
            int start = (y + 1) * yStride + 1;
            int x = 0;
            if (Vector128.IsHardwareAccelerated && width >= 17)
            {
                pixels[y * width] = ConvertOne(start, row, next, 0, 0);
                x = 1;
                for (; x <= width - 16; x += 16)
                {
                    var u = ExpandChroma(blue, row + x / 2, next + x / 2);
                    var v = ExpandChroma(red, row + x / 2, next + x / 2);
                    var l = Vector128.LoadUnsafe(ref luma[start + x]);
                    var dest = pixels.Slice(y * width + x, 16);
                    ConvertEight(dest, Vector128.WidenLower(l), Vector128.WidenLower(u), Vector128.WidenLower(v));
                    ConvertEight(dest[8..], Vector128.WidenUpper(l), Vector128.WidenUpper(u), Vector128.WidenUpper(v));
                }
            }
            for (; x < width; x++)
            {
                int i = x / 2;
                int j = x == 0 || (x == width - 1 && (x & 1) != 0) ? i : i + ((x & 1) == 0 ? -1 : 1);
                pixels[y * width + x] = ConvertOne(start + x, row, next, i, j);
            }
        }
    }

    private uint ConvertOne(int pos, int row, int next, int i, int j)
    {
        int u = (9 * blue[row + i] + 3 * (blue[row + j] + blue[next + i]) + blue[next + j] + 8) >> 4;
        int v = (9 * red[row + i] + 3 * (red[row + j] + red[next + i]) + red[next + j] + 8) >> 4;
        int l = 19077 * luma[pos] >> 8;
        int r = Clip((l + (26149 * v >> 8) - 14234) >> 6);
        int g = Clip((l - (6419 * u >> 8) - (13320 * v >> 8) + 8708) >> 6);
        int b = Clip((l + (33050 * u >> 8) - 17685) >> 6);
        return 0xff000000 | (uint)(r | g << 8 | b << 16);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> ExpandChroma(Span<byte> plane, int row, int next)
    {
        // Each pair interpolates between adjacent columns in opposite directions.
        static Vector128<ushort> Load(ref byte p) => Vector128.WidenLower(Vector64.LoadUnsafe(ref p).ToVector128Unsafe());
        var a = Load(ref plane[row]) * 3 + Load(ref plane[next]);
        var b = Load(ref plane[row + 1]) * 3 + Load(ref plane[next + 1]);
        var sum = a + b + Vector128.Create((ushort)8);
        var odd = (sum + a * 2) >> 4;
        var even = (sum + b * 2) >> 4;
        return (odd | (even << 8)).AsByte();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ConvertEight(Span<uint> dest, Vector128<ushort> y, Vector128<ushort> u, Vector128<ushort> v)
    {
        // Each input is in [0,255]. Split the fixed-point factors into two
        // bytes to keep the intermediate products in eight 16-bit lanes.
        static Vector128<ushort> Scale(Vector128<ushort> x, int factor) =>
            x * (ushort)(factor >> 8) + ((x * (ushort)(factor & 255)) >> 8);
        var l = Scale(y, 19077);
        var r = Vector128.SubtractSaturate(l + Scale(v, 26149), Vector128.Create((ushort)14234)) >> 6;
        var g = Vector128.SubtractSaturate(l + Vector128.Create((ushort)8708), Scale(u, 6419) + Scale(v, 13320)) >> 6;
        var b = Vector128.SubtractSaturate(l + Scale(u, 33050), Vector128.Create((ushort)17685)) >> 6;
        var rg = Vector128.NarrowWithSaturation(r, g);
        var ba = Vector128.NarrowWithSaturation(b, Vector128.Create((ushort)255));
        var zip = Vector128.Create((byte)0, 8, 1, 9, 2, 10, 3, 11, 4, 12, 5, 13, 6, 14, 7, 15);
        var lo = Vector128.Shuffle(rg, zip).AsUInt16();
        var hi = Vector128.Shuffle(ba, zip).AsUInt16();
        (Vector128.WidenLower(lo) | (Vector128.WidenLower(hi) << 16)).StoreUnsafe(ref dest[0]);
        (Vector128.WidenUpper(lo) | (Vector128.WidenUpper(hi) << 16)).StoreUnsafe(ref dest[4]);
    }
}

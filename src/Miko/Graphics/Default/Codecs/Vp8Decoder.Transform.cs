using System.Runtime.Intrinsics;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

using Lane = System.Runtime.Intrinsics.Vector128<int>;

namespace Miko.Graphics.Default;

internal ref partial struct Vp8Decoder
{
    private bool Reconstruct(int col, int row, int mode, int chroma, scoped ReadOnlySpan<byte> modes,
        bool skip, Segment quant, Span<byte> top, scoped Span<byte> left)
    {
        Span<int> dc = stackalloc int[16];
        Span<int> block = stackalloc int[16];
        bool residual = false;
        int y = (row * 16 + 1) * yStride + col * 16 + 1;
        int uv = (row * 8 + 1) * uvStride + col * 8 + 1;
        if (mode != 4)
        {
            Predict(luma, y, yStride, 16, mode, col != 0, row != 0);
            dc.Clear();
            int count = skip ? 0 : ReadBlock(dc, 1, quant.Y2dc, quant.Y2ac, top[8] + left[8]);
            top[8] = left[8] = (byte)(count == 0 ? 0 : 1);
            residual = count != 0;
            if (count == 1) dc.Fill((dc[0] + 3) >> 3);
            else if (count > 1) InverseWalsh(dc);
        }
        Predict(blue, uv, uvStride, 8, chroma, col != 0, row != 0);
        Predict(red, uv, uvStride, 8, chroma, col != 0, row != 0);
        if (skip)
        {
            top[..8].Clear();
            left[..8].Clear();
            if (mode != 4) return false;
        }

        for (int i = 0; i < 16; i++)
        {
            int bx = i & 3, by = i >> 2;
            int pos = y + 4 * (by * yStride + bx);
            if (mode == 4)
            {
                // The rightmost subblocks all borrow the same four samples
                // above the next macroblock, even below the first subblock row.
                int right = bx == 3 ? y - yStride + 16 : pos - yStride + 4;
                Predict4(luma, pos, yStride, modes[i], right, bx == 3 && col == columns - 1);
                if (skip) continue;
            }
            block.Clear();
            int count = ReadBlock(block, mode == 4 ? 3 : 0, quant.Ydc, quant.Yac, top[bx] + left[by]);
            top[bx] = left[by] = (byte)(count == 0 ? 0 : 1);
            residual |= count != 0;
            if (mode != 4) block[0] = dc[i];
            AddResidual(luma, pos, yStride, block, count);
        }
        if (skip) return false;
        for (int i = 0; i < 8; i++)
        {
            int bx = i & 1, by = i >> 1 & 1, context = 4 + (i >> 2) * 2;
            block.Clear();
            int count = ReadBlock(block, 2, quant.UVdc, quant.UVac, top[context + bx] + left[context + by]);
            top[context + bx] = left[context + by] = (byte)(count == 0 ? 0 : 1);
            if (count == 0) continue;
            residual = true;
            AddResidual(i < 4 ? blue : red, uv + 4 * (by * uvStride + bx), uvStride, block, count);
        }
        return residual;
    }

    private static void InverseWalsh(Span<int> v)
    {
        for (int i = 0; i < 4; i++)
        {
            int a = v[i] + v[i + 12], b = v[i + 4] + v[i + 8];
            int c = v[i + 4] - v[i + 8], d = v[i] - v[i + 12];
            v[i] = a + b;
            v[i + 4] = d + c;
            v[i + 8] = a - b;
            v[i + 12] = d - c;
        }
        for (int i = 0; i < 16; i += 4)
        {
            int a = v[i] + v[i + 3] + 3, b = v[i + 1] + v[i + 2];
            int c = v[i + 1] - v[i + 2], d = v[i] - v[i + 3] + 3;
            v[i] = (a + b) >> 3;
            v[i + 1] = (d + c) >> 3;
            v[i + 2] = (a - b) >> 3;
            v[i + 3] = (d - c) >> 3;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte Clip(int v) => (byte)Math.Clamp(v, 0, 255);

    // VP8 specifies a separable integer IDCT. Truncate each fixed point
    // product separately, then round only after the horizontal pass.
    private static void AddResidual(Span<byte> plane, int pos, int stride, Span<int> v, int count)
    {
        if (count <= 1)
        {
            int delta = (v[0] + 4) >> 3;
            if (delta == 0) return;
            for (int i = 0; i < 4; i++, pos += stride)
                for (int j = pos; j < pos + 4; j++) plane[j] = Clip(plane[j] + delta);
            return;
        }

        var a = Vector128.Create<int>(v);
        var b = Vector128.Create<int>(v[4..]);
        var c = Vector128.Create<int>(v[8..]);
        var d = Vector128.Create<int>(v[12..]);
        Transform(ref a, ref b, ref c, ref d);
        Transpose(ref a, ref b, ref c, ref d);
        a += Vector128.Create(4);
        Transform(ref a, ref b, ref c, ref d);
        Transpose(ref a, ref b, ref c, ref d);

        static Vector64<short> Load(Span<byte> p, int offset)
        {
            var row = Vector64.CreateScalar(BinaryPrimitives.ReadUInt32LittleEndian(p[offset..])).AsByte();
            return Vector64.WidenLower(row).AsInt16();
        }
        var top = Vector128.Create(Load(plane, pos), Load(plane, pos + stride)) + Vector128.Narrow(a >> 3, b >> 3);
        var bottom = Vector128.Create(Load(plane, pos + 2 * stride), Load(plane, pos + 3 * stride)) + Vector128.Narrow(c >> 3, d >> 3);
        var zero = Vector128<short>.Zero;
        var pixels = Vector128.NarrowWithSaturation(Vector128.Max(zero, top).AsUInt16(), Vector128.Max(zero, bottom).AsUInt16()).AsUInt32();
        for (int i = 0; i < 4; i++, pos += stride)
            BinaryPrimitives.WriteUInt32LittleEndian(plane[pos..], pixels.GetElement(i));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Transform(ref Lane a, ref Lane b, ref Lane c, ref Lane d)
    {
        var even = a + c;
        var odd = a - c;
        var x = (b * 35468 >> 16) - d - (d * 20091 >> 16);
        var y = (d * 35468 >> 16) + b + (b * 20091 >> 16);
        a = even + y;
        b = odd + x;
        c = odd - x;
        d = even - y;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Transpose(ref Lane a, ref Lane b, ref Lane c, ref Lane d)
    {
        static Lane Interleave(Vector64<int> x, Vector64<int> y) =>
            Vector128.Shuffle(Vector128.Create(x, y), Vector128.Create(0, 2, 1, 3));
        var x = Interleave(a.GetLower(), b.GetLower());
        var y = Interleave(c.GetLower(), d.GetLower());
        var z = Interleave(a.GetUpper(), b.GetUpper());
        var w = Interleave(c.GetUpper(), d.GetUpper());
        a = Vector128.Create(x.GetLower(), y.GetLower());
        b = Vector128.Create(x.GetUpper(), y.GetUpper());
        c = Vector128.Create(z.GetLower(), w.GetLower());
        d = Vector128.Create(z.GetUpper(), w.GetUpper());
    }

    private static void Predict(Span<byte> plane, int pos, int stride, int size, int mode, bool left, bool top)
    {
        int above = pos - stride;
        int dc = 128;
        if (mode == 0 && (left || top))
        {
            int sum = 0, n = left && top ? size * 2 : size;
            if (top) for (int i = 0; i < size; i++) sum += plane[above + i];
            if (left) for (int i = 0; i < size; i++) sum += plane[pos - 1 + i * stride];
            dc = (sum + n / 2) / n;
        }
        for (int i = 0; i < size; i++, pos += stride)
        {
            var dest = plane.Slice(pos, size);
            if (mode == 0) dest.Fill((byte)dc);
            else if (mode == 1) plane.Slice(above, size).CopyTo(dest);
            else if (mode == 2) dest.Fill(plane[pos - 1]);
            else
            {
                int delta = plane[pos - 1] - plane[above - 1];
                for (int j = 0; j < size; j++) dest[j] = Clip(plane[above + j] + delta);
            }
        }
    }

    private static void Predict4(Span<byte> plane, int pos, int stride, int mode, int right, bool last)
    {
        int above = pos - stride;
        if (mode == 0)
        {
            int sum = 4;
            for (int i = 0; i < 4; i++) sum += plane[pos - 1 + i * stride] + plane[above + i];
            uint value = 0x01010101u * (uint)(sum >> 3);
            for (int i = 0; i < 4; i++, pos += stride)
                BinaryPrimitives.WriteUInt32LittleEndian(plane[pos..], value);
            return;
        }
        if (mode == 1)
        {
            Predict(plane, pos, stride, 4, 3, true, true);
            return;
        }

        // Edge samples: L3 L3 L3 L2 L1 L0 TL T0 ... T7 T7. The extra
        // copies at both ends allow all directional modes to use the same
        // rounded two- and three-tap averages.
        Span<byte> edge = stackalloc byte[16];
        for (int i = 0; i < 4; i++) edge[5 - i] = plane[pos - 1 + stride * i];
        edge[0] = edge[1] = edge[2];
        plane.Slice(above - 1, 5).CopyTo(edge[6..]);
        if (last) edge[11..15].Fill(plane[right - 1]);
        else plane.Slice(right, 4).CopyTo(edge[11..]);
        edge[15] = edge[14];

        var middle = Vector128.Create<byte>(edge);
        var before = Vector128.Shuffle(middle, Vector128.Create((byte)0, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14));
        var after = Vector128.Shuffle(middle, Vector128.Create((byte)1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 15));
        static Vector128<byte> Half(Vector128<byte> v) =>
            ((v.AsUInt16() >> 1) & Vector128.Create((ushort)0x7f7f)).AsByte();
        static Vector128<byte> AverageUp(Vector128<byte> a, Vector128<byte> b) => (a | b) - Half(a ^ b);
        var outside = (before & after) + Half(before ^ after);
        var smooth = AverageUp(outside, middle);
        var pair = AverageUp(middle, after);
        var order = Vector128.Create(Direction.Slice((mode - 2) * 16, 16));
        var predicted = Vector128.Shuffle(smooth, order) | Vector128.Shuffle(pair, order - Vector128.Create((byte)16));
        var lines = predicted.AsUInt32();
        for (int i = 0; i < 4; i++, pos += stride)
            BinaryPrimitives.WriteUInt32LittleEndian(plane[pos..], lines.GetElement(i));
    }

    // RFC 6386 section 12.3, in raster order. Index i selects the
    // three-tap average centered at i, 16+i the average of i and i+1.
    private static ReadOnlySpan<byte> Direction =>
    [
         7,  8,  9, 10,   7,  8,  9, 10,   7,  8,  9, 10,   7,  8,  9, 10,  // VE
         5,  5,  5,  5,   4,  4,  4,  4,   3,  3,  3,  3,   2,  2,  2,  2,  // HE
         8,  9, 10, 11,   9, 10, 11, 12,  10, 11, 12, 13,  11, 12, 13, 14,  // LD
         6,  7,  8,  9,   5,  6,  7,  8,   4,  5,  6,  7,   3,  4,  5,  6,  // RD
        22, 23, 24, 25,   6,  7,  8,  9,   5, 22, 23, 24,   4,  6,  7,  8,  // VR
        23, 24, 25, 26,   8,  9, 10, 11,  24, 25, 26, 12,   9, 10, 11, 13,  // VL
        21,  6,  7,  8,  20,  5, 21,  6,  19,  4, 20,  5,  18,  3, 19,  4,  // HD
        20,  4, 19,  3,  19,  3, 18,  2,  18,  2,  1,  1,   1,  1,  1,  1,  // HU
    ];
}

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Miko.Graphics.Default;

internal ref partial struct JpegDecoder
{
    // Four samples fit a mobile SIMD register. The right half of a row is
    // the reflection of the left with odd frequencies negated.
    private static class Basis
    {
        internal static readonly Vector4[] Half = Create(8), Quarter = Create(4), Pair = Create(2);

        private static Vector4[] Create(int size)
        {
            var result = new Vector4[size];
            for (int k = 0; k < size; k++)
                for (int x = 0; x < 4; x++)
                    result[k][x] = k == 0 ? MathF.Sqrt(0.125f) :
                        0.5f * MathF.Cos(MathF.PI * (2 * x + 1) * k / (2 * size));
            return result;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Reconstruct(Channel c, int col, int row, ReadOnlySpan<short> block, int size)
    {
        int offset = size * (row * c.Stride + col);
        var q = c.Quant!;
        if (size == 1 || !block[1..].ContainsAnyExcept((short)0))
        {
            byte flat = Clamp(128 + ((block[0] * q[0] + 4) >> 3));
            for (int y = 0; y < size; y++) c.Samples.AsSpan(offset + y * c.Stride, size).Fill(flat);
            return;
        }

        // A reduced IDCT omits horizontal and vertical frequencies above
        // the destination Nyquist limit. No full-sized RGB scratch image.
        var weights = size == 8 ? Basis.Half : size == 4 ? Basis.Quarter : Basis.Pair;
        Span<Vector4> rows = stackalloc Vector4[16];
        for (int v = 0; v < size; v++)
        {
            int p = v * 8;
            Vector4 even = weights[0] * (block[p] * q[p]);
            Vector4 odd = weights[1] * (block[p + 1] * q[p + 1]);
            for (int u = 2; u < size; u += 2)
            {
                even += weights[u] * (block[p + u] * q[p + u]);
                odd += weights[u + 1] * (block[p + u + 1] * q[p + u + 1]);
            }
            rows[v] = even + odd;
            if (size == 8) rows[8 + v] = even - odd;
        }
        for (int half = 0; half < size; half += 4)
        {
            var bank = rows[(half * 2)..];
            for (int y = 0; y < size / 2; y++)
            {
                var even = bank[0] * weights[0][y] + new Vector4(128.5f);
                var odd = bank[1] * weights[1][y];
                for (int v = 2; v < size; v += 2)
                {
                    even += bank[v] * weights[v][y];
                    odd += bank[v + 1] * weights[v + 1][y];
                }
                Vector4 top = even + odd, bottom = even - odd;
                int a = offset + y * c.Stride, b = offset + (size - 1 - y) * c.Stride;
                for (int x = 0; x < Math.Min(size, 4); x++)
                {
                    int i = half == 0 ? x : 7 - x;
                    c.Samples[a + i] = Clamp((int)top[x]);
                    c.Samples[b + i] = Clamp((int)bottom[x]);
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte Clamp(int v) => (byte)Math.Clamp(v, 0, 255);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Pack(int r, int g, int b) => 0xff000000u | (uint)(Clamp(r) | Clamp(g) << 8 | Clamp(b) << 16);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Rgb(int luma, int cb, int cr)
    {
        int u = cb - 128, v = cr - 128;
        return Pack(luma + ((91881 * v + 32768) >> 16),
                    luma + ((32768 - 22554 * u - 46802 * v) >> 16),
                    luma + ((116130 * u + 32768) >> 16));
    }

    // Fuse centered 2x2 chroma interpolation and conversion directly into RGBA.
    // Clamp the neighbour to the actual image edge, never to MCU padding.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Write420(Channel luma, Channel cb, Channel cr, RasterBitmap output)
    {
        int w = output.Width, h = output.Height;
        var dst = output.Pixels;
        for (int y = 0; y < h; y++)
        {
            int near = y / 2 * cb.Stride;
            int far = Math.Clamp(y / 2 + ((y & 1) == 0 ? -1 : 1), 0, cb.Height - 1) * cb.Stride;
            int pixel = y * w, source = y * luma.Stride;
            int u = 0, v = 0;
            for (int x = 0; x < w; x += 2)
            {
                int i = x / 2;
                int nu = cb.Samples[near + i] * 3 + cb.Samples[far + i];
                int nv = cr.Samples[near + i] * 3 + cr.Samples[far + i];
                if (x == 0) { u = nu; v = nv; }
                else dst[pixel + x - 1] = Rgb(luma.Samples[source + x - 1], (3 * u + nu + 7) >> 4, (3 * v + nv + 7) >> 4);
                dst[pixel + x] = Rgb(luma.Samples[source + x], (3 * nu + u + 8) >> 4, (3 * nv + v + 8) >> 4);
                u = nu;
                v = nv;
            }
            if ((w & 1) == 0) dst[pixel + w - 1] = Rgb(luma.Samples[source + w - 1], (4 * u + 7) >> 4, (4 * v + 7) >> 4);
        }
    }

    private int Sample(Channel c, int x, int y)
    {
        int ix = x * c.H / maxH, iy = y * c.V / maxV;
        int p = iy * c.Stride;
        if (maxH == 2 * c.H && maxV == c.V)
        {
            int other = Math.Clamp(ix + ((x & 1) == 0 ? -1 : 1), 0, c.Width - 1);
            return (3 * c.Samples[p + ix] + c.Samples[p + other] + 1 + (x & 1)) >> 2;
        }
        return c.Samples[p + ix];
    }

    private RasterBitmap ConvertPixels(int w, int h)
    {
        bool swap = orientation >= 5;
        var result = new RasterBitmap(swap ? h : w, swap ? w : h);
        bool rgb = channels.Length == 3 && (adobe == 0 ||
            channels[0].Id == 'R' && channels[1].Id == 'G' && channels[2].Id == 'B');
        if (!rgb && orientation == 1 && channels is [{ H: 2, V: 2 }, { H: 1, V: 1 }, { H: 1, V: 1 }])
        {
            Write420(channels[0], channels[1], channels[2], result);
            return result;
        }
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int a = Sample(channels[0], x, y);
            uint color;
            if (channels.Length == 1) color = Pack(a, a, a);
            else
            {
                int b = Sample(channels[1], x, y), c = Sample(channels[2], x, y);
                if (channels.Length == 3) color = rgb ? Pack(a, b, c) : Rgb(a, b, c);
                else
                {
                    int k = Sample(channels[3], x, y);
                    if (adobe == 2)
                    {
                        uint ink = ~Rgb(a, b, c);
                        a = (byte)ink;
                        b = (byte)(ink >> 8);
                        c = (byte)(ink >> 16);
                    }
                    else if (adobe < 0) { a = 255 - a; b = 255 - b; c = 255 - c; k = 255 - k; }
                    color = Pack(a * k / 255, b * k / 255, c * k / 255);
                }
            }
            int u = orientation is 2 or 3 or 7 or 8 ? w - 1 - x : x;
            int v = orientation is 3 or 4 or 6 or 7 ? h - 1 - y : y;
            result.Pixels[swap ? u * h + v : v * w + u] = color;
        }
        return result;
    }
}

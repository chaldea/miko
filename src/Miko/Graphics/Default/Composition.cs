using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.CompilerServices;

namespace Miko.Graphics.Default;

internal sealed partial class RasterCanvas
{
    // Scale each pair of interleaved channels without carries between channels. Division by 255
    // is rounded identically to RasterColor.Scale, including for a scalar tail shorter than a vector.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector<uint> ScalePixels(Vector<uint> pixel, Vector<uint> alpha)
    {
        var mask = new Vector<uint>(0x00ff00ff);
        var bias = new Vector<uint>(0x00800080);
        var rb = (pixel & mask) * alpha + bias;
        var ga = ((pixel >> 8) & mask) * alpha + bias;
        rb += (rb >> 8) & mask;
        ga += (ga >> 8) & mask;
        return ((rb >> 8) & mask) | (ga & ~mask);
    }

    // An opaque run in a translucent layer uses one common opacity for all four channels.
    // Widen byte lanes before multiplying and round source and destination independently.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector<ushort> Modulate(Vector<ushort> pixels, Vector<ushort> alpha)
    {
        var value = pixels * alpha + new Vector<ushort>(128);
        return (value + (value >> 8)) >> 8;
    }

    // NEON can widen and multiply bytes in a single instruction. ADDHN keeps the
    // high byte of (biased + biased / 256), exactly matching scalar rounding.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<byte> ScaleBytes(Vector128<byte> pixels, Vector128<byte> alpha)
    {
        var bias = Vector128.Create((ushort)128);
        var lo = AdvSimd.MultiplyWideningLowerAndAdd(bias, pixels.GetLower(), alpha.GetLower());
        var hi = AdvSimd.MultiplyWideningUpperAndAdd(bias, pixels, alpha);
        var lower = AdvSimd.AddHighNarrowingLower(lo, lo >> 8);
        return AdvSimd.AddHighNarrowingUpper(lower, hi, hi >> 8);
    }

    // Precompute both constants for the whole span. Preserve the scalar /255 rounding.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void SolidOver(Span<uint> destination, uint color)
    {
        int i = 0;
        if (AdvSimd.IsSupported)
        {
            var src = Vector128.Create(color).AsByte();
            var inv = Vector128.Create((byte)(255 - (color >> 24)));
            ref uint start = ref MemoryMarshal.GetReference(destination);
            const int size = 4; // four RGBA pixels per load and store
            for (; i <= destination.Length - size; i += size)
            {
                var dst = Vector128.LoadUnsafe(ref start, (nuint)i);
                (src + ScaleBytes(dst.AsByte(), inv)).AsUInt32().StoreUnsafe(ref start, (nuint)i);
            }
        }
        else if (Vector.IsHardwareAccelerated)
        {
            var source = new Vector<uint>(color);
            var inverse = new Vector<uint>(255 - (color >> 24));
            int n = Vector<uint>.Count;
            for (; i <= destination.Length - n; i += n)
            {
                var row = destination.Slice(i, n);
                (source + ScalePixels(new Vector<uint>(row), inverse)).CopyTo(row);
            }
        }
        for (; i < destination.Length; i++)
            destination[i] = RasterColor.Over(color, destination[i]);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Composite(ReadOnlySpan<uint> source, Span<uint> destination, byte alpha, bool replace)
    {
        if (replace && alpha == 255)
        {
            source.CopyTo(destination);
            return;
        }
        int i = 0;
        if (Vector.IsHardwareAccelerated)
        {
            var opacity = new Vector<uint>(alpha);
            var full = new Vector<uint>(255);
            int size = Vector<uint>.Count;
            var srcAlpha = new Vector<ushort>(alpha);
            var dstAlpha = new Vector<ushort>((ushort)(255 - alpha));
            for (; i <= source.Length - size; i += size)
            {
                var pixels = new Vector<uint>(source.Slice(i, size));
                if (!replace && pixels == Vector<uint>.Zero) continue;
                var output = destination.Slice(i, size);
                if (!replace && (pixels >> 24) == full)
                {
                    if (alpha == 255) pixels.CopyTo(output);
                    else if (AdvSimd.IsSupported && Vector<uint>.Count == 4)
                    {
                        var src = ScaleBytes(pixels.AsVector128().AsByte(), Vector128.Create(alpha));
                        var dst = ScaleBytes(Vector128.LoadUnsafe(ref output[0]).AsByte(), Vector128.Create((byte)(255 - alpha)));
                        (src + dst).AsUInt32().StoreUnsafe(ref output[0]);
                    }
                    else
                    {
                        Vector.Widen(Vector.AsVectorByte(pixels), out var sl, out var sh);
                        Vector.Widen(Vector.AsVectorByte(new Vector<uint>(output)), out var dl, out var dh);
                        var lo = Modulate(sl, srcAlpha) + Modulate(dl, dstAlpha);
                        var hi = Modulate(sh, srcAlpha) + Modulate(dh, dstAlpha);
                        Vector.AsVectorUInt32(Vector.Narrow(lo, hi)).CopyTo(output);
                    }
                    continue;
                }
                if (alpha != 255) pixels = ScalePixels(pixels, opacity);
                if (!replace && (pixels >> 24) != full) pixels += ScalePixels(new Vector<uint>(output), full - (pixels >> 24));
                pixels.CopyTo(output);
            }
        }
        for (; i < source.Length; i++)
        {
            uint p = RasterColor.Scale(source[i], alpha);
            destination[i] = replace ? p : RasterColor.Over(p, destination[i]);
        }
    }
}

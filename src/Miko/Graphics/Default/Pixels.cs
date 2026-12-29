using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;

namespace Miko.Graphics.Default;

// Native byte order on supported targets is RGBA. All composition is premultiplied.
internal readonly record struct RasterColor(byte Red, byte Green, byte Blue, byte Alpha = 255)
{
    public RasterColor WithAlpha(byte alpha) => this with { Alpha = alpha };
    public uint Packed => Scale((uint)(Red | Green << 8 | Blue << 16 | 0xff000000), Alpha);
    public static uint Scale(uint pixel, uint alpha)
    {
        if (alpha == 255) return pixel;
        uint rb = (pixel & 0xff00ff) * alpha + 0x800080;
        uint ga = ((pixel >> 8) & 0xff00ff) * alpha + 0x800080;
        rb += rb >> 8 & 0xff00ff;
        ga += ga >> 8 & 0xff00ff;
        return (rb >> 8 & 0xff00ff) | (ga & 0xff00ff00);
    }
    public static uint Over(uint src, uint dst) => src + Scale(dst, 255 - (src >> 24));
    public static RasterColor Unpack(uint p)
    {
        uint a = p >> 24;
        if (a == 0) return default;
        byte Channel(int shift) => (byte)Math.Min(255, (((p >> shift) & 255) * 255 + a / 2) / a);
        return new(Channel(0), Channel(8), Channel(16), (byte)a);
    }
}
internal static class RasterColors
{
    public static readonly RasterColor White = new(255, 255, 255), Transparent = default, CornflowerBlue = new(100, 149, 237);
}
internal enum RasterColorType { Rgba8888, Bgra8888, R8Unorm, Rg88 }
internal enum RasterAlphaType { Premul, Unpremul, Opaque }
internal readonly record struct RasterImageInfo(int Width, int Height, RasterColorType ColorType = RasterColorType.Rgba8888,
    RasterAlphaType AlphaType = RasterAlphaType.Premul)
{
    public int RowBytes => checked(Width * (ColorType switch { RasterColorType.R8Unorm => 1, RasterColorType.Rg88 => 2, _ => 4 }));
}
internal sealed partial class RasterBitmap : IDisposable
{
    public int Width { get; }
    public int Height { get; }
    private uint[]? pixels;
    // A draw can observe completion of a background decode without taking the lock.
    private volatile byte[]? encoded;
    private RasterBitmap? thumbnail;
    private int divisor;
    internal uint[] Pixels => pixels ?? DecodeForDisplay(Width, Height).pixels!;
    internal bool IsDeferred => encoded != null;

    private RasterBitmap(byte[] encoded, int width, int height)
    {
        Width = width;
        Height = height;
        this.encoded = encoded;
    }

    // Only packaged images use deferred decoding. File, network and camera inputs
    // retain synchronous validation, and their original bytes never escape Decode.
    internal RasterBitmap DecodeForDisplay(float deviceWidth, float deviceHeight)
    {
        if (encoded == null) return this;
        lock (this)
        {
            var data = encoded;
            if (data == null) return this;
            int factor = 1;
            while (factor < 8 && deviceWidth * (factor * 2) <= Width && deviceHeight * (factor * 2) <= Height)
                factor *= 2;
            if (thumbnail != null && divisor <= factor) return thumbnail;
            // Only JPEG supports reduced IDCT. Keep a single full-size WebP decode.
            bool webp = IsWebp(data);
            if (webp) factor = 1;
            var decoded = webp ? DecodeWebp(data, Width, Height) : DecodeJpeg(data, factor);
            if (factor != 1 && decoded != null)
            {
                divisor = factor;
                return thumbnail = decoded;
            }
            // A malformed body can follow a valid header. Leave a transparent image
            // and drop the bad payload so subsequent draws never retry it.
            pixels = decoded?.Pixels ?? new uint[checked(Width * Height)];
            encoded = null;
            thumbnail = null;
            return this;
        }
    }
    public Span<byte> GetRow(int y) => MemoryMarshal.AsBytes(Pixels.AsSpan(y * Width, Width));
    public int ByteCount => checked(Width * Height * 4);
    public RasterBitmap(RasterImageInfo info) : this(info.Width, info.Height) { }
    public RasterBitmap(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Width = width;
        Height = height;
        pixels = new uint[checked(width * height)];
    }
    public RasterColor GetPixel(int x, int y) => RasterColor.Unpack(Pixels[y * Width + x]);
    public RasterBitmap Clone()
    {
        var copy = new RasterBitmap(Width, Height);
        Pixels.CopyTo(copy.Pixels, 0);
        return copy;
    }
    // Metal consumes premultiplied BGRA. Swap R and B in four pixels at a time,
    // keeping the original alpha and leaving the destination stride padding alone.
    internal static void CopyBgraRow(ReadOnlySpan<uint> source, Span<uint> destination)
    {
        destination = destination[..source.Length];
        int x = 0;
        if (Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian)
        {
            var order = Vector128.Create((byte)2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15);
            ref uint src = ref MemoryMarshal.GetReference(source);
            ref uint dst = ref MemoryMarshal.GetReference(destination);
            for (; x <= source.Length - 4; x += 4)
            {
                var rgba = Vector128.LoadUnsafe(ref src, (nuint)x);
                Vector128.Shuffle(rgba.AsByte(), order).AsUInt32().StoreUnsafe(ref dst, (nuint)x);
            }
        }
        for (; x < source.Length; x++)
        {
            uint p = source[x];
            destination[x] = (p & 0xff00ff00) | (p & 255) << 16 | (p >> 16 & 255);
        }
    }

    public void Read(Span<byte> bytes, bool bgra = false, int stride = 0)
    {
        if (stride == 0) stride = Width * 4;
        for (int y = 0; y < Height; y++)
        {
            var row = bytes.Slice(y * stride, Width * 4);
            var source = Pixels.AsSpan(y * Width, Width);
            // Opaque rows already have the straight alpha requested by ImageData.
            if (BitConverter.IsLittleEndian && !source.ContainsAnyInRange(0u, 0xfeffffffu))
            {
                if (bgra) CopyBgraRow(source, MemoryMarshal.Cast<byte, uint>(row));
                else MemoryMarshal.AsBytes(source).CopyTo(row);
                continue;
            }
            for (int x = 0; x < Width; x++)
            {
                var c = RasterColor.Unpack(source[x]);
                row[4 * x] = bgra ? c.Blue : c.Red;
                row[4 * x + 1] = c.Green;
                row[4 * x + 2] = bgra ? c.Red : c.Blue;
                row[4 * x + 3] = c.Alpha;
            }
        }
    }
    public void Dispose() { }
}

internal sealed class RasterImage(RasterBitmap bitmap, bool opaqueFrame = false) : IDisposable
{
    internal bool OpaqueFrame { get; } = opaqueFrame;
    public RasterBitmap Bitmap => bitmap;

    // Snap the origin only. Fractional device sizes still determine the sample coordinates.
    // Keep one immutable entry per image and include template tint in its identity.
    internal sealed record Scaled(RasterBitmap Bitmap, float Width, float Height, RasterFilterMode Filter,
        RasterColorFilter? Tint, bool Opaque);
    private Scaled? cached;

    // A thumbnail can still have a deferred full-size JPEG. Never evict a
    // foreground draw's cached size, even if it finished during the resize.
    internal void PrepareIfUnused(float width, float height, RasterFilterMode filter)
    {
        if (Volatile.Read(ref cached) != null || !bitmap.IsDeferred) return;
        Interlocked.CompareExchange(ref cached, Scale(width, height, filter, null), null);
    }

    public Scaled GetScaled(float deviceWidth, float deviceHeight, RasterFilterMode filter, RasterColorFilter? tint)
    {
        var hit = Volatile.Read(ref cached);
        if (hit != null && hit.Bitmap.Width == MathF.Round(deviceWidth) && hit.Bitmap.Height == MathF.Round(deviceHeight) &&
            Math.Abs(hit.Width - deviceWidth) < .001f && Math.Abs(hit.Height - deviceHeight) < .001f &&
            hit.Filter == filter && hit.Tint == tint)
            return hit;

        var scaled = Scale(deviceWidth, deviceHeight, filter, tint);
        Volatile.Write(ref cached, scaled);
        return scaled;
    }

    private Scaled Scale(float deviceWidth, float deviceHeight, RasterFilterMode filter, RasterColorFilter? tint)
    {
        int width = (int)MathF.Round(deviceWidth), height = (int)MathF.Round(deviceHeight);
        var result = deviceWidth == Width && deviceHeight == Height && tint == null
            ? bitmap : Resize(width, height, deviceWidth, deviceHeight, filter);
        if (tint != null)
            for (int i = 0; i < result.Pixels.Length; i++) result.Pixels[i] = tint.Apply(result.Pixels[i]);
        bool opaque = !result.Pixels.AsSpan().ContainsAnyInRange(0u, 0xfeffffffu);
        return new(result, deviceWidth, deviceHeight, filter, tint, opaque);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private RasterBitmap Resize(int width, int height, float deviceWidth, float deviceHeight, RasterFilterMode filter)
    {
        var source = filter == RasterFilterMode.Nearest ? bitmap : bitmap.DecodeForDisplay(deviceWidth, deviceHeight);
        var pixels = source.Pixels;
        int sw = source.Width, sh = source.Height;
        var result = new RasterBitmap(width, height);
        if (filter == RasterFilterMode.Linear && AdvSimd.Arm64.IsSupported && sw > 1 &&
            width is >= 32 and <= 4096 && height >= 8)
        {
            ResizeLinearArm64(source, result, deviceWidth, deviceHeight);
            return result;
        }
        var destination = result.Pixels;
        for (int y = 0; y < height; y++)
        {
            float v = (y + .5f) * sh / deviceHeight;
            int start = y * width;
            if (filter == RasterFilterMode.Nearest)
            {
                int row = Math.Min((int)v, sh - 1) * sw;
                for (int x = 0; x < width; x++)
                    destination[start + x] = pixels[row + Math.Min((int)((x + .5f) * sw / deviceWidth), sw - 1)];
                continue;
            }
            v = Math.Max(0, v - .5f);
            int top = (int)v * sw, bottom = Math.Min((int)v + 1, sh - 1) * sw;
            uint fy = (uint)((v - (int)v) * 255);
            for (int x = 0; x < width; x++)
            {
                float u = Math.Max(0, (x + .5f) * sw / deviceWidth - .5f);
                int left = (int)u, right = Math.Min(left + 1, sw - 1);
                uint fx = (uint)((u - left) * 255);
                static uint Mix(uint a, uint b, uint t) => RasterColor.Scale(a, 255 - t) + RasterColor.Scale(b, t);
                destination[start + x] = Mix(
                    Mix(pixels[top + left], pixels[top + right], fx),
                    Mix(pixels[bottom + left], pixels[bottom + right], fx), fy);
            }
        }
        return result;
    }

    private readonly record struct Column(int Left, Vector64<byte> Weights);

    // Process the four neighbours of one sample in a single NEON register.
    // Round each product before adding, exactly as the scalar path does.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private static void ResizeLinearArm64(RasterBitmap source, RasterBitmap result, float deviceWidth, float deviceHeight)
    {
        static Vector64<byte> Weights(uint fraction) =>
            Vector64.Create((255 - fraction) * 0x01010101u, fraction * 0x01010101u).AsByte();

        int sw = source.Width, sh = source.Height, width = result.Width;
        var columns = ArrayPool<Column>.Shared.Rent(width);
        try
        {
            for (int x = 0; x < width; x++)
            {
                float u = Math.Max(0, (x + .5f) * sw / deviceWidth - .5f);
                int left = (int)u;
                // Always load two adjacent pixels, including at the right edge.
                columns[x] = left >= sw - 1 ? new(sw - 2, Weights(255)) :
                    new(left, Weights((uint)((u - left) * 255)));
            }
            var pixels = source.Pixels;
            var destination = result.Pixels;
            for (int y = 0; y < result.Height; y++)
            {
                float v = Math.Max(0, (y + .5f) * sh / deviceHeight - .5f);
                int top = (int)v * sw, bottom = Math.Min((int)v + 1, sh - 1) * sw;
                var vertical = Weights((uint)((v - (int)v) * 255));
                for (int x = 0; x < width; x++)
                {
                    ref var column = ref columns[x];
                    var a = Vector64.LoadUnsafe(ref pixels[top + column.Left]);
                    var b = Vector64.LoadUnsafe(ref pixels[bottom + column.Left]);
                    var scaled = RasterCanvas.ScaleBytes(Vector128.Create(a, b).AsByte(),
                        Vector128.Create(column.Weights, column.Weights)).AsUInt32();
                    var rows = AdvSimd.AddPairwise(scaled.GetLower(), scaled.GetUpper()).AsByte();
                    var mixed = AdvSimd.MultiplyWideningLowerAndAdd(Vector128.Create((ushort)128), rows, vertical);
                    var pair = AdvSimd.AddHighNarrowingLower(mixed, mixed >> 8).AsUInt32();
                    destination[y * width + x] = pair[0] + pair[1];
                }
            }
        }
        finally { ArrayPool<Column>.Shared.Return(columns); }
    }

    public int Width => bitmap.Width;
    public int Height => bitmap.Height;
    public static RasterImage FromBitmap(RasterBitmap bitmap) => new(bitmap);
    public static RasterImage FromPixelCopy(RasterImageInfo info, IntPtr address, int stride)
    {
        byte[] data = new byte[checked(info.RowBytes * info.Height)];
        for (int i = 0; i < info.Height; i++)
            Marshal.Copy(address + checked(i * stride), data, i * info.RowBytes, info.RowBytes);
        return FromPixelCopy(info, data);
    }
    public static RasterImage FromPixelCopy(RasterImageInfo info, ReadOnlySpan<byte> data)
    {
        var result = new RasterBitmap(info);
        int size = info.RowBytes / info.Width;
        bool swap = info.ColorType == RasterColorType.Bgra8888;
        if (size == 4 && info.AlphaType == RasterAlphaType.Opaque)
        {
            var source = MemoryMarshal.Cast<byte, uint>(data);
            var pixels = result.Pixels;
            if (swap) RasterBitmap.CopyBgraRow(source[..pixels.Length], pixels);
            else source[..pixels.Length].CopyTo(pixels);
            for (int i = 0; i < pixels.Length; i++) pixels[i] |= 0xff000000;
            return new(result, opaqueFrame: true);
        }
        for (int i = 0; i < result.Pixels.Length; i++)
        {
            var p = data.Slice(i * size, size);
            var color = new RasterColor(p[swap ? 2 : 0], size > 1 ? p[1] : (byte)0, size == 4 ? p[swap ? 0 : 2] : (byte)0,
                size == 4 && info.AlphaType != RasterAlphaType.Opaque ? p[3] : (byte)255);
            result.Pixels[i] = info.AlphaType == RasterAlphaType.Premul && size == 4
                ? (uint)(color.Red | color.Green << 8 | color.Blue << 16 | color.Alpha << 24)
                : color.Packed;
        }
        return new(result);
    }
    public void Dispose() { }
}
internal sealed class RasterSurface : IDisposable
{
    public RasterBitmap Bitmap { get; }
    public RasterCanvas Canvas { get; }
    private RasterSurface(RasterImageInfo info)
    {
        Bitmap = new(info);
        Canvas = new(Bitmap);
    }
    public static RasterSurface Create(RasterImageInfo info) => new(info);
    public RasterImage Snapshot() => new(Bitmap.Clone());
    public void Dispose() => Canvas.Dispose();
}
internal enum RasterEncodedOrigin { TopLeft, TopRight, BottomRight, BottomLeft, LeftTop, RightTop, RightBottom, LeftBottom }

using System.Buffers.Binary;

namespace Miko.Graphics.Default;

internal sealed partial class RasterBitmap
{
    private static bool IsWebp(ReadOnlySpan<byte> data) =>
        data.Length >= 12 && data.StartsWith("RIFF"u8) && data.Slice(8, 4).SequenceEqual("WEBP"u8);

    private static bool TryReadWebpSize(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = height = 0;
        if (!WebpFrame.TryParse(data, out var frame)) return false;
        width = frame.CanvasWidth;
        height = frame.CanvasHeight;
        return true;
    }

    private static RasterBitmap? DecodeWebp(ReadOnlySpan<byte> data, int width, int height)
    {
        if (!WebpFrame.TryParse(data, out var frame) || frame.CanvasWidth != width || frame.CanvasHeight != height)
            return null;
        try
        {
            var bitmap = new RasterBitmap(width, height);
            frame.Decode(bitmap.Pixels);
            return bitmap;
        }
        catch (InvalidDataException) { return null; }
    }
}

// RFC 9649. Size probes borrow the compressed data and never decompress a plane.
// RasterBitmap represents a still image, so animated containers expose their first frame.
internal ref struct WebpFrame
{
    internal int CanvasWidth, CanvasHeight;
    private int width, height, x, y;
    private bool lossless;
    private ReadOnlySpan<byte> image, alpha;

    internal static int Read24(ReadOnlySpan<byte> data) => data[0] | data[1] << 8 | data[2] << 16;

    internal static bool TryParse(ReadOnlySpan<byte> data, out WebpFrame frame)
    {
        frame = default;
        if (data.Length < 12) return false;
        int length = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        if (length < 4 || length > data.Length - 8) return false;
        data = data.Slice(12, length - 4);
        bool animated = false, inFrame = false;
        while (data.Length >= 8)
        {
            var tag = data[..4];
            int size = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
            if (size < 0 || size > data.Length - 8 - (size & 1)) return false;
            var chunk = data.Slice(8, size);
            data = data[(8 + size + (size & 1))..];
            if (tag.SequenceEqual("VP8X"u8))
            {
                if (size != 10 || frame.CanvasWidth != 0) return false;
                frame.CanvasWidth = Read24(chunk[4..]) + 1;
                frame.CanvasHeight = Read24(chunk[7..]) + 1;
                animated = (chunk[0] & 2) != 0;
            }
            else if (tag.SequenceEqual("ANMF"u8))
            {
                if (!animated || inFrame || size < 16) return false;
                inFrame = true;
                frame.x = 2 * Read24(chunk);
                frame.y = 2 * Read24(chunk[3..]);
                frame.width = Read24(chunk[6..]) + 1;
                frame.height = Read24(chunk[9..]) + 1;
                if (frame.x + frame.width > frame.CanvasWidth || frame.y + frame.height > frame.CanvasHeight)
                    return false;
                data = chunk[16..];
            }
            else if (tag.SequenceEqual("ALPH"u8))
            {
                if (size < 2 || (chunk[0] & 3) > 1 || !frame.alpha.IsEmpty) return false;
                frame.alpha = chunk;
            }
            else if (tag.SequenceEqual("VP8 "u8) || tag.SequenceEqual("VP8L"u8))
            {
                frame.image = chunk;
                frame.lossless = tag[3] == 'L';
                return animated == inFrame && frame.CheckDimensions(inFrame);
            }
        }
        return false;
    }

    private bool CheckDimensions(bool inFrame)
    {
        int w, h;
        if (lossless)
        {
            if (image.Length <= 5 || image[0] != 0x2f || image[4] >= 32 || !alpha.IsEmpty) return false;
            uint bits = BinaryPrimitives.ReadUInt32LittleEndian(image[1..]);
            w = 1 + (int)(bits & 16383);
            h = 1 + (int)(bits >> 14 & 16383);
        }
        else
        {
            if (image.Length < 10 || (image[0] & 0x19) != 0x10 || (Read24(image) >> 5) >= image.Length - 10 ||
                !image.Slice(3, 3).SequenceEqual([(byte)0x9d, (byte)1, (byte)0x2a])) return false;
            w = BinaryPrimitives.ReadUInt16LittleEndian(image[6..]) & 16383;
            h = BinaryPrimitives.ReadUInt16LittleEndian(image[8..]) & 16383;
            if (w == 0 || h == 0 || (!alpha.IsEmpty && (alpha[0] & 3) == 0 && alpha.Length != w * h + 1))
                return false;
        }

        if (CanvasWidth == 0) (CanvasWidth, CanvasHeight) = (w, h);
        if (!inFrame) (width, height) = (CanvasWidth, CanvasHeight);
        return width == w && height == h && CanvasWidth <= 32768 && CanvasHeight <= 32768 &&
               (long)CanvasWidth * CanvasHeight <= 32 * 1024 * 1024;
    }

    internal void Decode(Span<uint> canvas)
    {
        // Use the front of the canvas as scratch space even for an offset animation frame.
        var pixels = canvas[..(width * height)];
        if (lossless)
        {
            new WebpLossless(image[5..]).Decode(pixels, width, height);
            foreach (ref uint argb in pixels)
            {
                uint rgb = (argb & 0xff00) | (argb & 255) << 16 | (argb >> 16 & 255);
                argb = RasterColor.Scale(0xff000000 | rgb, argb >> 24);
            }
        }
        else
        {
            new Vp8Decoder(image).Decode(pixels, width, height);
            if (!alpha.IsEmpty) ApplyAlpha(pixels);
        }

        if (width == CanvasWidth && height == CanvasHeight) return;
        for (int row = height - 1; row >= 0; row--)
        {
            var dest = canvas.Slice((y + row) * CanvasWidth, CanvasWidth);
            pixels.Slice(row * width, width).CopyTo(dest[x..]);
            dest[..x].Clear();
            dest[(x + width)..].Clear();
        }
        canvas[..(y * CanvasWidth)].Clear();
    }

    private void ApplyAlpha(Span<uint> pixels)
    {
        bool compressed = (alpha[0] & 3) == 1;
        int filter = alpha[0] >> 2 & 3;
        uint[]? plane = null;
        if (compressed)
        {
            plane = new uint[pixels.Length];
            new WebpLossless(alpha[1..]).Decode(plane, width, height);
        }
        for (int i = 0; i < pixels.Length; ++i)
        {
            int a = compressed ? (byte)(plane![i] >> 8) : alpha[i + 1];
            if (filter != 0 && i > 0)
            {
                int left = (int)(pixels[i - 1] >> 24);
                int top = i < width ? left : (int)(pixels[i - width] >> 24);
                if (i % width == 0 || filter == 2) a += top;
                else if (i < width || filter == 1) a += left;
                else a += Math.Clamp(left + top - (int)(pixels[i - width - 1] >> 24), 0, 255);
            }
            pixels[i] = RasterColor.Scale(pixels[i], (byte)a);
        }
    }
}

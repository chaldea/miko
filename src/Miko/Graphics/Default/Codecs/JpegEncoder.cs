using System.Numerics;

namespace Miko.Graphics.Default;

// Baseline sequential JPEG, one interleaved 4:4:4 scan. A shared quantization table
// and canonical codes keep the encoder small for camera stills that need rotation or scaling.
internal sealed class JpegEncoder
{
    private static readonly float[] Basis = CreateBasis();
    private readonly MemoryStream output = new();
    private readonly byte[] quant = new byte[64];
    private uint pending;
    private int count;

    private static float[] CreateBasis()
    {
        var basis = new float[64];
        for (int k = 0; k < 8; k++)
            for (int x = 0; x < 8; x++)
                basis[k * 8 + x] = k == 0 ? MathF.Sqrt(.125f) : .5f * MathF.Cos((2 * x + 1) * k * MathF.PI / 16);
        return basis;
    }

    private void Word(int n)
    {
        output.WriteByte((byte)(n >> 8));
        output.WriteByte((byte)n);
    }

    private void Bits(int value, int length)
    {
        pending = (pending << length) | ((uint)value & ((1u << length) - 1));
        count += length;
        while (count >= 8)
        {
            count -= 8;
            byte b = (byte)(pending >> count);
            output.WriteByte(b);
            if (b == 255) output.WriteByte(0);
        }
    }

    private void Header(int width, int height, int quality)
    {
        Word(0xffd8);
        Word(0xffe0);
        Word(16);
        output.Write("JFIF\0"u8);
        output.Write([1, 1, 0, 0, 1, 0, 1, 0, 0]);

        Word(0xffdb);
        Word(67);
        output.WriteByte(0);
        quality = Math.Clamp(quality, 1, 100);
        int factor = quality < 50 ? 5000 / quality : 200 - 2 * quality;
        foreach (int i in JpegDecoder.ZigZag)
        {
            int x = i % 8, y = i / 8;
            quant[i] = (byte)Math.Clamp(((10 + x * x + y * y) * factor + 50) / 100, 1, 255);
            output.WriteByte(quant[i]);
        }

        Word(0xffc0);
        Word(17);
        output.WriteByte(8);
        Word(height);
        Word(width);
        output.Write([3, 1, 0x11, 0, 2, 0x11, 0, 3, 0x11, 0]);

        // DC categories 0..11 use four bits. AC uses an 8-bit index into
        // EOB, ZRL, then the 16 possible runs for each of the ten magnitudes.
        Word(0xffc4);
        Word(2 + 17 + 12 + 17 + 162);
        output.WriteByte(0);
        for (int i = 1; i <= 16; i++) output.WriteByte((byte)(i == 4 ? 12 : 0));
        for (byte i = 0; i < 12; i++) output.WriteByte(i);
        output.WriteByte(0x10);
        for (int i = 1; i <= 16; i++) output.WriteByte((byte)(i == 8 ? 162 : 0));
        output.Write([0, 0xf0]);
        for (int run = 0; run < 16; run++)
            for (int size = 1; size <= 10; size++) output.WriteByte((byte)(run * 16 + size));

        Word(0xffda);
        Word(12);
        output.Write([3, 1, 0, 2, 0, 3, 0, 0, 63, 0]);
    }

    private void Block(ReadOnlySpan<float> input, ref int predictor)
    {
        Span<float> tmp = stackalloc float[64];
        Span<int> coefficients = stackalloc int[64];
        for (int y = 0; y < 8; y++)
            for (int u = 0; u < 8; u++)
            {
                float sum = 0;
                for (int x = 0; x < 8; x++) sum += input[8 * y + x] * Basis[8 * u + x];
                tmp[8 * y + u] = sum;
            }
        for (int v = 0; v < 8; v++)
            for (int u = 0; u < 8; u++)
            {
                float sum = 0;
                for (int y = 0; y < 8; y++) sum += tmp[8 * y + u] * Basis[8 * v + y];
                int index = 8 * v + u;
                coefficients[index] = (int)MathF.Round(sum / quant[index]);
            }

        int diff = coefficients[0] - predictor;
        predictor = coefficients[0];
        int size = BitOperations.Log2((uint)Math.Abs(diff)) + 1;
        if (diff == 0) size = 0;
        Bits(size, 4);
        Bits(diff < 0 ? diff - 1 : diff, size);
        int run = 0;
        for (int i = 1; i < 64; i++)
        {
            int value = Math.Clamp(coefficients[JpegDecoder.ZigZag[i]], -1023, 1023);
            if (value == 0) { run++; continue; }
            while (run >= 16) { Bits(1, 8); run -= 16; }
            size = BitOperations.Log2((uint)Math.Abs(value)) + 1;
            Bits(2 + run * 10 + size - 1, 8);
            Bits(value < 0 ? value - 1 : value, size);
            run = 0;
        }
        if (run != 0) Bits(0, 8);
    }

    internal byte[] Encode(RasterBitmap image, int quality)
    {
        if (image.Width > ushort.MaxValue || image.Height > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(image));
        Header(image.Width, image.Height, quality);
        Span<int> predictors = stackalloc int[3];
        predictors.Clear();
        Span<float> block = stackalloc float[192];
        for (int y = 0; y < image.Height; y += 8)
            for (int x = 0; x < image.Width; x += 8)
            {
                for (int i = 0; i < 64; i++)
                {
                    int u = Math.Min(x + i % 8, image.Width - 1), v = Math.Min(y + i / 8, image.Height - 1);
                    uint pixel = image.Pixels[v * image.Width + u];
                    float r = (byte)pixel, g = (byte)(pixel >> 8), b = (byte)(pixel >> 16);
                    block[i] = .299f * r + .587f * g + .114f * b - 128;
                    block[i + 64] = -.168736f * r - .331264f * g + .5f * b;
                    block[i + 128] = .5f * r - .418688f * g - .081312f * b;
                }
                for (int c = 0; c < 3; c++) Block(block.Slice(c * 64, 64), ref predictors[c]);
            }
        if (count > 0) Bits(255, 8 - count);
        Word(0xffd9);
        return output.ToArray();
    }
}

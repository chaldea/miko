using System.Buffers.Binary;
using System.Buffers;
using System.Runtime.CompilerServices;

namespace Miko.Graphics.Default;

// JPEG interchange streams. The input is borrowed only during this synchronous decode.
// Sequential scans can discard each block immediately. Progressive scans need the
// coefficients until EOI so successive approximation can revisit them.
internal ref partial struct JpegDecoder
{
    internal static ReadOnlySpan<byte> ZigZag =>
    [
         0, 1, 8,16, 9, 2, 3,10,17,24,32,25,18,11, 4, 5,
        12,19,26,33,40,48,41,34,27,20,13, 6, 7,14,21,28,
        35,42,49,56,57,50,43,36,29,22,15,23,30,37,44,51,
        58,59,52,45,38,31,39,46,53,60,61,54,47,55,62,63
    ];

    private sealed class Channel(byte id, int h, int v, int table)
    {
        internal readonly byte Id = id;
        internal readonly int H = h, V = v, Quantizer = table;
        internal int Stride, Columns, Rows, Predictor, Width, Height;
        internal byte[] Samples = [];
        internal short[]? Blocks;
        internal int SampleLength, BlockLength;
        internal int[]? Quant;
        internal Codebook? Dc, Ac;
        internal readonly byte[] Precision = new byte[64];
    }

    private ReadOnlySpan<byte> input;
    private int cursor, width, height, maxH, maxV, across, down, restart, blockSize;
    private int orientation, adobe;
    private bool progressive;
    private ulong pending;
    private int available, skipBlocks;
    private Channel[] channels;
    private readonly int[]?[] quantizers;
    private readonly Codebook?[] books;

    internal JpegDecoder(ReadOnlySpan<byte> data)
    {
        Require(data.StartsWith([ (byte)255, (byte)216 ]));
        input = data;
        cursor = 2;
        orientation = 1;
        adobe = -1;
        channels = [];
        quantizers = new int[4][];
        books = new Codebook[8];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Require(bool valid)
    {
        if (!valid) throw new InvalidDataException("Invalid JPEG stream.");
    }

    private static int Word(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16BigEndian(bytes);

    private byte Marker()
    {
        Require(cursor < input.Length && input[cursor] == 255);
        while (cursor < input.Length && input[cursor] == 255) cursor++;
        Require(cursor < input.Length);
        return input[cursor++];
    }

    private ReadOnlySpan<byte> Segment()
    {
        Require(cursor <= input.Length - 2);
        int n = Word(input[cursor..]);
        Require(n >= 2 && n <= input.Length - cursor);
        cursor += n;
        return input.Slice(cursor - n + 2, n - 2);
    }

    private static int Orientation(ReadOnlySpan<byte> exif)
    {
        if (exif.Length < 8) return 1;
        bool little = exif.StartsWith("II"u8);
        if (!little && !exif.StartsWith("MM"u8)) return 1;
        int U16(ReadOnlySpan<byte> s) => little ? BinaryPrimitives.ReadUInt16LittleEndian(s) : Word(s);
        uint U32(ReadOnlySpan<byte> s) => little ? BinaryPrimitives.ReadUInt32LittleEndian(s) : BinaryPrimitives.ReadUInt32BigEndian(s);
        uint ifd = U32(exif[4..]);
        if (U16(exif[2..]) != 42 || ifd > exif.Length - 2) return 1;
        var entries = exif[(int)ifd..];
        int count = Math.Min(U16(entries), (entries.Length - 2) / 12);
        for (int j = 0; j < count; j++)
        {
            var entry = entries[(2 + j * 12)..];
            if (U16(entry) != 274 || U16(entry[2..]) != 3 || U32(entry[4..]) != 1) continue;
            int value = U16(entry[8..]);
            if (value is >= 1 and <= 8) return value;
        }
        return 1;
    }

    private void Frame(ReadOnlySpan<byte> s, bool multiple)
    {
        Require(width == 0 && s.Length >= 6 && s[0] == 8);
        height = Word(s[1..]);
        width = Word(s[3..]);
        Require(width * (long)height is > 0 and <= 64 * 1024 * 1024);
        Require(s[5] is 1 or 3 or 4 && s.Length == 6 + s[5] * 3);
        progressive = multiple;
        channels = new Channel[s[5]];
        int units = 0;
        for (int i = 0; i < channels.Length; i++)
        {
            int pos = 6 + i * 3;
            byte id = s[pos], sampling = s[pos + 1], q = s[pos + 2];
            int h = sampling >> 4, v = sampling & 15;
            Require(h is >= 1 and <= 4 && v is >= 1 and <= 4 && q < 4);
            for (int j = 0; j < i; j++) Require(id != channels[j].Id);
            if (channels.Length == 1) h = v = 1;
            maxH = Math.Max(maxH, h);
            maxV = Math.Max(maxV, v);
            channels[i] = new(id, h, v, q);
            units += h * v;
        }
        Require(units <= 10);
        across = Ceil(width, maxH * 8);
        down = Ceil(height, maxV * 8);
    }

    private static int Ceil(int n, int d) => (n + d - 1) / d;

    private void Allocate()
    {
        long bytes = 4L * Ceil(width, 8 / blockSize) * Ceil(height, 8 / blockSize);
        foreach (var c in channels)
        {
            c.Columns = across * c.H;
            c.Rows = down * c.V;
            c.Stride = c.Columns * blockSize;
            c.Width = Ceil(width * c.H, maxH * (8 / blockSize));
            c.Height = Ceil(height * c.V, maxV * (8 / blockSize));
            bytes += (long)c.Columns * c.Rows * (blockSize * blockSize + (progressive ? 128 : 0));
        }
        Require(bytes <= 384L * 1024 * 1024);
        foreach (var c in channels)
        {
            c.SampleLength = checked(c.Stride * c.Rows * blockSize);
            c.Samples = ArrayPool<byte>.Shared.Rent(c.SampleLength);
            if (progressive)
            {
                c.BlockLength = checked(c.Columns * c.Rows * 64);
                c.Blocks = ArrayPool<short>.Shared.Rent(c.BlockLength);
                // Progressive scans only write coefficients present in the stream.
                c.Blocks.AsSpan(0, c.BlockLength).Clear();
            }
        }
    }

    internal (int Width, int Height, int Orientation) ReadInfo()
    {
        Parse(true);
        return orientation >= 5 ? (height, width, orientation) : (width, height, orientation);
    }

    internal RasterBitmap Decode(int reduction = 1)
    {
        Require(reduction is 1 or 2 or 4 or 8);
        blockSize = 8 / reduction;
        try
        {
            Parse(false);
            foreach (var c in channels)
            {
                Require(c.Precision[0] != 0);
                if (c.Blocks != null)
                    for (int y = 0; y < Ceil(c.Height, blockSize); y++)
                        for (int x = 0; x < Ceil(c.Width, blockSize); x++)
                            Reconstruct(c, x, y, c.Blocks.AsSpan((y * c.Columns + x) * 64, 64), blockSize);
            }
            return ConvertPixels(Ceil(width, reduction), Ceil(height, reduction));
        }
        finally
        {
            foreach (var c in channels)
            {
                if (c == null) continue; // Invalid header before all channels were constructed.
                if (c.Samples.Length != 0)
                {
                    ArrayPool<byte>.Shared.Return(c.Samples);
                    c.Samples = [];
                }
                if (c.Blocks is { } blocks)
                {
                    ArrayPool<short>.Shared.Return(blocks);
                    c.Blocks = null;
                }
            }
        }
    }

    private void Parse(bool headerOnly)
    {
        int scans = 0;
        while (true)
        {
            byte marker = Marker();
            if (marker == 0xd9)
            {
                Require(scans > 0);
                return;
            }
            var s = Segment();
            switch (marker)
            {
                case 0xc0 or 0xc1 or 0xc2:
                    Frame(s, marker == 0xc2);
                    break;
                case 0xe1 when s.StartsWith("Exif\0\0"u8):
                    orientation = Orientation(s[6..]);
                    break;
                case 0xee when s.Length >= 12 && s.StartsWith("Adobe"u8):
                    adobe = s[11];
                    break;
                case 0xdd:
                    Require(s.Length == 2);
                    restart = Word(s);
                    break;
                case 0xdb when !headerOnly:
                    while (!s.IsEmpty)
                    {
                        int q = s[0] & 15, step = 1 + (s[0] >> 4);
                        Require(q < 4 && step <= 2 && s.Length >= 1 + step * 64);
                        var table = quantizers[q] = new int[64];
                        for (int i = 0; i < 64; i++)
                        {
                            int v = step == 1 ? s[1 + i] : Word(s[(1 + i * 2)..]);
                            Require(v > 0);
                            table[ZigZag[i]] = v;
                        }
                        s = s[(1 + 64 * step)..];
                    }
                    break;
                case 0xc4 when !headerOnly:
                    while (!s.IsEmpty)
                    {
                        Require(s.Length >= 17 && (s[0] & 0xec) == 0);
                        var book = new Codebook(s[1..]);
                        books[(s[0] >> 4) * 4 + (s[0] & 3)] = book;
                        s = s[(17 + book.Symbols.Length)..];
                    }
                    break;
                case 0xda:
                    Require(width > 0 && ++scans <= 256);
                    if (headerOnly) return;
                    if (scans == 1) Allocate();
                    Scan(s);
                    break;
                case >= 0xc0 and <= 0xcf when marker != 0xc4:
                    throw new NotSupportedException("JPEG frame coding is unsupported.");
            }
        }
    }
}

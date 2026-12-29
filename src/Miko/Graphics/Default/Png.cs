using System.Buffers.Binary;
using System.IO.Compression;

namespace Miko.Graphics.Default;

internal sealed partial class RasterBitmap
{
    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly uint[] CrcTable = CreateTable();
    private static uint[] CreateTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int j = 0; j < 8; j++) c = (c >> 1) ^ ((c & 1) == 0 ? 0 : 0xedb88320);
            table[i] = c;
        }
        return table;
    }
    private static uint Crc(ReadOnlySpan<byte> bytes, uint c = uint.MaxValue)
    {
        foreach (var b in bytes) c = CrcTable[(c ^ b) & 255] ^ (c >> 8);
        return c;
    }
    public byte[] EncodePng()
    {
        using var stream = new MemoryStream();
        stream.Write(Signature);
        void Write(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
        {
            Span<byte> n = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(n, data.Length);
            stream.Write(n);
            stream.Write(type);
            stream.Write(data);
            BinaryPrimitives.WriteUInt32BigEndian(n, ~Crc(data, Crc(type)));
            stream.Write(n);
        }
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, Width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], Height);
        header[8] = 8;
        header[9] = 6;
        Write("IHDR"u8, header);
        using var buffer = new MemoryStream();
        using (var z = new ZLibStream(buffer, CompressionLevel.Fastest, true))
        {
            var row = new byte[Width * 4 + 1];
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    var p = GetPixel(x, y);
                    int i = 4 * x + 1;
                    row[i] = p.Red; row[i + 1] = p.Green; row[i + 2] = p.Blue; row[i + 3] = p.Alpha;
                }
                z.Write(row);
            }
        }
        Write("IDAT"u8, buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        Write("IEND"u8, []);
        return stream.ToArray();
    }
    public static RasterBitmap? Decode(string path)
    {
        using var stream = File.OpenRead(path);
        return Decode(stream);
    }
    internal static RasterBitmap? DecodeResource(Stream stream)
    {
        if (!stream.CanSeek || stream.Length - stream.Position > 32 * 1024 * 1024) return Decode(stream);
        var bytes = GC.AllocateUninitializedArray<byte>(checked((int)(stream.Length - stream.Position)));
        stream.ReadExactly(bytes);
        if (IsWebp(bytes))
            return TryReadWebpSize(bytes, out int w, out int h) ? new RasterBitmap(bytes, w, h) : null;
        if (bytes is not [0xff, 0xd8, .., 0xff, 0xd9]) return Decode(bytes);
        try
        {
            var info = new JpegDecoder(bytes).ReadInfo();
            return new RasterBitmap(bytes, info.Width, info.Height);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or NotSupportedException or OverflowException)
        {
            return null;
        }
    }

    public static RasterBitmap? Decode(Stream stream)
    {
        if (stream is MemoryStream ms && ms.TryGetBuffer(out var memory) && ms.Position <= ms.Length)
        {
            int offset = (int)ms.Position;
            ms.Position = ms.Length;
            return Decode(memory.AsSpan(offset));
        }
        if (stream.CanSeek && stream.Length - stream.Position is >= 0 and <= 32 * 1024 * 1024)
        {
            int n = (int)(stream.Length - stream.Position);
            var rented = System.Buffers.ArrayPool<byte>.Shared.Rent(n);
            try
            {
                stream.ReadExactly(rented.AsSpan(0, n));
                return Decode(rented.AsSpan(0, n));
            }
            finally { System.Buffers.ArrayPool<byte>.Shared.Return(rented); }
        }
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Decode(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
    }

    private static RasterBitmap? DecodeJpeg(ReadOnlySpan<byte> data, int factor)
    {
        try { return new JpegDecoder(data).Decode(factor); }
        catch (Exception e) when (e is InvalidDataException or IOException or NotSupportedException or OverflowException) { return null; }
    }

    public static RasterBitmap? Decode(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith([(byte)0xff, (byte)0xd8, (byte)0xff])) return DecodeJpeg(data, 1);
        if (!data.StartsWith(Signature))
            return IsWebp(data) && TryReadWebpSize(data, out int w, out int h) ? DecodeWebp(data, w, h) : null;
        data = data[8..];
        int width = 0, height = 0, format = 0;
        ReadOnlySpan<byte> palette = [], alpha = [];
        using var idat = new MemoryStream();
        while (data.Length >= 12)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(data);
            if ((uint)length > data.Length - 12) return null;
            var type = data.Slice(4, 4);
            var chunk = data.Slice(8, length);
            if (~Crc(chunk, Crc(type)) != BinaryPrimitives.ReadUInt32BigEndian(data[(8 + length)..])) return null;
            data = data[(12 + length)..];
            if (type.SequenceEqual("IHDR"u8))
            {
                if (length != 13 || width != 0 || chunk[8] != 8 || chunk[9] is not (0 or 2 or 3 or 4 or 6)
                    || chunk[10] != 0 || chunk[11] != 0 || chunk[12] != 0) return null;
                width = BinaryPrimitives.ReadInt32BigEndian(chunk);
                height = BinaryPrimitives.ReadInt32BigEndian(chunk[4..]);
                if (width <= 0 || height <= 0 || width > 32768 || height > 32768 || (long)width * height > 32 * 1024 * 1024) return null;
                format = chunk[9];
            }
            else if (type.SequenceEqual("PLTE"u8)) palette = chunk;
            else if (type.SequenceEqual("tRNS"u8)) alpha = chunk;
            else if (type.SequenceEqual("IDAT"u8)) idat.Write(chunk);
            else if (type.SequenceEqual("IEND"u8) && width > 0)
            {
                idat.Position = 0;
                try
                {
                    using var z = new ZLibStream(idat, CompressionMode.Decompress);
                    var bitmap = new RasterBitmap(width, height);
                    int bpp = format switch { 6 => 4, 2 => 3, 4 => 2, _ => 1 };
                    byte[] row = new byte[width * bpp], prev = new byte[row.Length];
                    for (int y = 0; y < height; y++)
                    {
                        int filter = z.ReadByte();
                        if ((uint)filter > 4) return null;
                        z.ReadExactly(row);
                        for (int i = 0; i < row.Length; i++)
                        {
                            int a = i < bpp ? 0 : row[i - bpp], b = prev[i], c = i < bpp ? 0 : prev[i - bpp];
                            row[i] += (byte)(filter switch { 1 => a, 2 => b, 3 => (a + b) / 2, 4 => Paeth(a, b, c), _ => 0 });
                        }
                        for (int x = 0; x < width; x++)
                        {
                            int i = x * bpp;
                            byte s = row[i];
                            if (format == 3 && s * 3 + 2 >= palette.Length) return null;
                            RasterColor color = format switch
                            {
                                3 => new(palette[s * 3], palette[s * 3 + 1], palette[s * 3 + 2], s < alpha.Length ? alpha[s] : (byte)255),
                                0 => new(s, s, s, alpha.Length == 2 && alpha[1] == s ? (byte)0 : (byte)255),
                                4 => new(s, s, s, row[i + 1]),
                                2 => new(s, row[i + 1], row[i + 2], alpha.Length == 6 && alpha[1] == s && alpha[3] == row[i + 1] && alpha[5] == row[i + 2] ? (byte)0 : (byte)255),
                                _ => new(s, row[i + 1], row[i + 2], row[i + 3])
                            };
                            bitmap.Pixels[y * width + x] = color.Packed;
                        }
                        (row, prev) = (prev, row);
                    }
                    return z.ReadByte() == -1 ? bitmap : null;
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException) { return null; }
            }
        }
        return null;
    }
    private static int Paeth(int a, int b, int c)
    {
        int x = Math.Abs(b - c), y = Math.Abs(a - c), z = Math.Abs(a + b - 2 * c);
        return x <= y && x <= z ? a : y <= z ? b : c;
    }
}

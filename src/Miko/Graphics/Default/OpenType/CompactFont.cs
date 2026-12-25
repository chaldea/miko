using System.Globalization;
using System.Numerics;

namespace Miko.Graphics.Default;

// Keep the INDEX objects as slices of the font file. In particular a CID font can
// have tens of thousands of glyph programs, only a few of which a screen uses.
internal sealed partial class CompactFont
{
    private readonly ReadOnlyMemory<byte> table;
    private readonly Programs chars, globals;
    private readonly record struct Face(Programs Locals, Matrix3x2 Transform);
    private readonly Face[] faces;
    private readonly ushort[]? selection;
    private readonly bool version2;

    private static void Check(bool valid)
    {
        if (!valid) throw new InvalidDataException("Invalid compact font.");
    }

    private static int Unsigned(ReadOnlySpan<byte> s, ref int p, int bytes)
    {
        int value = 0;
        while (bytes-- > 0) value = checked(value * 256 + s[p++]);
        return value;
    }

    private readonly struct Programs
    {
        private readonly ReadOnlyMemory<byte> index;
        private readonly int start, size;
        internal readonly int Count;

        internal Programs(ReadOnlyMemory<byte> data, ref int offset, bool wide)
        {
            Count = Unsigned(data.Span, ref offset, wide ? 4 : 2);
            if (Count == 0) return;
            size = data.Span[offset++];
            Check(size is >= 1 and <= 4);
            start = checked((Count + 1) * size - 1);
            index = data[offset..];
            Check(At(0) == start + 1);
            offset = checked(offset + At(Count));
            Check(offset <= data.Length);
        }

        private int At(int i)
        {
            int p = checked(i * size);
            return checked(start + Unsigned(index.Span, ref p, size));
        }

        internal ReadOnlyMemory<byte> this[int i]
        {
            get
            {
                Check((uint)i < Count);
                return index[At(i)..At(i + 1)];
            }
        }

        internal ReadOnlyMemory<byte> Subroutine(int number) =>
            this[checked(number + (Count < 1240 ? 107 : Count < 33900 ? 1131 : 32768))];
    }

    private static double Number(int tag, ReadOnlySpan<byte> data, ref int p)
    {
        if (tag == 28) return (short)Unsigned(data, ref p, 2);
        if (tag == 29 || tag == 255)
        {
            int value = ((sbyte)data[p++] << 24) | Unsigned(data, ref p, 3);
            return tag == 255 ? value / 65536d : value;
        }
        if (tag == 30)
        {
            Span<char> digits = stackalloc char[64];
            int used = 0;
            while (true)
            {
                int pair = data[p++];
                for (int shift = 4; shift >= 0; shift -= 4)
                {
                    int token = (pair >> shift) & 15;
                    if (token == 15)
                    {
                        Check(double.TryParse(digits[..used], NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
                            && double.IsFinite(v));
                        return v;
                    }
                    Check(token != 13 && used < 62);
                    digits[used++] = "0123456789.EE?-"[token];
                    if (token == 12) digits[used++] = '-';
                }
            }
        }
        Check(tag >= 32);
        if (tag <= 246) return tag - 139;
        int magnitude = 108 + ((tag - 247) % 4) * 256 + data[p++];
        return tag < 251 ? magnitude : -magnitude;
    }

    private static Dictionary<int, double[]> Dictionary(ReadOnlySpan<byte> data)
    {
        var fields = new Dictionary<int, double[]>();
        // Large CJK collections can have odd byte offsets above 2^24. Keep DICT integers exact.
        Span<double> values = stackalloc double[513];
        int n = 0, p = 0;
        while (p < data.Length)
        {
            int t = data[p++];
            if (t >= 28) values[n++] = Number(t, data, ref p);
            else
            {
                if (t == 12) t = 1200 + data[p++];
                if (t is 17 or 18 or 19 or 24 or 1207 or 1236 or 1237)
                    fields[t] = values[..n].ToArray();
                n = 0;
            }
        }
        return fields;
    }

    private static Matrix3x2 Matrix(double[] m) => new((float)m[0], (float)m[1], (float)m[2], (float)m[3], (float)m[4], (float)m[5]);

    internal CompactFont(ReadOnlyMemory<byte> data, bool wide, int glyphs, int em)
    {
        table = data;
        version2 = wide;
        var bytes = data.Span;
        int p = bytes[2];
        ReadOnlyMemory<byte> top;
        if (wide)
        {
            int length = Be.U16(bytes, 3);
            top = data.Slice(p, length);
            p += length;
        }
        else
        {
            _ = new Programs(data, ref p, false);
            top = new Programs(data, ref p, false)[0];
            _ = new Programs(data, ref p, false);
        }
        globals = new Programs(data, ref p, wide);
        var fields = Dictionary(top.Span);
        Check(fields.TryGetValue(17, out var programs));
        int pos = checked((int)programs![0]);
        chars = new Programs(data, ref pos, wide);
        Check(chars.Count == glyphs);
        var design = fields.TryGetValue(1207, out var matrix)
            ? Matrix(matrix) * Matrix3x2.CreateScale(em) : Matrix3x2.Identity;
        if (fields.TryGetValue(24, out var store)) variations = checked((int)store[0] + 2);
        if (!fields.TryGetValue(1236, out var fonts))
        {
            faces = [ReadFace(fields, design)];
            return;
        }
        pos = checked((int)fonts[0]);
        var index = new Programs(data, ref pos, wide);
        Check(index.Count is > 0 and <= 4096);
        faces = new Face[index.Count];
        for (int i = 0; i < faces.Length; i++)
        {
            var local = Dictionary(index[i].Span);
            // A standalone FD matrix maps to text space. Convert to design units
            // once, even when the top dictionary omits its FontMatrix.
            var transform = local.TryGetValue(1207, out var m)
                ? Matrix(m) * (matrix == null ? Matrix3x2.CreateScale(em) : design)
                : design;
            faces[i] = ReadFace(local, transform);
        }
        if (faces.Length == 1) return;
        Check(fields.TryGetValue(1237, out var fd));
        pos = checked((int)fd![0]);
        selection = new ushort[glyphs];
        int format = bytes[pos++];
        if (format == 0)
        {
            for (int i = 0; i < glyphs; i++) selection[i] = bytes[pos++];
        }
        else
        {
            Check(format is 3 or 4);
            int size = format == 3 ? 2 : 4;
            int count = Unsigned(bytes, ref pos, size);
            Check(count <= glyphs);
            int first = Unsigned(bytes, ref pos, size);
            Check(first == 0);
            for (int i = 0; i < count; i++)
            {
                int face = Unsigned(bytes, ref pos, size / 2);
                int end = Unsigned(bytes, ref pos, size);
                Check(first < end && end <= glyphs);
                selection.AsSpan(first, end - first).Fill((ushort)face);
                first = end;
            }
            Check(first == glyphs);
        }
    }

    private Face ReadFace(Dictionary<int, double[]> dict, Matrix3x2 matrix)
    {
        if (!dict.TryGetValue(18, out var pair)) return new(default, matrix);
        int offset = checked((int)pair[1]);
        var priv = Dictionary(table.Span.Slice(offset, checked((int)pair[0])));
        if (!priv.TryGetValue(19, out var subrs)) return new(default, matrix);
        offset = checked(offset + (int)subrs[0]);
        return new(new Programs(table, ref offset, version2), matrix);
    }

    private readonly int variations;
    private int Regions(int i)
    {
        var store = table.Span[variations..];
        Check(variations > 0 && (uint)i < Be.U16(store, 6));
        int pos = checked((int)Be.U32(store, 8 + i * 4));
        return Be.U16(store, checked(pos + 4));
    }
}

using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Numerics;

namespace Miko.Graphics.Default;

// Table offsets in a TrueType collection are relative to the start of the file.
internal sealed class RasterTypeface : IDisposable
{
    private readonly ReadOnlyMemory<byte> data;
    private readonly int cmap, loca, glyf, hmtx, metrics, glyphs;
    private readonly CompactFont? cff;
    internal ReadOnlyMemory<byte> Substitutions { get; }
    private readonly bool longLoca;
    public int UnitsPerEm { get; }
    public int Ascent { get; }
    public int Descent { get; }
    public int FontWeight { get; }
    public RasterFontStyleSlant FontSlant { get; }
    public string FamilyName { get; }
    public static RasterTypeface Default => RasterFontManager.Default.Primary;
    private int U(int p) => BinaryPrimitives.ReadUInt16BigEndian(data.Span[p..]);
    private int S(int p) => (short)U(p);
    private int I(int p) => BinaryPrimitives.ReadInt32BigEndian(data.Span[p..]);
    private static bool Invalid(Exception e) => e is ArgumentException or IndexOutOfRangeException or InvalidDataException or OverflowException;
    public static RasterTypeface? FromStream(Stream stream)
    {
        if (stream.CanSeek)
        {
            var bytes = GC.AllocateUninitializedArray<byte>(checked((int)(stream.Length - stream.Position)));
            stream.ReadExactly(bytes);
            return FromOwnedBytes(bytes);
        }
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return FromOwnedBytes(buffer.ToArray());
    }

    internal static RasterTypeface? FromOwnedBytes(ReadOnlyMemory<byte> bytes)
    {
        try { return new(bytes); }
        catch (Exception ex) when (Invalid(ex)) { return null; }
    }
    // Retain the existing mapping and inspect only the name tables until we
    // have found the requested face. TTC face order varies across OS releases.
    internal RasterTypeface? FindCollectionFace(string postScriptName)
    {
        if (!data.Span.StartsWith("ttcf"u8)) return null;
        var target = System.Text.Encoding.BigEndianUnicode.GetBytes(postScriptName);
        try
        {
            int count = I(8);
            if ((uint)count > 256) return null;
            for (int i = 0; i < count; i++)
            {
                int root = I(12 + 4 * i);
                for (int j = 0; j < U(root + 4); j++)
                {
                    int record = root + 12 + 16 * j;
                    if (!data.Span.Slice(record, 4).SequenceEqual("name"u8)) continue;
                    int name = I(record + 8);
                    for (int k = 0; k < U(name + 2); k++)
                    {
                        int p = name + 6 + 12 * k;
                        if (U(p + 6) != 6 || U(p) is not (0 or 3)) continue;
                        if (data.Span.Slice(name + U(name + 4) + U(p + 10), U(p + 8)).SequenceEqual(target))
                            return i == 0 ? this : new RasterTypeface(data, i);
                    }
                    break;
                }
            }
        }
        catch (Exception e) when (Invalid(e)) { }
        return null;
    }

    private RasterTypeface(ReadOnlyMemory<byte> bytes, int faceIndex = 0)
    {
        data = bytes;
        int root = I(0) == 0x74746366 ? I(12 + 4 * faceIndex) : 0;
        int tableLength = 0;
        int Table(ReadOnlySpan<byte> tag, bool optional = false)
        {
            for (int i = 0; i < U(root + 4); i++)
            {
                int p = root + 12 + 16 * i;
                if (!data.Span.Slice(p, 4).SequenceEqual(tag)) continue;
                int offset = I(p + 8);
                tableLength = I(p + 12);
                _ = data.Span.Slice(offset, tableLength);
                return offset;
            }
            return optional ? 0 : throw new InvalidDataException();
        }
        int head = Table("head"u8), hhea = Table("hhea"u8), os = Table("OS/2"u8, true);
        UnitsPerEm = U(head + 18);
        longLoca = S(head + 50) != 0;
        metrics = U(hhea + 34);
        glyphs = U(Table("maxp"u8) + 4);
        if (UnitsPerEm < 16 || metrics == 0 || metrics > glyphs) throw new InvalidDataException();
        Ascent = S(hhea + 4);
        Descent = S(hhea + 6);
        FontWeight = os == 0 ? 400 : U(os + 4);
        FontSlant = (U(head + 44) & 2) != 0 ? RasterFontStyleSlant.Italic : RasterFontStyleSlant.Upright;
        hmtx = Table("hmtx"u8);
        int compact = Table("CFF "u8, true);
        bool cff2 = compact == 0;
        if (cff2) compact = Table("CFF2"u8, true);
        if (compact != 0)
            cff = new CompactFont(data.Slice(compact, tableLength), cff2, glyphs, UnitsPerEm);
        else
        {
            loca = Table("loca"u8);
            glyf = Table("glyf"u8);
        }
        int gsub = Table("GSUB"u8, true);
        if (gsub != 0) Substitutions = data.Slice(gsub, tableLength);
        int name = Table("name"u8, true);
        FamilyName = "Default";
        if (name != 0)
            for (int i = 0; i < U(name + 2); i++)
            {
                int p = name + 6 + 12 * i;
                if (U(p + 6) != 1 || U(p) is not (0 or 3)) continue;
                FamilyName = System.Text.Encoding.BigEndianUnicode.GetString(data.Span.Slice(name + U(name + 4) + U(p + 10), U(p + 8)));
                break;
            }
        int table = Table("cmap"u8);
        for (int i = 0; i < U(table + 2); i++)
        {
            int p = table + 4 + 8 * i;
            if (U(p) is not (0 or 3)) continue;
            int offset = checked(table + I(p + 4));
            if (U(offset) is 4 or 12) cmap = offset;
            if (U(offset) == 12) break;
        }
        if (cmap == 0) throw new InvalidDataException();
        _ = data.Span.Slice(hmtx, metrics * 4);
        if (cff == null) _ = data.Span.Slice(loca, (glyphs + 1) * (longLoca ? 4 : 2));
    }
    public ushort Glyph(int scalar)
    {
        try
        {
            int id = Lookup(scalar);
            return (uint)id < glyphs ? (ushort)id : (ushort)0;
        }
        catch (Exception e) when (Invalid(e)) { return 0; }
    }
    private int Lookup(int code)
    {
        int low = 0;
        if (U(cmap) == 12)
        {
            int high = I(cmap + 12);
            if ((uint)high > data.Length / 12) return 0;
            while (low < high)
            {
                int mid = (low + high) / 2, p = cmap + 16 + 12 * mid;
                if (code < I(p)) high = mid;
                else if (code > I(p + 4)) low = mid + 1;
                else return I(p + 8) + code - I(p);
            }
            return 0;
        }
        if ((uint)code > 65535) return 0;
        int size = U(cmap + 6), limit = size / 2;
        while (low < limit)
        {
            int mid = (low + limit) / 2;
            if (U(cmap + 14 + 2 * mid) < code) low = mid + 1;
            else limit = mid;
        }
        int start = cmap + 16 + size + 2 * low;
        if (low == size / 2 || code < U(start)) return 0;
        int range = start + 2 * size, offset = U(range);
        int id = offset == 0 ? code : U(range + offset + 2 * (code - U(start)));
        return id == 0 ? 0 : (ushort)(id + S(start + size));
    }
    public int Advance(ushort id) => U(hmtx + 4 * Math.Min((int)id, metrics - 1));
    private int Offset(int id) => longLoca ? I(loca + 4 * id) : 2 * U(loca + 2 * id);
    public RasterPath Outline(ushort id, float scale)
    {
        var path = new RasterPath();
        int budget = 65536;
        try
        {
            if (cff != null) cff.Draw(path, id, scale);
            else Append(path, id, Matrix3x2.CreateScale(scale, -scale), 0, ref budget);
        }
        catch (Exception e) when (Invalid(e)) { path.Reset(); }
        return path;
    }
    private void Append(RasterPath path, int id, Matrix3x2 transform, int depth, ref int budget)
    {
        if (depth > 12 || id >= glyphs || --budget < 0) throw new InvalidDataException();
        int offset = Offset(id), end = Offset(id + 1);
        if (offset == end) return;
        int p = checked(glyf + offset), count = S(p);
        p += 10;
        if (count < 0)
        {
            int flags;
            do
            {
                flags = U(p);
                int child = U(p + 2);
                p += 4;
                int Arg()
                {
                    if ((flags & 1) == 0) return (sbyte)data.Span[p++];
                    p += 2;
                    return S(p - 2);
                }
                float F() { p += 2; return S(p - 2) / 16384f; }
                int x = Arg(), y = Arg();
                if ((flags & 2) == 0) throw new InvalidDataException();
                var m = Matrix3x2.Identity;
                if ((flags & 8) != 0) m = Matrix3x2.CreateScale(F());
                else if ((flags & 64) != 0) m = Matrix3x2.CreateScale(F(), F());
                else if ((flags & 128) != 0) m = new(F(), F(), F(), F(), 0, 0);
                m.Translation = new(x, y);
                Append(path, child, m * transform, depth + 1, ref budget);
            } while ((flags & 32) != 0);
            return;
        }
        if (count == 0) return;
        int endpoints = p;
        p += 2 * count;
        int n = U(p - 2) + 1;
        if ((budget -= n) < 0 || count > n) throw new InvalidDataException();
        p += 2 + U(p);
        Span<byte> bits = new byte[n];
        for (int i = 0; i < n;)
        {
            byte f = data.Span[p++];
            int repeat = (f & 8) == 0 ? 1 : data.Span[p++] + 1;
            bits.Slice(i, repeat).Fill(f);
            i += repeat;
        }
        Span<Vector2> points = new Vector2[n];
        for (int axis = 0; axis < 2; axis++)
        {
            int pos = 0;
            for (int i = 0; i < n; i++)
            {
                bool same = (bits[i] & (16 << axis)) != 0;
                if ((bits[i] & (2 << axis)) != 0) pos += (same ? 1 : -1) * data.Span[p++];
                else if (!same) { pos += S(p); p += 2; }
                if (axis == 0) points[i].X = pos;
                else points[i] = Vector2.Transform(new(points[i].X, pos), transform);
            }
        }
        int first = 0;
        for (int c = 0; c < count; c++)
        {
            int last = U(endpoints + 2 * c);
            if (last < first || last >= n) throw new InvalidDataException();
            var start = (bits[first] & 1) != 0 ? points[first] : (bits[last] & 1) != 0 ? points[last] : (points[first] + points[last]) / 2;
            path.MoveTo(start.X, start.Y);
            Vector2? control = null;
            for (int i = first; i <= last; i++)
            {
                var point = points[i];
                bool on = (bits[i] & 1) != 0;
                if (control is { } q)
                {
                    var target = on ? point : (q + point) / 2;
                    path.QuadTo(q.X, q.Y, target.X, target.Y);
                }
                else if (on && i != first) path.LineTo(point.X, point.Y);
                control = on ? null : point;
            }
            if (control is { } final) path.QuadTo(final.X, final.Y, start.X, start.Y);
            path.Close();
            first = last + 1;
        }
    }
    public void Dispose() { }
}

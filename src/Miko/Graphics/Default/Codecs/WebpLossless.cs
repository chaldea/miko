using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Miko.Graphics.Default;

// RFC 9649 section 3. VP8L and compressed ALPH chunks use the same image
// stream. All transforms and the color cache operate on straight ARGB.
internal ref struct WebpLossless(ReadOnlySpan<byte> data)
{
    private ReadOnlySpan<byte> input = data;
    private uint bits;
    private int available;
    // Bound the combined storage for prefix trees, including metadata images.
    private int remainingNodes = 8 * 1024 * 1024;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Read(int n)
    {
        if (available < n) Refill(n);
        int result = (int)(bits & ((1u << n) - 1));
        bits >>= n;
        available -= n;
        return result;
    }

    private void Refill(int n)
    {
        if (input.Length >= 4)
        {
            int bytes = (32 - available) >> 3;
            bits |= BinaryPrimitives.ReadUInt32LittleEndian(input) << available;
            input = input[bytes..];
            available += bytes * 8;
            return;
        }
        while (available < n)
        {
            if (input.IsEmpty) throw new InvalidDataException();
            bits |= (uint)input[0] << available;
            input = input[1..];
            available += 8;
        }
    }

    private readonly record struct Transform(int Kind, int Width, int Shift, uint[] Map);
    private static int Blocks(int size, int shift) => ((size - 1) >> shift) + 1;

    internal void Decode(Span<uint> pixels, int width, int height)
    {
        var transforms = new Transform[4];
        int count = 0, seen = 0;
        while (Read(1) != 0)
        {
            int kind = Read(2);
            if ((seen & (1 << kind)) != 0) throw new InvalidDataException();
            seen |= 1 << kind;
            if (kind == 3)
            {
                int colors = Read(8) + 1;
                var palette = new uint[256]; // out-of-table indices are transparent
                ReadImage(palette.AsSpan(0, colors), colors, 1, false);
                for (int i = 1; i < colors; i++) palette[i] = Add(palette[i], palette[i - 1]);
                int shift = colors <= 2 ? 3 : colors <= 4 ? 2 : colors <= 16 ? 1 : 0;
                transforms[count++] = new(kind, width, shift, palette);
                width = Blocks(width, shift);
            }
            else if (kind == 2) transforms[count++] = new(kind, width, 0, []);
            else
            {
                int shift = Read(3) + 2;
                transforms[count++] = new(kind, width, shift, Metadata(width, height, shift));
            }
        }
        ReadImage(pixels[..(width * height)], width, height, true);
        while (count > 0) Undo(transforms[--count], pixels, height);
    }

    private uint[] Metadata(int width, int height, int shift)
    {
        int w = Blocks(width, shift), h = Blocks(height, shift);
        var map = new uint[w * h];
        ReadImage(map, w, h, false);
        return map;
    }

    // Add modulo 256 without propagating carries between channels.
    private static uint Add(uint a, uint b) =>
        (((a & 0x00ff00ff) + (b & 0x00ff00ff)) & 0x00ff00ff) |
        (((a & 0xff00ff00) + (b & 0xff00ff00)) & 0xff00ff00);

    private static void Undo(Transform t, Span<uint> pixels, int height)
    {
        int width = t.Width, shift = t.Shift, stride = Blocks(width, shift);
        if (t.Kind == 3)
        {
            // Unpack backwards to avoid overwriting still-packed indices.
            int bits = 8 >> shift, mask = (1 << bits) - 1;
            for (int y = height - 1; y >= 0; y--)
            for (int x = width - 1; x >= 0; x--)
            {
                int packed = (byte)(pixels[y * stride + (x >> shift)] >> 8);
                pixels[y * width + x] = t.Map[(packed >> ((x * bits) & 7)) & mask];
            }
            return;
        }
        if (t.Kind == 2)
        {
            foreach (ref uint p in pixels[..(width * height)])
                p = Add(p, (p >> 8 & 255) * 0x10001);
            return;
        }
        for (int y = 0, i = 0; y < height; y++)
        for (int x = 0; x < width; x++, i++)
        {
            uint info = t.Map[(y >> shift) * stride + (x >> shift)];
            if (t.Kind == 1)
            {
                uint p = pixels[i];
                int g = (sbyte)(p >> 8);
                int r = (byte)(p >> 16) + ((sbyte)info * g >> 5);
                int b = (byte)p + ((sbyte)(info >> 8) * g >> 5) + ((sbyte)(info >> 16) * (sbyte)r >> 5);
                pixels[i] = (p & 0xff00ff00) | (uint)(byte)r << 16 | (byte)b;
            }
            else
            {
                // At the right edge the top-right predictor wraps to this row's first pixel.
                uint pred = i == 0 ? 0xff000000 : y == 0 ? pixels[i - 1] : x == 0 ? pixels[i - width] :
                    Predict((byte)(info >> 8), pixels[i - 1], pixels[i - width], pixels[i - width - 1], pixels[i - width + 1]);
                pixels[i] = Add(pixels[i], pred);
            }
        }
    }

    private static uint Predict(int mode, uint left, uint top, uint corner, uint right)
    {
        static uint Avg(uint a, uint b) => (a & b) + (((a ^ b) & 0xfefefefe) >> 1);
        switch (mode)
        {
            case 0: return 0xff000000;
            case 1: return left;
            case 2: return top;
            case 3: return right;
            case 4: return corner;
            case 5: return Avg(Avg(left, right), top);
            case 6: return Avg(left, corner);
            case 7: return Avg(left, top);
            case 8: return Avg(corner, top);
            case 9: return Avg(top, right);
            case 10: return Avg(Avg(left, corner), Avg(top, right));
            case > 13: throw new InvalidDataException();
        }
        int difference = 0;
        uint result = 0;
        for (int i = 0; i < 32; i += 8)
        {
            int l = (byte)(left >> i), t = (byte)(top >> i), c = (byte)(corner >> i);
            if (mode == 11) difference += Math.Abs(t - c) - Math.Abs(l - c);
            else
            {
                int avg = (l + t) >> 1;
                int value = mode == 12 ? l + t - c : avg + (avg - c) / 2;
                result |= (uint)Math.Clamp(value, 0, 255) << i;
            }
        }
        return mode == 11 ? (difference < 0 ? left : top) : result;
    }

    // A negative child is the complement of a symbol, a nonnegative
    // child is the offset of a pair of branches. A lone leaf takes no bits.
    private readonly record struct Code(int Root, short[] Children);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Symbol(Code code)
    {
        int node = code.Root;
        while (node >= 0) node = code.Children[node + Read(1)];
        return ~node;
    }

    private Code Build(scoped ReadOnlySpan<byte> lengths)
    {
        Span<int> counts = stackalloc int[16];
        counts.Clear();
        int leaves = 0, last = 0;
        for (int i = 0; i < lengths.Length; i++)
        {
            if (lengths[i] == 0) continue;
            counts[lengths[i]]++;
            leaves++;
            last = i;
        }
        if (leaves == 1) return new(~last, []);
        if (leaves == 0) throw new InvalidDataException();

        // Assign canonical codes in order of length, then symbol. Check
        // completeness before inserting paths so no branch can overlap a leaf.
        int next = 0;
        for (int i = 1; i <= 15; i++)
        {
            int count = counts[i];
            counts[i] = next;
            next += count;
            if (next > 1 << i) throw new InvalidDataException();
            next <<= 1;
        }
        if (next != 1 << 16) throw new InvalidDataException();
        int size = 2 * (leaves - 1);
        if ((remainingNodes -= size) < 0) throw new InvalidDataException();
        var tree = new short[size];
        int used = 2;
        for (int symbol = 0; symbol < lengths.Length; symbol++)
        {
            int length = lengths[symbol];
            if (length == 0) continue;
            int path = counts[length]++, node = 0;
            for (int i = length - 1; i > 0; i--)
            {
                int index = node + (path >> i & 1);
                if (tree[index] == 0)
                {
                    tree[index] = (short)used;
                    used += 2;
                }
                node = tree[index];
            }
            tree[node + (path & 1)] = (short)~symbol;
        }
        return new(0, tree);
    }

    private Code ReadCode(int alphabet)
    {
        if (Read(1) != 0)
        {
            bool pair = Read(1) != 0;
            int first = Read(Read(1) == 0 ? 1 : 8);
            int second = pair ? Read(8) : first;
            if (first >= alphabet || second >= alphabet) throw new InvalidDataException();
            if (first == second) return new(~first, []);
            return new(0, [(short)~Math.Min(first, second), (short)~Math.Max(first, second)]);
        }

        ReadOnlySpan<byte> order = [17, 18, 0, 1, 2, 3, 4, 5, 16, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];
        Span<byte> prefix = stackalloc byte[19];
        prefix.Clear();
        int n = Read(4) + 4;
        for (int i = 0; i < n; i++) prefix[order[i]] = (byte)Read(3);
        var code = Build(prefix);
        int limit = Read(1) == 0 ? alphabet : 2 + Read(2 + 2 * Read(3));
        if (limit > alphabet) throw new InvalidDataException();
        Span<byte> lengths = stackalloc byte[alphabet]; // at most 280 + 2048
        lengths.Clear();
        byte previous = 8;
        int pos = 0;
        while (pos < alphabet && limit-- > 0)
        {
            int value = Symbol(code);
            if (value < 16)
            {
                lengths[pos++] = (byte)value;
                if (value != 0) previous = (byte)value;
                continue;
            }
            int repeat = value == 16 ? 3 + Read(2) : value == 17 ? 3 + Read(3) : 11 + Read(7);
            if (repeat > alphabet - pos) throw new InvalidDataException();
            if (value == 16) lengths.Slice(pos, repeat).Fill(previous);
            pos += repeat;
        }
        return Build(lengths);
    }

    private int Prefix(int value)
    {
        if (value < 4) return value + 1;
        int n = (value >> 1) - 1;
        return ((2 + (value & 1)) << n) + Read(n) + 1;
    }

    private void ReadImage(Span<uint> pixels, int width, int height, bool main)
    {
        int cacheBits = 0;
        if (Read(1) != 0)
        {
            cacheBits = Read(4);
            if (cacheBits is < 1 or > 11) throw new InvalidDataException();
        }
        uint[] cache = cacheBits == 0 ? [] : new uint[1 << cacheBits];
        uint[] groups = [];
        int shift = 0, stride = 0, maximum = 0;
        if (main && Read(1) != 0)
        {
            shift = Read(3) + 2;
            stride = Blocks(width, shift);
            groups = Metadata(width, height, shift);
            foreach (uint p in groups) maximum = Math.Max(maximum, (ushort)(p >> 8));
        }
        var codes = new Code[(maximum + 1) * 5];
        for (int i = 0; i < codes.Length; i++)
            codes[i] = ReadCode((i % 5) switch { 0 => 280 + cache.Length, 4 => 40, _ => 256 });

        int pos = 0;
        while (pos < pixels.Length)
        {
            int group = 0;
            if (groups.Length != 0)
            {
                int index = ((pos / width) >> shift) * stride + ((pos % width) >> shift);
                group = 5 * (ushort)(groups[index] >> 8);
            }
            int start = pos;
            int green = Symbol(codes[group]);
            if (green < 256)
            {
                int red = Symbol(codes[group + 1]), blue = Symbol(codes[group + 2]), alpha = Symbol(codes[group + 3]);
                pixels[pos++] = (uint)(alpha << 24 | red << 16 | green << 8 | blue);
            }
            else if (green >= 280) pixels[pos++] = cache[green - 280];
            else
            {
                int length = Prefix(green - 256);
                int code = Prefix(Symbol(codes[group + 4]));
                int distance = code - 120;
                if (code <= 120)
                {
                    int pair = (code - 1) * 2;
                    distance = Math.Max(1, Neighbors[pair] + Neighbors[pair + 1] * width);
                }
                if (distance > pos || length > pixels.Length - pos) throw new InvalidDataException();
                for (int i = 0; i < length; i++, pos++) pixels[pos] = pixels[pos - distance];
            }

            if (cacheBits == 0) continue;
            for (int i = start; i < pos; i++)
            {
                uint p = pixels[i];
                cache[(0x1e35a7bdu * p) >> (32 - cacheBits)] = p;
            }
        }
    }

    // (x, y) distance offsets from RFC 9649, figure 20.
    private static ReadOnlySpan<sbyte> Neighbors =>
    [
         0, 1,   1, 0,   1, 1,  -1, 1,   0, 2,   2, 0,   1, 2,  -1, 2,
         2, 1,  -2, 1,   2, 2,  -2, 2,   0, 3,   3, 0,   1, 3,  -1, 3,
         3, 1,  -3, 1,   2, 3,  -2, 3,   3, 2,  -3, 2,   0, 4,   4, 0,
         1, 4,  -1, 4,   4, 1,  -4, 1,   3, 3,  -3, 3,   2, 4,  -2, 4,
         4, 2,  -4, 2,   0, 5,   3, 4,  -3, 4,   4, 3,  -4, 3,   5, 0,
         1, 5,  -1, 5,   5, 1,  -5, 1,   2, 5,  -2, 5,   5, 2,  -5, 2,
         4, 4,  -4, 4,   3, 5,  -3, 5,   5, 3,  -5, 3,   0, 6,   6, 0,
         1, 6,  -1, 6,   6, 1,  -6, 1,   2, 6,  -2, 6,   6, 2,  -6, 2,
         4, 5,  -4, 5,   5, 4,  -5, 4,   3, 6,  -3, 6,   6, 3,  -6, 3,
         0, 7,   7, 0,   1, 7,  -1, 7,   5, 5,  -5, 5,   7, 1,  -7, 1,
         4, 6,  -4, 6,   6, 4,  -6, 4,   2, 7,  -2, 7,   7, 2,  -7, 2,
         3, 7,  -3, 7,   7, 3,  -7, 3,   5, 6,  -5, 6,   6, 5,  -6, 5,
         8, 0,   4, 7,  -4, 7,   7, 4,  -7, 4,   8, 1,   8, 2,   6, 6,
        -6, 6,   8, 3,   5, 7,  -5, 7,   7, 5,  -7, 5,   8, 4,   6, 7,
        -6, 7,   7, 6,  -7, 6,   8, 5,   7, 7,  -7, 7,   8, 6,   8, 7,
    ];
}

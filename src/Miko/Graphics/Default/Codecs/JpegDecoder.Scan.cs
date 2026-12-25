using System.Runtime.CompilerServices;

namespace Miko.Graphics.Default;

internal ref partial struct JpegDecoder
{
    private sealed class Codebook
    {
        internal readonly byte[] Symbols;
        internal readonly ushort[] Prefix = new ushort[512];
        internal readonly int[] End = new int[17], Offset = new int[17];

        internal Codebook(ReadOnlySpan<byte> definition)
        {
            int code = 0, n = 0;
            for (int length = 1; length <= 16; length++)
            {
                code <<= 1;
                Offset[length] = n - code;
                int count = definition[length - 1];
                Require(code + count < 1 << length && n + count <= 256 && 16 + n + count <= definition.Length);
                if (length <= 9)
                {
                    int repeats = 512 >> length;
                    for (int j = 0; j < count; j++)
                        Prefix.AsSpan((code + j) * repeats, repeats).Fill((ushort)(length << 8 | definition[16 + n + j]));
                }
                n += count;
                End[length] = code += count;
            }
            Require(n != 0);
            Symbols = definition.Slice(16, n).ToArray();
        }
    }

    // Keep a left-aligned window. Leave markers for the segment parser, including
    // restart markers right after a short Huffman code at the end of an MCU.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Refill()
    {
        // Six bytes always fit when the Huffman reader needs another 16-bit prefix.
        // A 0xff byte may be stuffed or introduce a marker. Leave those to the byte loop.
        if (available <= 16 && cursor <= input.Length - 8)
        {
            ulong word = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(input[cursor..]);
            ulong inverted = ~word;
            if (((inverted - 0x0101010101010101UL) & word & 0x8080808080808080UL) == 0)
            {
                pending |= (word & 0xffffffffffff0000UL) >> available;
                cursor += 6;
                available += 48;
                return;
            }
        }

        while (available <= 56 && cursor < input.Length)
        {
            byte next = input[cursor];
            if (next == 255)
            {
                if (cursor + 1 >= input.Length || input[cursor + 1] != 0) break;
                cursor++;
            }
            cursor++;
            pending |= (ulong)next << (56 - available);
            available += 8;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Take(int count)
    {
        if (count == 0) return 0;
        if (available < count) Refill();
        Require(available >= count);
        int value = (int)(pending >> (64 - count));
        pending <<= count;
        available -= count;
        return value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Symbol(Codebook table)
    {
        if (available < 16) Refill();
        int fast = table.Prefix[pending >> 55];
        if (fast != 0)
        {
            int size = fast >> 8;
            Require(available >= size);
            pending <<= size;
            available -= size;
            return fast & 255;
        }
        for (int n = 10; n <= 16 && n <= available; n++)
        {
            int code = (int)(pending >> (64 - n));
            if (code >= table.End[n]) continue;
            available -= n;
            pending <<= n;
            return table.Symbols[table.Offset[n] + code];
        }
        throw new InvalidDataException("Invalid JPEG entropy code.");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Signed(int size)
    {
        if (size == 0) return 0;
        Require(size <= 11);
        int bits = Take(size);
        return bits >= (1 << (size - 1)) ? bits : bits + 1 - (1 << size);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Scan(ReadOnlySpan<byte> s)
    {
        Require(s.Length >= 6 && s[0] > 0 && s[0] <= channels.Length && s.Length == s[0] * 2 + 4);
        int first = s[^3], last = s[^2], high = s[^1] >> 4, low = s[^1] & 15;
        if (progressive)
        {
            Require(first <= last && last <= 63 && (first == 0 ? last == 0 : s[0] == 1));
            Require(low <= 13 && (high == 0 || high == low + 1));
        }
        else Require(first == 0 && last == 63 && high == 0 && low == 0);

        var parts = new Channel[s[0]];
        for (int j = 0; j < parts.Length; j++)
        {
            int k = 0;
            while (k < channels.Length && channels[k].Id != s[1 + j * 2]) k++;
            Require(k < channels.Length);
            var c = parts[j] = channels[k];
            int selectors = s[2 + j * 2];
            Require((selectors & 0xcc) == 0);
            c.Dc = books[selectors >> 4];
            c.Ac = books[4 + (selectors & 3)];
            c.Quant ??= quantizers[c.Quantizer];
            Require(c.Quant != null && (first != 0 || high > 0 || c.Dc != null) && (last == 0 || c.Ac != null));
            if (first > 0) Require(c.Precision[0] > 0);
            for (int b = first; b <= last; b++)
            {
                Require(c.Precision[b] == (high == 0 ? 0 : high + 1));
                c.Precision[b] = (byte)(low + 1);
            }
            c.Predictor = 0;
        }

        bool interleaved = parts.Length > 1;
        int cols = interleaved ? across : Ceil(width * parts[0].H, maxH * 8);
        int rows = interleaved ? down : Ceil(height * parts[0].V, maxV * 8);
        int sequence = 0, remaining = restart;
        pending = 0;
        available = skipBlocks = 0;
        Span<short> scratch = stackalloc short[64];
        for (int my = 0; my < rows; my++)
        for (int mx = 0; mx < cols; mx++)
        {
            if (restart != 0 && remaining-- == 0)
            {
                Require(available <= 7 && skipBlocks == 0 && Marker() == 0xd0 + (sequence++ & 7));
                remaining = restart - 1;
                available = 0;
                pending = 0;
                foreach (var part in parts) part.Predictor = 0;
            }
            foreach (var c in parts)
            {
                int nx = interleaved ? c.H : 1, ny = interleaved ? c.V : 1;
                for (int dy = 0; dy < ny; dy++)
                for (int dx = 0; dx < nx; dx++)
                {
                    int x = mx * nx + dx, y = my * ny + dy;
                    Span<short> block = scratch;
                    if (c.Blocks == null) block.Clear();
                    else block = c.Blocks.AsSpan((y * c.Columns + x) * 64, 64);
                    if (first == 0)
                    {
                        if (high == 0)
                        {
                            c.Predictor = checked((short)(c.Predictor + Signed(Symbol(c.Dc!))));
                            block[0] = checked((short)(c.Predictor << low));
                        }
                        else block[0] |= (short)(Take(1) << low);
                    }
                    if (last > 0)
                    {
                        if (high != 0) Refine(c.Ac!, block, first, last, 1 << low);
                        else ReadAc(c.Ac!, block, Math.Max(first, 1), last, low);
                    }
                    if (!progressive) Reconstruct(c, x, y, block, blockSize);
                }
            }
        }
        Require(skipBlocks == 0 && available <= 7);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void ReadAc(Codebook table, scoped Span<short> block, int k, int end, int low)
    {
        if (skipBlocks > 0) { skipBlocks--; return; }
        while (k <= end)
        {
            int symbol = Symbol(table);
            int zeros = symbol >> 4, size = symbol & 15;
            if (size == 0)
            {
                if (zeros == 15) { k += 16; Require(k <= end + 1); continue; }
                Require(progressive || zeros == 0);
                skipBlocks = (1 << zeros) - 1 + Take(zeros);
                return;
            }
            k += zeros;
            Require(k <= end && size <= 10);
            block[ZigZag[k++]] = checked((short)(Signed(size) << low));
        }
    }

    private void Refine(Codebook table, scoped Span<short> block, int k, int end, int bit)
    {
        while (k <= end && skipBlocks == 0)
        {
            int symbol = Symbol(table), zeros = symbol >> 4, size = symbol & 15;
            Require(size <= 1);
            if (size == 0 && zeros < 15)
            {
                skipBlocks = (1 << zeros) + Take(zeros);
                break;
            }
            int next = size == 0 ? 0 : Take(1) != 0 ? bit : -bit;
            bool placed = false;
            while (k <= end)
            {
                ref short value = ref block[ZigZag[k++]];
                if (value != 0) Correct(ref value, bit);
                else if (zeros-- == 0) { value = (short)next; placed = true; break; }
            }
            Require(placed);
        }
        if (skipBlocks == 0) return;
        skipBlocks--;
        for (; k <= end; k++)
        {
            ref short value = ref block[ZigZag[k]];
            if (value != 0) Correct(ref value, bit);
        }
    }

    private void Correct(ref short value, int bit)
    {
        if (Take(1) != 0 && (Math.Abs((int)value) & bit) == 0)
            value = checked((short)(value + (value < 0 ? -bit : bit)));
    }
}

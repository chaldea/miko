using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Miko.Graphics.Default;

// WebP embeds a single VP8 key frame. The mode stream and up to eight
// independent coefficient streams advance together in raster order (RFC 6386).
internal ref partial struct Vp8Decoder
{
    private readonly ReadOnlySpan<byte> payload;
    private BoolReader header, tokens;
    private Span<byte> probabilities;
    private bool segmentMap, simpleFilter;
    private int segmentRoot, segmentLow, segmentHigh, skipProbability, sharpness;
    private int columns, rows, yStride, uvStride;
    private Span<byte> luma, blue, red, filters;

    internal Vp8Decoder(ReadOnlySpan<byte> data)
    {
        int size = WebpFrame.Read24(data) >> 5;
        header = new BoolReader(data.Slice(10, size));
        payload = data[(10 + size)..];
    }

    // Store just the arithmetic state and offsets between rows. This keeps
    // even the eight-partition case stack-only without retaining input arrays.
    private struct Partition
    {
        internal int Offset, End;
        internal Arithmetic State;
    }

    private struct Arithmetic
    {
        internal int Range, Available;
        internal ulong Value;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int WithSign(ref BoolReader reader, int value)
        {
            Normalize(ref reader);
            int half = (Range + 1) >> 1;
            int mask = (half - 1 - (int)(Value >> 56)) >> 31;
            Value -= (ulong)(half & mask) << 56;
            Range = half - (Range & mask & 1);
            return (value ^ mask) - mask;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool Bit(ref BoolReader reader, int probability = 128)
        {
            Normalize(ref reader);
            return Branch(probability);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool Bit(ref BoolReader reader, ReadOnlySpan<byte> table, int index)
        {
            Normalize(ref reader);
            return Branch(table[index]);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool Branch(int probability)
        {
            int split = ((Range - 1) * probability) >> 8;
            if ((int)(Value >> 56) <= split)
            {
                Range = split + 1;
                return false;
            }
            Value -= (ulong)(split + 1) << 56;
            Range -= split + 1;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Normalize(ref BoolReader reader)
        {
            int shift = BitOperations.LeadingZeroCount((uint)Range) - 24;
            Range <<= shift;
            Value <<= shift;
            Available -= shift;
            if (Available < 0)
            {
                var (bits, count) = reader.Fetch();
                Value |= bits << -Available;
                Available += count;
                if (Available < -8) throw new InvalidDataException();
            }
        }
    }

    private ref struct BoolReader
    {
        private readonly ReadOnlySpan<byte> data;
        internal int Offset;
        internal Arithmetic State;

        internal BoolReader(ReadOnlySpan<byte> data, Partition part = default)
        {
            this.data = data;
            Offset = part.Offset;
            State = part.State;
            if (State.Range != 0) return;
            State.Range = 255;
            var (bits, count) = Fetch();
            State.Value = bits << 8;
            State.Available = count - 8;
        }

        internal (ulong, int) Fetch()
        {
            if (Offset <= data.Length - 8)
            {
                ulong value = BinaryPrimitives.ReadUInt64BigEndian(data[Offset..]);
                Offset += 7;
                return (value >> 8, 56);
            }
            int count = (data.Length - Offset) * 8;
            ulong tail = 0;
            for (int shift = 48; Offset < data.Length; shift -= 8)
                tail |= (ulong)data[Offset++] << shift;
            return (tail, count);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool Bit(int probability = 128) => State.Bit(ref this, probability);

        internal int Read(int count)
        {
            int value = 0;
            while (count-- > 0) value = value * 2 + (Bit() ? 1 : 0);
            return value;
        }

        internal int Delta(int count)
        {
            if (!Bit()) return 0;
            int value = Read(count);
            return Bit() ? -value : value;
        }
    }

    private struct Segment
    {
        internal int Q, Level, SubblockLevel, Ydc, Yac, Y2dc, Y2ac, UVdc, UVac;
    }

    private int ReadHeader(scoped Span<Segment> segments)
    {
        if (header.Bit()) throw new InvalidDataException(); // reserved color space
        header.Bit(); // clamping hint
        bool absolute = false;
        if (header.Bit())
        {
            segmentMap = header.Bit();
            if (header.Bit())
            {
                absolute = header.Bit();
                foreach (ref var segment in segments) segment.Q = header.Delta(7);
                foreach (ref var segment in segments) segment.Level = header.Delta(6);
            }
            if (segmentMap)
            {
                segmentRoot = header.Bit() ? header.Read(8) : 255;
                segmentLow = header.Bit() ? header.Read(8) : 255;
                segmentHigh = header.Bit() ? header.Read(8) : 255;
            }
        }

        simpleFilter = header.Bit();
        int level = header.Read(6);
        sharpness = header.Read(3);
        int frameDelta = 0, modeDelta = 0;
        if (header.Bit() && header.Bit())
        {
            // Only the intra frame and B_PRED entries apply to key frames.
            for (int i = 0; i < 8; i++)
            {
                int delta = header.Delta(6);
                if (i == 0) frameDelta = delta;
                if (i == 4) modeDelta = delta;
            }
        }

        int count = 1 << header.Read(2);
        int baseQ = header.Read(7), ydc = header.Delta(4), y2dc = header.Delta(4), y2ac = header.Delta(4);
        int uvdc = header.Delta(4), uvac = header.Delta(4);
        foreach (ref var s in segments)
        {
            int q = s.Q + (absolute ? 0 : baseQ);
            s.Ydc = DcQuant[Math.Clamp(q + ydc, 0, 127)];
            s.Yac = AcQuant[Math.Clamp(q, 0, 127)];
            s.Y2dc = DcQuant[Math.Clamp(q + y2dc, 0, 127)] * 2;
            s.Y2ac = Math.Max(8, AcQuant[Math.Clamp(q + y2ac, 0, 127)] * 155 / 100);
            s.UVdc = Math.Min(132, (int)DcQuant[Math.Clamp(q + uvdc, 0, 127)]);
            s.UVac = AcQuant[Math.Clamp(q + uvac, 0, 127)];
            int strength = Math.Clamp(s.Level + (absolute ? 0 : level), 0, 63) + frameDelta;
            s.Level = Math.Clamp(strength, 0, 63);
            s.SubblockLevel = Math.Clamp(strength + modeDelta, 0, 63);
        }

        header.Bit(); // refresh entropy probabilities for subsequent frames
        DefaultProbabilities.CopyTo(probabilities);
        for (int i = 0; i < probabilities.Length; i++)
            if (header.Bit(UpdateProbabilities[i])) probabilities[i] = (byte)header.Read(8);
        skipProbability = header.Bit() ? header.Read(8) : -1;
        return count;
    }

    internal void Decode(Span<uint> pixels, int width, int height)
    {
        columns = (width + 15) / 16;
        rows = (height + 15) / 16;
        // One border sample above and to the left of every plane.
        yStride = columns * 16 + 1;
        uvStride = columns * 8 + 1;
        int yLength = yStride * (16 * rows + 1), uvLength = uvStride * (8 * rows + 1);
        int scratchSize = yLength + 2 * uvLength + columns * (rows + 13) + DefaultProbabilities.Length;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(scratchSize);
        try
        {
            luma = buffer.AsSpan(0, yLength);
            blue = buffer.AsSpan(yLength, uvLength);
            red = buffer.AsSpan(yLength + uvLength, uvLength);
            var rest = buffer.AsSpan(yLength + 2 * uvLength);
            filters = rest[..(columns * rows)];
            probabilities = rest.Slice(filters.Length, DefaultProbabilities.Length);
            var above = rest.Slice(filters.Length + probabilities.Length, columns * 13);
            above.Clear();
            luma[..yStride].Fill(127);
            blue[..uvStride].Fill(127);
            red[..uvStride].Fill(127);
            DecodeRows(above);
            Filter();
            ConvertPixels(pixels, width, height);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private void DecodeRows(Span<byte> above)
    {
        Span<Segment> segments = stackalloc Segment[4];
        segments.Clear();
        int count = ReadHeader(segments);
        Span<Partition> partitions = stackalloc Partition[8];
        int offset = (count - 1) * 3;
        if (offset > payload.Length) throw new InvalidDataException();
        for (int i = 0; i < count; i++)
        {
            int size = i == count - 1 ? payload.Length - offset : WebpFrame.Read24(payload[(i * 3)..]);
            if (size > payload.Length - offset) throw new InvalidDataException();
            partitions[i] = new Partition { Offset = offset, End = offset + size };
            offset += size;
        }

        // Each context contains four luma modes and nine nonzero flags
        // (four Y, two U, two V and the most recent Y2 block).
        Span<byte> left = stackalloc byte[13];
        Span<byte> modes = stackalloc byte[16];
        for (int row = 0; row < rows; row++)
        {
            left.Clear();
            for (int i = 1; i <= 16; i++) luma[(row * 16 + i) * yStride] = 129;
            for (int i = 1; i <= 8; i++) blue[(row * 8 + i) * uvStride] = red[(row * 8 + i) * uvStride] = 129;
            ref var part = ref partitions[row & (count - 1)];
            tokens = new BoolReader(payload[..part.End], part);

            for (int col = 0; col < columns; col++)
            {
                int index = !segmentMap ? 0 : header.Bit(segmentRoot)
                    ? (header.Bit(segmentHigh) ? 3 : 2) : (header.Bit(segmentLow) ? 1 : 0);
                bool skip = skipProbability >= 0 && header.Bit(skipProbability);
                var top = above.Slice(13 * col, 13);
                int mode = ReadModes(top, left, modes);
                int chroma = !header.Bit(142) ? 0 : !header.Bit(114) ? 1 : !header.Bit(183) ? 2 : 3;
                ref var segment = ref segments[index];
                bool residual = Reconstruct(col, row, mode, chroma, modes, skip, segment, top[4..], left[4..]);
                int strength = mode == 4 ? segment.SubblockLevel : segment.Level;
                filters[row * columns + col] = (byte)(strength | (mode == 4 || residual ? 64 : 0));
            }
            part.Offset = tokens.Offset;
            part.State = tokens.State;
        }
    }

    private int ReadModes(Span<byte> top, scoped Span<byte> left, scoped Span<byte> modes)
    {
        if (header.Bit(145))
        {
            int mode = header.Bit(156) ? (header.Bit() ? 3 : 2) : (header.Bit(163) ? 1 : 0);
            ReadOnlySpan<byte> map = [0, 2, 3, 1];
            top[..4].Fill(map[mode]);
            left[..4].Fill(map[mode]);
            return mode;
        }
        var state = header.State;
        for (int i = 0; i < 16; i++)
        {
            int x = i & 3, y = i >> 2;
            var p = IntraProbabilities.Slice((top[x] * 10 + left[y]) * 9, 9);
            int mode;
            if (!state.Bit(ref header, p, 0)) mode = 0;
            else if (!state.Bit(ref header, p, 1)) mode = 1;
            else if (!state.Bit(ref header, p, 2)) mode = 2;
            else if (!state.Bit(ref header, p, 3)) mode = !state.Bit(ref header, p, 4) ? 3 : state.Bit(ref header, p, 5) ? 6 : 5;
            else mode = !state.Bit(ref header, p, 6) ? 4 : !state.Bit(ref header, p, 7) ? 7 : state.Bit(ref header, p, 8) ? 9 : 8;
            modes[i] = top[x] = left[y] = (byte)mode;
        }
        header.State = state;
        return 4;
    }

    private int ReadBlock(scoped Span<int> block, int type, int dc, int ac, int context)
    {
        ReadOnlySpan<byte> bands = [0, 33, 66, 99, 198, 132, 165, 198, 198, 198, 198, 198, 198, 198, 198, 231];
        ReadOnlySpan<byte> zigzag = [0, 1, 4, 8, 5, 2, 3, 6, 9, 12, 13, 10, 7, 11, 14, 15];
        var state = tokens.State;
        int start = type == 0 ? 1 : 0;
        int n = start;
        var table = probabilities.Slice(type * 264, 264);
        var p = table.Slice(bands[start] + context * 11, 11);
        while (state.Bit(ref tokens, p, 0))
        {
            // A zero token guarantees at least one more token (no EOB branch).
            while (!state.Bit(ref tokens, p, 1))
            {
                if (++n == 16) { tokens.State = state; return n; }
                p = table.Slice(bands[n], 11);
            }
            int value = state.Bit(ref tokens, p, 2) ? Magnitude(p, ref state) : 1;
            int signed = state.WithSign(ref tokens, value);
            block[zigzag[n]] = signed * (n == 0 ? dc : ac);
            if (++n == 16) break;
            p = table.Slice(bands[n] + (value == 1 ? 11 : 22), 11);
        }
        tokens.State = state;
        return n == start ? 0 : n;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Magnitude(ReadOnlySpan<byte> p, scoped ref Arithmetic state)
    {
        if (!state.Bit(ref tokens, p, 3)) return !state.Bit(ref tokens, p, 4) ? 2 : state.Bit(ref tokens, p, 5) ? 4 : 3;
        if (!state.Bit(ref tokens, p, 6))
        {
            if (!state.Bit(ref tokens, p, 7)) return state.Bit(ref tokens, 159) ? 6 : 5;
            return 7 + (state.Bit(ref tokens, 165) ? 2 : 0) + (state.Bit(ref tokens, 145) ? 1 : 0);
        }
        int category = state.Bit(ref tokens, p, 8) ? (state.Bit(ref tokens, p, 10) ? 3 : 2) : (state.Bit(ref tokens, p, 9) ? 1 : 0);
        ReadOnlySpan<byte> extra = category switch
        {
            0 => [173, 148, 140],
            1 => [176, 155, 140, 135],
            2 => [180, 157, 141, 134, 130],
            _ => [254, 254, 243, 230, 196, 177, 153, 140, 133, 130, 129]
        };
        int value = 0;
        foreach (byte prob in extra) value = value * 2 + (state.Bit(ref tokens, prob) ? 1 : 0);
        return (8 << category) + 3 + value;
    }
}

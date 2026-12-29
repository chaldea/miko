namespace Miko.Graphics.Default;

// OpenType GSUB type 4, used by fonts that encode joined emoji as ccmp ligatures.
// All offsets are relative to the containing table. Unrecognized lookups leave cmap glyphs intact.
internal static class Ligatures
{
    public static int Substitute(ReadOnlySpan<byte> table, Span<ushort> glyphs, Span<int> clusters)
    {
        int count = glyphs.Length;
        if (table.IsEmpty) return count;
        try
        {
            var features = table[Be.U16(table, 6)..];
            var lookups = table[Be.U16(table, 8)..];
            for (int i = 0; i < Be.U16(features, 0); i++)
            {
                int record = 2 + 6 * i;
                if (!features.Slice(record, 4).SequenceEqual("ccmp"u8)) continue;
                var feature = features[Be.U16(features, record + 4)..];
                for (int j = 0; j < Be.U16(feature, 2); j++)
                {
                    int index = Be.U16(feature, 4 + 2 * j);
                    if (index >= Be.U16(lookups, 0)) continue;
                    var lookup = lookups[Be.U16(lookups, 2 + 2 * index)..];
                    if (Be.U16(lookup, 0) != 4) continue;
                    for (int pos = 0; pos < count - 1; pos++)
                    {
                        for (int k = 0; k < Be.U16(lookup, 4); k++)
                        {
                            var sub = lookup[Be.U16(lookup, 6 + 2 * k)..];
                            int length = Match(sub, glyphs[pos..count], out ushort replacement);
                            if (length < 2) continue;
                            glyphs[pos] = replacement;
                            glyphs[(pos + length)..count].CopyTo(glyphs[(pos + 1)..]);
                            clusters[(pos + length)..count].CopyTo(clusters[(pos + 1)..]);
                            count -= length - 1;
                            break;
                        }
                    }
                }
            }
        }
        catch (ArgumentOutOfRangeException) { /* Truncated optional table. */ }
        return count;
    }

    private static int Match(ReadOnlySpan<byte> sub, ReadOnlySpan<ushort> input, out ushort replacement)
    {
        replacement = 0;
        if (Be.U16(sub, 0) != 1) return 0;
        int index = CoverageIndex(sub[Be.U16(sub, 2)..], input[0]);
        if (index < 0 || index >= Be.U16(sub, 4)) return 0;
        var set = sub[Be.U16(sub, 6 + 2 * index)..];
        for (int i = 0; i < Be.U16(set, 0); i++)
        {
            var ligature = set[Be.U16(set, 2 + 2 * i)..];
            int length = Be.U16(ligature, 2);
            if (length < 2 || length > input.Length) continue;
            int j = 1;
            while (j < length && Be.U16(ligature, 2 + 2 * j) == input[j]) j++;
            if (j != length) continue;
            replacement = Be.U16(ligature, 0);
            return length;
        }
        return 0;
    }

    private static int CoverageIndex(ReadOnlySpan<byte> coverage, ushort glyph)
    {
        int format = Be.U16(coverage, 0);
        if (format is not (1 or 2)) return -1;
        int low = 0, high = Be.U16(coverage, 2) - 1;
        while (low <= high)
        {
            int mid = (low + high) / 2;
            int offset = 4 + mid * (format == 1 ? 2 : 6);
            int start = Be.U16(coverage, offset);
            int end = format == 1 ? start : Be.U16(coverage, offset + 2);
            if (glyph < start) high = mid - 1;
            else if (glyph > end) low = mid + 1;
            else return format == 1 ? mid : Be.U16(coverage, offset + 4) + glyph - start;
        }
        return -1;
    }
}

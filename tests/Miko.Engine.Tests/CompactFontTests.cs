using Miko.Graphics.Default;
using System.Buffers.Binary;
using Xunit;

namespace Miko.Engine.Tests;

public class CompactFontTests
{
    [Theory]
    [InlineData(64)]
    [InlineData(0x01000001)] // An odd FDArray offset beyond the exact integer range of a float.
    public void CidFontUsesExactOffsetsAndScalesLocalMatrixOnce(int fdOffset)
    {
        // A synthetic CFF2 table with one 500 x 700 design-unit contour.
        // It has no top-level matrix. The FD supplies a 0.001 scale on both axes.
        byte[] table = new byte[fdOffset + 21];
        ReadOnlySpan<byte> header =
        [
            2, 0, 5, 0, 13,
            29, 0, 0, 0, 22, 17, 29, 0, 0, 0, 0, 12, 36,
            0, 0, 0, 0,
            0, 0, 0, 1, 1, 1, 10,
            139, 139, 21, 248, 136, 6, 249, 80, 7
        ];
        header.CopyTo(table);
        BinaryPrimitives.WriteInt32BigEndian(table.AsSpan(12), fdOffset);
        ReadOnlySpan<byte> dictionaries =
        [
            0, 0, 0, 1, 1, 1, 15,
            30, 0x0a, 0, 0x1f, 139, 139, 30, 0x0a, 0, 0x1f, 139, 139, 12, 7
        ];
        dictionaries.CopyTo(table.AsSpan(fdOffset));

        var font = new CompactFont(table, wide: true, glyphs: 1, em: 1000);
        using var path = new RasterPath();
        font.Draw(path, 0, 0.02f);
        path.GetTightBounds(out var bounds);
        Assert.Equal(10f, bounds.Width, 3);
        Assert.Equal(14f, bounds.Height, 3);
    }
}

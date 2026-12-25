using System.Buffers.Binary;

namespace Miko.Graphics.Default;

internal static class Be
{
    public static byte U8(ReadOnlySpan<byte> s, int p) => s[p];
    public static ushort U16(ReadOnlySpan<byte> s, int p) => BinaryPrimitives.ReadUInt16BigEndian(s[p..]);
    public static short I16(ReadOnlySpan<byte> s, int p) => BinaryPrimitives.ReadInt16BigEndian(s[p..]);
    public static uint U32(ReadOnlySpan<byte> s, int p) => BinaryPrimitives.ReadUInt32BigEndian(s[p..]);
    public static int I32(ReadOnlySpan<byte> s, int p) => BinaryPrimitives.ReadInt32BigEndian(s[p..]);
}

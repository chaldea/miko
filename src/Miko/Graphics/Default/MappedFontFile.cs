using System.Buffers;
using System.IO.MemoryMappedFiles;

namespace Miko.Graphics.Default;

// System fonts are immutable and cached for the lifetime of RasterFontManager.Default.
// Keep the mapping in the ReadOnlyMemory owner so CFF slices share the same view.
internal sealed unsafe class MappedFontFile : MemoryManager<byte>
{
    private readonly MemoryMappedViewAccessor view;
    private readonly int length;
    private byte* start;

    internal MappedFontFile(FileStream stream)
    {
        length = checked((int)stream.Length);
        using var file = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.Read,
            HandleInheritability.None, leaveOpen: true);
        view = file.CreateViewAccessor(0, length, MemoryMappedFileAccess.Read);
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref start);
        start += view.PointerOffset;
    }

    internal ReadOnlyMemory<byte> Bytes => CreateMemory(length);

    public override Span<byte> GetSpan()
    {
        ObjectDisposedException.ThrowIf(start == null, this);
        return new(start, length);
    }

    public override MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();
    public override void Unpin() { }

    protected override void Dispose(bool disposing)
    {
        if (start == null) return;
        start = null;
        view.SafeMemoryMappedViewHandle.ReleasePointer();
        view.Dispose();
    }
}

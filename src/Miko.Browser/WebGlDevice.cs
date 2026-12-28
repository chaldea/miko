using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using Miko.Graphics;
using Miko.Graphics.Default;

namespace Miko.Browser;

/// <summary>Browser binding for the built-in renderer's texture and batch operations.</summary>
internal sealed partial class WebGlDevice : GpuDevice
{
    private const string Module = "miko-webgl";

    public WebGlDevice() => Setup(GpuShader.GlVertex(es: true), GpuShader.GlFragment(es: true));

    public override GraphicsBackend Backend => GraphicsBackend.OpenGl;

    protected override GpuTexture Allocate(int width, int height, bool renderable, bool alpha)
    {
        var id = CreateTexture(width, height, renderable, alpha);
        return new(id, width, height, renderable ? id : 0);
    }

    protected override void Update(GpuTexture texture, int x, int y, int width, int height, Array data, bool alpha)
    {
        var bytes = alpha ? ((byte[])data).AsSpan() : MemoryMarshal.AsBytes(((uint[])data).AsSpan());
        Upload((int)texture.Handle, x, y, width, height, bytes[..checked(width * height * (alpha ? 1 : 4))]);
    }

    protected override void Delete(GpuTexture texture) => DeleteTexture((int)texture.Handle);

    protected override void Submit(GpuBatch batch, GpuVertex[] data, int count)
    {
        if (batch.Rows != null) SetColorMatrix(batch.Rows);
        Draw((int)batch.Target.Handle, (int)batch.Source.Handle, (int)batch.Mask.Handle, (int)batch.Chroma.Handle,
            batch.Replace, batch.Nearest, MemoryMarshal.AsBytes(data.AsSpan(0, count)));
    }

    protected override void Download(GpuTexture texture, uint[] destination)
        => ReadPixels((int)texture.Handle, MemoryMarshal.AsBytes(destination.AsSpan()));

    // WebGL submits commands in order. Only the outermost surface presents to the canvas.
    protected override void Commit() { }

    [JSImport("setup", Module)]
    private static partial void Setup(string vertex, string fragment);

    [JSImport("createTexture", Module)]
    private static partial int CreateTexture(int width, int height, bool renderable, bool alpha);

    [JSImport("upload", Module)]
    private static partial void Upload(int id, int x, int y, int width, int height,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> pixels);

    [JSImport("deleteTexture", Module)]
    private static partial void DeleteTexture(int id);

    [JSImport("setColorMatrix", Module)]
    private static partial void SetColorMatrix([JSMarshalAs<JSType.MemoryView>] Span<float> rows);

    [JSImport("draw", Module)]
    private static partial void Draw(int target, int source, int mask, int chroma, bool replace, bool nearest,
        [JSMarshalAs<JSType.MemoryView>] Span<byte> vertices);

    [JSImport("readPixels", Module)]
    private static partial void ReadPixels(int id, [JSMarshalAs<JSType.MemoryView>] Span<byte> pixels);

    [JSImport("present", Module)]
    internal static partial void Present(int id);
}

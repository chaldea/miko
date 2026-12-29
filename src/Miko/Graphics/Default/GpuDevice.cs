using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Miko.Platform.Video;
using Miko.Rendering;

namespace Miko.Graphics.Default;

// Platform implementations own the graphics API and command queue. Coordinates
// here are top-left device pixels and colours are premultiplied, as on RasterCanvas.
internal readonly record struct GpuTexture(nint Handle, int Width, int Height, nint Target = 0);
internal enum GpuMode { Solid, Image, Glyph, Rounded, Tint, Nv601, Nv709, Blur, Gradient, Radial, External, Matrix, Overlay, Downsample, DownsampleTint }
internal readonly record struct GpuBatch(GpuTexture Target, GpuTexture Source, GpuTexture Mask,
    GpuTexture Chroma, bool External, bool Replace, bool Nearest, float[]? Rows);
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuVertex(Vector4 PositionUv, Vector4 Color, Vector4 Clip, Vector4 Parameters, Vector4 MaskUv, Vector4 Extent);

internal abstract class GpuDevice : GraphicsDevice, INv12Composer
{
    protected abstract GpuTexture Allocate(int width, int height, bool renderable, bool alpha);
    // Copy the requested region before returning. The caller may reuse the staging array.
    protected abstract void Update(GpuTexture texture, int x, int y, int width, int height, Array data, bool alpha);
    protected abstract void Delete(GpuTexture texture);
    protected abstract void Submit(GpuBatch batch, GpuVertex[] data, int count);
    protected abstract void Download(GpuTexture texture, uint[] destination);
    protected abstract void Commit();

    private readonly List<GpuTexture> free = [];
    private readonly HashSet<GpuTexture> rented = [];
    private readonly record struct Entry(GpuTexture Texture, long Bytes, long Frame);
    // Bitmaps and coverage arrays use reference equality. Immutable shadow
    // keys use value equality so a recreated layout can reuse a blurred layer.
    private readonly Dictionary<object, Entry> images = [];
    private readonly Dictionary<RasterCanvas.SvgMaskKey, RasterCanvas.SvgTile> svgMasks = [];
    private int svgMaskBytes;
    private long frame;
    private readonly Dictionary<byte[], (int X, int Y)> glyphs = [];
    private GpuTexture atlas;
    private int penX, penY, rowHeight;
    private const int AtlasSize = 1024;
    private long bytes;
    private GpuBatch batch;
    private readonly GpuVertex[] vertices = new GpuVertex[6 * 512];
    private int count;
    protected bool Closed { get; private set; }

    public override long ResourceCacheLimit { get; set; } = DefaultResourceCacheLimit;
    public override GpuResourceCacheUsage ResourceUsage => new(images.Count + free.Count + (atlas.Handle == 0 ? 0 : 1), bytes);
    public override RenderSurface? CreateSurface(int width, int height, bool subpixelText = false)
        => width > 0 && height > 0 ? new GpuSurface(this, width, height) : null;

    internal TextureLayer Rent(int width, int height)
    {
        ObjectDisposedException.ThrowIf(Closed, this);
        for (int i = free.Count - 1; i >= 0; --i)
        {
            var t = free[i];
            if (t.Width != width || t.Height != height) continue;
            bytes -= 4L * width * height;
            free.RemoveAt(i);
            rented.Add(t);
            return new(this, t);
        }
        var created = Allocate(width, height, true, false);
        rented.Add(created);
        return new(this, created);
    }

    internal void Recycle(GpuTexture t)
    {
        if (Closed || !rented.Remove(t)) return;
        long size = 4L * t.Width * t.Height;
        if (free.Count < 8 && size + bytes <= ResourceCacheLimit)
        {
            bytes += size;
            free.Add(t);
        }
        else { Drain(); Delete(t); }
    }

    internal GpuTexture Cache(object key, int width, int height, Array pixels, bool alpha = false)
    {
        if (Cached(key, out var t)) return t;
        long size = (long)width * height * (alpha ? 1 : 4);
        t = Allocate(width, height, false, alpha);
        try { Update(t, 0, 0, width, height, pixels, alpha); }
        catch { Delete(t); throw; }
        images.Add(key, new(t, size, frame));
        bytes += size;
        return t;
    }

    internal void KeepLayer(object key, GpuTexture texture)
    {
        if (!rented.Remove(texture)) throw new InvalidOperationException("Layer is not leased by this device.");
        long size = 4L * texture.Width * texture.Height;
        images.Add(key, new(texture, size, frame));
        bytes += size;
    }

    internal bool Cached(object key, out GpuTexture t)
    {
        if (!images.TryGetValue(key, out var entry)) { t = default; return false; }
        if (entry.Frame != frame) images[key] = entry with { Frame = frame };
        t = entry.Texture;
        return true;
    }

    internal bool TryGetSvgMask(RasterCanvas.SvgMaskKey key, out RasterCanvas.SvgTile tile)
        => svgMasks.TryGetValue(key, out tile);

    internal void CacheSvgMask(RasterCanvas.SvgMaskKey key, RasterCanvas.SvgTile tile)
    {
        if (svgMasks.Count >= 256 || svgMaskBytes + tile.Coverage.Length > 2 * 1024 * 1024)
        {
            svgMasks.Clear();
            svgMaskBytes = 0;
        }
        svgMasks.Add(key, tile);
        svgMaskBytes += tile.Coverage.Length;
    }

    internal GpuTexture Gradient(RasterShader shader)
        => Cached(shader, out var ramp) ? ramp : Cache(shader, 256, 1, shader.Ramp());

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal GpuTexture Glyph(byte[] data, int w, int h, out Matrix3x2 uv)
    {
        uv = Matrix3x2.Identity;
        if (w > AtlasSize || h > AtlasSize) return Cache(data, w, h, data, true);
        if (!glyphs.TryGetValue(data, out var p))
        {
            if (penX + w > AtlasSize) { penX = 0; penY += rowHeight; rowHeight = 0; }
            if (penY + h > AtlasSize) DropAtlas();
            if (atlas.Handle == 0)
            {
                atlas = Allocate(AtlasSize, AtlasSize, false, true);
                bytes += AtlasSize * AtlasSize;
            }
            Update(atlas, penX, penY, w, h, data, true);
            glyphs[data] = p = (penX, penY);
            penX += w;
            rowHeight = Math.Max(rowHeight, h);
        }
        uv = new Matrix3x2(w, 0, 0, h, p.X, p.Y) * Matrix3x2.CreateScale(1f / AtlasSize);
        return atlas;
    }

    private void DropAtlas()
    {
        if (atlas.Handle == 0) return;
        Drain();
        Delete(atlas);
        atlas = default;
        bytes -= AtlasSize * AtlasSize;
        penX = penY = rowHeight = 0;
        glyphs.Clear();
    }

    internal static Matrix3x2 Rect(RasterRect r) => new(r.Width, 0, 0, r.Height, r.Left, r.Top);
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal void Quad(GpuTexture target, Matrix3x2 transform, RasterRect clip, uint color, GpuMode mode,
        GpuTexture source = default, Matrix3x2 uv = default, GpuTexture mask = default, Vector2 maskOrigin = default,
        bool replace = false, bool nearest = false, Vector2 param = default, GpuTexture chroma = default, Vector2 extent = default, float[]? rows = null)
    {
        if (clip.Width <= 0 || clip.Height <= 0) return;
        var next = new GpuBatch(target, source, mask, chroma, mode == GpuMode.External, replace, nearest, rows);
        if (count != 0 && (next != batch || count == vertices.Length)) Drain();
        batch = next;
        var tint = new Vector4(color & 255, color >> 8 & 255, color >> 16 & 255, color >> 24) / 255;
        var bounds = new Vector4(clip.Left, clip.Top, clip.Right, clip.Bottom);
        var args = new Vector4((int)mode, param.X, param.Y, mask.Handle != 0 ? 1 : 0);
        for (int i = 0; i < 4; i++)
        {
            var unit = new Vector2(i & 1, i >> 1);
            var point = Vector2.Transform(unit, transform);
            var tex = Vector2.Transform(unit, uv);
            var m = mask.Handle == 0 ? default : (point - maskOrigin) / new Vector2(mask.Width, mask.Height);
            // Keep UV lanes independent of the position. The .NET 11 Wasm trace compiler
            // can splat X into Z/W when inlining the four-float Vector4 constructor here.
            var positionUv = new Vector4
            {
                X = 2 * point.X / target.Width - 1, Y = 2 * point.Y / target.Height - 1,
                Z = tex.X, W = tex.Y
            };
            vertices[count + (i == 3 ? 5 : i)] = new(positionUv, tint, bounds, args, new(m, point.X, point.Y), new(extent, 0, 0));
        }
        vertices[count + 3] = vertices[count + 2];
        vertices[count + 4] = vertices[count + 1];
        count += 6;
    }

    internal void Copy(GpuTexture target, GpuTexture source, Matrix3x2 uv, GpuMode mode = GpuMode.Image,
        Vector2 param = default, GpuTexture chroma = default)
        => Quad(target, Matrix3x2.CreateScale(target.Width, target.Height), new(0, 0, target.Width, target.Height),
            uint.MaxValue, mode, source, uv, replace: true, param: param, chroma: chroma);

    public Image? Compose(Image y, Image uv, int width, int height, VideoColorSpace colorSpace)
    {
        GpuTexture Plane(Image image)
        {
            if (image is TextureImage native && native.Owner == this) return native.Texture;
            if (image is DefaultImage raster && raster.ToSKImage()?.Bitmap is { } b)
                return Cache(b, b.Width, b.Height, b.Pixels);
            return default;
        }
        if (width <= 0 || height <= 0 || width > y.Width || height > y.Height) return null;
        var luma = Plane(y);
        var chroma = Plane(uv);
        if (luma.Handle == 0 || chroma.Handle == 0) return null;
        var result = Rent(width, height);
        Copy(result.Texture, luma, Matrix3x2.Identity,
            colorSpace == VideoColorSpace.Bt601 ? GpuMode.Nv601 : GpuMode.Nv709, chroma: chroma);
        // Both planes can be released as soon as Compose returns.
        Drain();
        return result;
    }

    internal void Drain()
    {
        if (count == 0) return;
        int n = count;
        count = 0;
        Submit(batch, vertices, n);
    }

    internal void SubmitCommands()
    {
        Drain();
        Commit();
        // Drop stale masks and video frames without evicting every visible image.
        // Only retire textures after the last pending batch has been encoded.
        bool overBudget = bytes > ResourceCacheLimit || images.Count >= 1024;
        foreach (var (key, entry) in images)
        {
            if (frame - entry.Frame < (overBudget ? 1 : 2)) continue;
            images.Remove(key);
            bytes -= entry.Bytes;
            Delete(entry.Texture);
        }
        frame++;
        if (bytes > ResourceCacheLimit || images.Count >= 1024) PurgeUnlockedResources();
    }
    public override void Flush() => SubmitCommands();
    internal RasterBitmap Read(GpuTexture texture)
    {
        SubmitCommands();
        var bitmap = new RasterBitmap(texture.Width, texture.Height);
        Download(texture, bitmap.Pixels);
        return bitmap;
    }

    public override void PurgeUnlockedResources()
    {
        Drain();
        foreach (var entry in images.Values) Delete(entry.Texture);
        images.Clear();
        svgMasks.Clear();
        svgMaskBytes = 0;
        foreach (var t in free) Delete(t);
        free.Clear();
        bytes = atlas.Handle == 0 ? 0 : AtlasSize * AtlasSize;
    }

    public override void PurgeAllResources() { PurgeUnlockedResources(); DropAtlas(); base.PurgeAllResources(); }
    public override void Abandon()
    {
        Closed = true;
        count = 0;
        images.Clear();
        svgMasks.Clear();
        svgMaskBytes = 0;
        free.Clear();
        rented.Clear();
        glyphs.Clear();
        atlas = default;
        bytes = 0;
    }
    public override void Dispose()
    {
        if (Closed) return;
        SubmitCommands();
        PurgeAllResources();
        foreach (var t in rented) Delete(t);
        rented.Clear();
        Closed = true;
    }
}

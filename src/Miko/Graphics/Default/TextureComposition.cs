using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using Miko.Common;

namespace Miko.Graphics.Default;

internal class TextureImage(GpuDevice owner, GpuTexture texture) : Image
{
    internal GpuDevice Owner => owner;
    internal GpuTexture Texture => texture;
    internal virtual Matrix3x2 Uv => Matrix3x2.Identity;
    internal virtual GpuMode Mode => GpuMode.Image;
    public sealed override int Width => texture.Width;
    public sealed override int Height => texture.Height;
    public sealed override bool IsVector => false;
    public override bool ReadPixels(Span<byte> destination, ImagePixelFormat format, int rowBytes = 0)
    {
        if (texture.Target == 0 || format is not (ImagePixelFormat.Rgba8888 or ImagePixelFormat.Bgra8888)) return false;
        if (rowBytes == 0) rowBytes = checked(Width * 4);
        if (rowBytes < Width * 4 || destination.Length < (Height - 1L) * rowBytes + Width * 4) return false;
        owner.Read(texture).Read(destination, format == ImagePixelFormat.Bgra8888, rowBytes);
        return true;
    }
    public override void Dispose() { }
}

internal sealed class TextureLayer(GpuDevice device, GpuTexture target) : TextureImage(device, target)
{
    private bool disposed;
    public override void Dispose()
    {
        if (!disposed) Owner.Recycle(Texture);
        disposed = true;
    }
}

// A GPU surface has no window-sized managed pixel array. Only explicit read or
// export requests synchronize with the GPU. Snapshot stays on the device.
internal sealed class GpuSurface(GpuDevice device, int width, int height) : RenderSurface
{
    private readonly DefaultDrawingContext context = new(new RasterCanvas(device, width, height));
    private bool disposed;
    internal GpuTexture Texture
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return context.Canvas.CurrentTexture;
        }
    }
    public override int Width => width;
    public override int Height => height;
    public override IDrawingContext Context => context;
    public override void Flush()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        device.SubmitCommands();
    }
    public override Image Snapshot()
    {
        var source = Texture;
        var snapshot = device.Rent(width, height);
        device.Copy(snapshot.Texture, source, Matrix3x2.Identity);
        return snapshot;
    }
    public override byte[] EncodePng() => device.Read(Texture).EncodePng();
    public override void ReadRgba8888(byte[] pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (pixels.Length < checked(width * height * 4)) throw new ArgumentException("Insufficient buffer.", nameof(pixels));
        device.Read(Texture).Read(pixels);
    }
    public override Color GetPixel(int x, int y)
    {
        if ((uint)x >= width || (uint)y >= height) throw new ArgumentOutOfRangeException(nameof(x));
        var c = device.Read(Texture).GetPixel(x, y);
        return new(c.Red, c.Green, c.Blue, c.Alpha);
    }
    public override void Dispose()
    {
        if (disposed) return;
        disposed = true;
        context.Dispose();
        context.Canvas.Dispose();
    }
}

internal sealed partial class RasterCanvas
{
    private readonly GpuDevice? gpu;
    internal bool Accelerated => gpu != null;

    // Move the entire scroll subtree as one unit in device pixels. This keeps
    // glyphs, rounded clips and blurred shadows on the same sampling grid.
    // Leave the layout offset, zoom and arbitrary canvas transforms untouched.
    internal void TranslateScroll(float x, float y)
    {
        if (!AxisAligned) { Translate(x, y); return; }
        var matrix = state.Matrix.Value;
        matrix.M31 += MathF.Round(x * matrix.M11);
        matrix.M32 += MathF.Round(y * matrix.M22);
        state.Matrix = new(matrix);
    }

    internal RasterCanvas(GpuDevice device, int width, int height)
    {
        gpu = device;
        rootBuffer = new Buffer { Width = width, Height = height };
        state = new(rootBuffer, RasterMatrix.Identity, new(0, 0, width, height), null);
    }

    internal GpuTexture CurrentTexture
    {
        get
        {
            var b = state.Buffer;
            if (b.Layer == null)
            {
                b.Layer = gpu!.Rent(b.Width, b.Height);
                var bounds = new RasterRect(0, 0, b.Width, b.Height);
                gpu.Quad(b.Layer.Texture, GpuDevice.Rect(bounds), bounds, b.Solid, GpuMode.Solid, replace: true);
            }
            return b.Layer.Texture;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void DrawGpu(Matrix3x2 matrix, RasterRect clip, uint color, GpuMode mode, GpuTexture source = default,
        Matrix3x2 uv = default, bool replace = false, bool nearest = false, Vector2 param = default, Vector2 extent = default, float[]? rows = null)
    {
        var b = state.Buffer;
        if (clip.Width <= 0 || clip.Height <= 0) return;
        var local = RasterRect.Create(clip.Left - b.X, clip.Top - b.Y, clip.Width, clip.Height);
        var target = CurrentTexture;
        GpuTexture mask = default;
        Vector2 origin = default;
        if (state.Mask is { } m)
        {
            bool simple = m.Previous == null && !m.Invert;
            var bounds = m.Invert ? clip
                : RasterRect.Create(m.X, m.Y, m.Width, m.Height);
            int x = (int)bounds.Left, y = (int)bounds.Top;
            int w = (int)bounds.Width, h = (int)bounds.Height;
            // Difference clips cover the outside. Only materialize the drawing
            // bounds, which can be much smaller than the window.
            object key = simple ? (object?)m.Rows ?? m.Coverage : m.Invert ? (m, clip) : m;
            if (!gpu!.Cached(key, out mask))
                mask = UploadMask(key, m, x, y, w, h);
            origin = new(x - b.X, y - b.Y);
        }
        matrix *= Matrix3x2.CreateTranslation(-b.X, -b.Y);
        gpu!.Quad(target, matrix, local, color, mode, source, uv, mask, origin, replace && mask.Handle == 0, nearest, param, extent: extent, rows: rows);
    }

    private GpuTexture UploadMask(object key, Mask mask, int x, int y, int width, int height)
    {
        bool simple = mask.Previous == null && !mask.Invert;
        if (simple && mask.Rows == null)
            return gpu!.Cache(key, width, height, mask.Coverage, true);

        // GL and Metal copy the bytes synchronously. Only the immutable key and
        // texture survive the upload, never the pooled staging array.
        byte[] data = ArrayPool<byte>.Shared.Rent(checked(width * height));
        try
        {
            for (int j = 0; j < height; j++)
            {
                var row = data.AsSpan(j * width, width);
                if (simple && mask.Rows is { } rows)
                    rows[j].WriteCoverage(row);
                else
                    for (int i = 0; i < width; i++) row[i] = (byte)mask.At(x + i, y + j);
            }
            return gpu!.Cache(key, width, height, data, true);
        }
        finally { ArrayPool<byte>.Shared.Return(data); }
    }

    internal void DrawTexture(TextureImage image, RasterRect dst, ImageSampling sampling, RasterColor? tint)
    {
        if (!(dst.Width > 0 && dst.Height > 0) || !state.Matrix.TryInvert(out _)) return;
        bool nearest = sampling == ImageSampling.Nearest;
        if (gpu != image.Owner)
        {
            // Exporting a snapshot to a software canvas is an explicit CPU draw.
            // Never download borrowed decoder textures.
            if (gpu != null || image.Texture.Target == 0) return;
            using var raster = new RasterImage(image.Owner.Read(image.Texture));
            using var paint = tint is { } color ? new RasterPaint
            {
                ColorFilter = RasterColorFilter.CreateBlendMode(color, RasterBlendMode.SrcIn)
            } : null;
            var options = sampling == ImageSampling.Cubic
                ? new RasterSamplingOptions(RasterCubicResampler.Mitchell)
                : new RasterSamplingOptions(nearest ? RasterFilterMode.Nearest : RasterFilterMode.Linear);
            DrawImage(raster, dst, options, paint);
            return;
        }
        var matrix = GpuDevice.Rect(dst) * state.Matrix.Value;
        var bounds = state.Matrix.MapRect(dst);
        var clip = Outset(bounds, 0).Intersect(state.Clip);
        var mode = tint != null && image.Mode == GpuMode.Image ? GpuMode.Tint : image.Mode;
        DrawSampledTexture(matrix, bounds, clip, tint?.Packed ?? uint.MaxValue, mode, image.Texture,
            image.Uv, nearest, sampling == ImageSampling.Cubic);
    }

    private void CompositeTexture(TextureImage image, Matrix3x2 matrix, RasterRect clip, byte alpha, bool replace = false)
        => DrawGpu(matrix, clip, 0x01010101u * alpha, image.Mode, image.Texture, image.Uv, replace);

    private void DrawGpuImage(RasterImage image, RasterRect src, RasterRect dst, RasterSamplingOptions options, RasterPaint? paint)
    {
        var bounds = state.Matrix.MapRect(dst);
        var clip = Outset(bounds, 0).Intersect(state.Clip);
        if (clip.Width <= 0 || clip.Height <= 0) return;
        var bitmap = image.Bitmap.DecodeForDisplay(bounds.Width, bounds.Height);
        var source = gpu!.Cache(bitmap, bitmap.Width, bitmap.Height, bitmap.Pixels);
        var uv = src == new RasterRect(0, 0, image.Width, image.Height)
            ? Matrix3x2.Identity
            : GpuDevice.Rect(src) * Matrix3x2.CreateScale(1f / image.Width, 1f / image.Height);
        var mode = FilterMode(paint?.ColorFilter, out var tint, out var rows);
        DrawSampledTexture(GpuDevice.Rect(dst) * state.Matrix.Value, bounds, clip, tint, mode, source, uv,
            options.Filter == RasterFilterMode.Nearest, options.Prefilter, rows);
    }

    private void DrawSampledTexture(Matrix3x2 matrix, RasterRect bounds, RasterRect clip, uint tint, GpuMode mode,
        GpuTexture source, Matrix3x2 uv, bool nearest, bool prefilter, float[]? rows = null)
    {
        if (prefilter && mode is (GpuMode.Image or GpuMode.Tint) && uv == Matrix3x2.Identity &&
            TryGetFootprint(source.Width, source.Height, bounds, out var footprint))
        {
            DrawGpu(matrix, clip, tint, mode == GpuMode.Tint ? GpuMode.DownsampleTint : GpuMode.Downsample,
                source, uv, nearest: true, param: footprint, extent: new(source.Width, source.Height));
            return;
        }
        DrawGpu(matrix, clip, tint, mode, source, uv, nearest: nearest, rows: rows);
    }

    private static GpuMode FilterMode(RasterColorFilter? filter, out uint tint, out float[]? rows)
    {
        tint = uint.MaxValue;
        rows = null;
        if (filter == null) return GpuMode.Image;
        if (filter.Matrix is not { } matrix)
        {
            tint = filter.Color.Packed;
            return filter.Mode == RasterBlendMode.SrcIn ? GpuMode.Tint : GpuMode.Overlay;
        }
        rows = new float[20];
        for (int i = 0; i < 4; ++i)
        {
            Array.Copy(matrix, i * 5, rows, i * 4, 4);
            rows[16 + i] = matrix[i * 5 + 4];
        }
        return GpuMode.Matrix;
    }

    // Irregular paths reuse the scan converter for edge coverage only. Their
    // colour, gradients, clip and destination blend stay in the GPU pass.
    private void DrawGpuPath(RasterPath path, RasterPaint paint)
    {
        path.GetTightBounds(out var local);
        var r = Outset(state.Matrix.MapRect(local), 0).Intersect(state.Clip);
        if (r.Width <= 0 || r.Height <= 0 || !state.Matrix.TryInvert(out var inverse)) return;
        int w = (int)r.Width, h = (int)r.Height;
        var old = state;
        var mask = new Mask(new byte[checked(w * h)], (int)r.Left, (int)r.Top, w, h, false, state.Mask);
        Scan(path, paint, mask);
        state.Mask = mask;
        state.Clip = r;
        try
        {
            if (paint.Shader is { } shader)
            {
                var ramp = gpu!.Gradient(shader);
                DrawGpu(GpuDevice.Rect(r), r, 0x01010101u * paint.Color.Alpha,
                    shader.Radial ? GpuMode.Radial : GpuMode.Gradient, ramp,
                    GpuDevice.Rect(r) * inverse.Value * shader.Coordinates, param: new(shader.Tile, 0));
            }
            else DrawGpu(GpuDevice.Rect(r), r, paint.Color.Packed, GpuMode.Solid);
        }
        finally { state = old; }
    }

    // GpuShader samples eight intervals out to 3 sigma. Rasterize a large
    // blur directly at a resolution where adjacent taps are at most one
    // texel apart. The final bilinear draw applies the full-resolution clip
    // (including the sharp cutout of a box shadow) and the original opacity.
    private const float MaxMaskSigma = 8f / 3;
    private void DrawGpuBlurredMask(RasterPath path, RasterPaint paint, RasterRect bounds, float sigma)
    {
        float scale = MaxMaskSigma / sigma;
        int width = Math.Max(1, (int)(bounds.Width * scale));
        int height = Math.Max(1, (int)(bounds.Height * scale));
        float sx = width / bounds.Width, sy = height / bounds.Height;
        using var mask = new RasterCanvas(gpu!, width, height);
        mask.Scale(sx, sy);
        mask.Translate(-bounds.Left, -bounds.Top);
        mask.Concat(state.Matrix);
        mask.DrawGpuPath(path, new() { Color = RasterColors.White, IsAntialias = paint.IsAntialias, EvenOdd = paint.EvenOdd });
        if (mask.rootBuffer.Layer == null) return;
        mask.FilterLayer(mask.rootBuffer, RasterImageFilter.CreateBlur(sigma * sx, sigma * sy));
        DrawGpu(GpuDevice.Rect(bounds), bounds, paint.Color.Packed, GpuMode.Tint, mask.CurrentTexture, Matrix3x2.Identity);
    }

    private void CopyBackdrop(Buffer layer, RasterRect bounds, RasterImageFilter? filter)
    {
        var parent = CurrentTexture;
        layer.Layer = gpu!.Rent(layer.Width, layer.Height);
        var uv = GpuDevice.Rect(bounds) * Matrix3x2.CreateTranslation(-state.Buffer.X, -state.Buffer.Y)
            * Matrix3x2.CreateScale(1f / parent.Width, 1f / parent.Height);
        gpu.Copy(layer.Layer.Texture, parent, uv);
        if (filter != null) FilterLayer(layer, filter);
    }

    private void FilterLayer(Buffer b, RasterImageFilter f)
    {
        if (f.Input != null) FilterLayer(b, f.Input);
        var layer = b.Layer!;
        using var tmp = gpu!.Rent(b.Width, b.Height);
        if (f.Zoom > 1)
        {
            gpu.Copy(tmp.Texture, layer.Texture, Matrix3x2.CreateScale(1f / f.Zoom, new Vector2(.5f)));
            gpu.Copy(layer.Texture, tmp.Texture, Matrix3x2.Identity);
        }
        else if (f.Filter != null)
        {
            var mode = FilterMode(f.Filter, out var tint, out var rows);
            var r = new RasterRect(0, 0, b.Width, b.Height);
            gpu.Quad(tmp.Texture, GpuDevice.Rect(r), r, tint, mode, layer.Texture,
                Matrix3x2.Identity, replace: true, rows: rows);
            gpu.Copy(layer.Texture, tmp.Texture, Matrix3x2.Identity);
        }
        else if (f.Shadow is { } shadow)
        {
            using var blurred = gpu.Rent(b.Width, b.Height);
            gpu.Copy(tmp.Texture, layer.Texture, Matrix3x2.Identity, GpuMode.Blur, new(f.X / b.Width, 0));
            gpu.Copy(blurred.Texture, tmp.Texture, Matrix3x2.Identity, GpuMode.Blur, new(0, f.Y / b.Height));
            var r = new RasterRect(0, 0, b.Width, b.Height);
            gpu.Quad(tmp.Texture, GpuDevice.Rect(r), r, 0, GpuMode.Solid, replace: true);
            gpu.Quad(tmp.Texture, GpuDevice.Rect(r) * Matrix3x2.CreateTranslation(f.Dx, f.Dy),
                r, shadow.Packed, GpuMode.Tint, blurred.Texture, Matrix3x2.Identity);
            gpu.Quad(tmp.Texture, GpuDevice.Rect(r), r, uint.MaxValue, GpuMode.Image, layer.Texture, Matrix3x2.Identity);
            gpu.Copy(layer.Texture, tmp.Texture, Matrix3x2.Identity);
        }
        else
        {
            gpu.Copy(tmp.Texture, layer.Texture, Matrix3x2.Identity, GpuMode.Blur, new(f.X / b.Width, 0));
            gpu.Copy(layer.Texture, tmp.Texture, Matrix3x2.Identity, GpuMode.Blur, new(0, f.Y / b.Height));
        }
    }
}

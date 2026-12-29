using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Miko.Graphics.Default;

internal sealed partial class RasterCanvas : IDisposable
{
    // A solid layer needs no storage until a second draw needs the previous pixels.
    // All saves of a layer share this object, including saves made before the first draw.
    private sealed class Buffer
    {
        public int Width, Height, X, Y;
        public uint Solid;
        public TextureLayer? Layer;
        public uint[]? Pixels;
        public uint[] Data => Pixels ?? Materialize();

        private uint[] Materialize()
        {
            int size = checked(Width * Height);
            Pixels = ArrayPool<uint>.Shared.Rent(size);
            Pixels.AsSpan(0, size).Fill(Solid);
            return Pixels;
        }

        public int Index(int x, int y) => (y - Y) * Width + x - X;
    }

    private readonly Stack<Buffer> spareLayers = new();
    private record struct State(Buffer Buffer, RasterMatrix Matrix, RasterRect Clip, Mask? Mask);
    private struct Frame
    {
        public State Previous;
        public bool Layer, Replace;
        public byte Alpha;
    }
    private sealed record Mask(byte[] Coverage, int X, int Y, int Width, int Height, bool Invert, Mask? Previous, ClipRow[]? Rows = null)
    {
        public bool Covers(int x, int y, int width)
        {
            if (Invert || (uint)(y - Y) >= Height || x < X || x - X > Width - width)
                return false;
            if (Rows != null)
            {
                ref var bounds = ref Rows[y - Y];
                return x - X >= bounds.Start && x - X + width <= bounds.End && (Previous?.Covers(x, y, width) ?? true);
            }
            var row = Coverage.AsSpan((y - Y) * Width + x - X, width);
            return !row.ContainsAnyExcept((byte)255) && (Previous?.Covers(x, y, width) ?? true);
        }

        // Fractional card edges can leave a partially covered column on every
        // scanline. Only the common opaque interval of all clips can be copied.
        public bool TryInterior(int y, ref int left, ref int right)
        {
            if (Rows == null) return Covers(left, y, right - left);
            if (Invert || (uint)(y - Y) >= Height) return false;
            ref var row = ref Rows[y - Y];
            left = Math.Max(left, X + row.Start);
            right = Math.Min(right, X + row.End);
            return left < right && (Previous == null || Previous.TryInterior(y, ref left, ref right));
        }

        public uint At(int x, int y)
        {
            uint a = 0;
            if ((uint)(x - X) < Width && (uint)(y - Y) < Height)
                a = Rows != null ? Rows[y - Y].At(x - X) : Coverage[(y - Y) * Width + x - X];
            if (Invert) a = 255 - a;
            return Previous == null ? a : a * Previous.At(x, y) / 255;
        }
    }
    private Frame[] stack = [];
    private int depth;
    private State state;
    private readonly Buffer rootBuffer;
    public RasterCanvas(RasterBitmap bitmap)
    {
        rootBuffer = new Buffer { Pixels = bitmap.Pixels, Width = bitmap.Width, Height = bitmap.Height };
        state = new(rootBuffer, RasterMatrix.Identity, new(0, 0, bitmap.Width, bitmap.Height), null);
    }
    internal bool IsFullSurface => state.Buffer == rootBuffer && state.Mask == null &&
        state.Clip == new RasterRect(0, 0, rootBuffer.Width, rootBuffer.Height);

    // Capture before the host clears the retained surface. Blend in device pixels,
    // without resampling or allocating a second full-screen opacity layer.
    internal sealed class PageFrame(RasterCanvas owner, RasterMatrix matrix, uint[]? pixels, TextureLayer? layer) : IDisposable
    {
        internal bool TryBlend(RasterCanvas canvas, float opacity, float offsetX = 0, float offsetY = 0)
        {
            if (owner != canvas || !canvas.IsFullSurface || canvas.TotalMatrix != matrix) return false;
            byte alpha = (byte)(Math.Clamp(opacity, 0f, 1f) * 255);
            if (layer != null)
            {
                var shift = Vector2.TransformNormal(new(offsetX, offsetY), matrix.Value);
                var transform = Matrix3x2.CreateScale(layer.Width, layer.Height) * Matrix3x2.CreateTranslation(shift);
                canvas.CompositeTexture(layer, transform, canvas.state.Clip, alpha);
            }
            else if (offsetX == 0 && offsetY == 0)
                Composite(pixels!, canvas.rootBuffer.Data, alpha, false);
            else return false;
            return true;
        }

        public void Dispose()
        {
            layer?.Dispose();
            layer = null;
        }
    }

    // Draw an isolated transparent page at its natural position. Keep the texture
    // leased until navigation finishes, without copying or sampling the window.
    internal PageFrame RenderPage(Action draw)
    {
        var page = new Buffer { Width = rootBuffer.Width, Height = rootBuffer.Height };
        int saved = Save();
        state.Buffer = page;
        try
        {
            draw();
            _ = CurrentTexture;
            var frame = new PageFrame(this, TotalMatrix, null, page.Layer);
            page.Layer = null;
            return frame;
        }
        finally
        {
            RestoreToCount(saved);
            page.Layer?.Dispose();
        }
    }

    internal PageFrame? CapturePage(RasterMatrix matrix)
    {
        if (!IsFullSurface) return null;
        if (gpu != null) _ = CurrentTexture;
        if (rootBuffer.Layer is { } layer)
        {
            rootBuffer.Layer = null;
            return new PageFrame(this, matrix, null, layer);
        }
        return new PageFrame(this, matrix, (uint[])rootBuffer.Data.Clone(), null);
    }

    public RasterMatrix TotalMatrix => state.Matrix;
    public RasterRect DeviceClipBounds => state.Clip;
    public RasterRect LocalClipBounds => state.Matrix.TryInvert(out var m) ? m.MapRect(state.Clip) : default;
    public void Concat(in RasterMatrix m) => state.Matrix = state.Matrix.PreConcat(m);
    public void Translate(float x, float y) => Concat(RasterMatrix.CreateTranslation(x, y));
    public void Scale(float x, float y) => Concat(RasterMatrix.CreateScale(x, y));
    public void Scale(float scale) => Scale(scale, scale);
    public void Skew(float x, float y) => Concat(RasterMatrix.CreateSkew(x, y));
    public void RotateDegrees(float angle) => Concat(RasterMatrix.CreateRotationDegrees(angle));
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public int Save()
    {
        // Avoid copying a frame containing managed references through Stack<T> on every clip.
        if (depth == stack.Length) Array.Resize(ref stack, Math.Max(4, depth * 2));
        ref var frame = ref stack[depth++];
        frame.Previous.Buffer = state.Buffer;
        frame.Previous.Mask = state.Mask;
        frame.Previous.Matrix = state.Matrix;
        frame.Previous.Clip = state.Clip;
        frame.Layer = false;
        return depth;
    }
    public int SaveLayer(RasterPaint paint) => BeginLayer(state.Clip, paint, false, null);
    public int SaveLayer(RasterRect bounds, RasterPaint paint) => BeginLayer(state.Matrix.MapRect(bounds), paint, false, null);
    public int SaveLayer(RasterCanvasSaveLayerRec layer) => BeginLayer(state.Matrix.MapRect(layer.Bounds), layer.Paint,
        layer.Flags == RasterCanvasSaveLayerRecFlags.InitializeWithPrevious || layer.Backdrop != null, layer.Backdrop);

    private int BeginLayer(RasterRect bounds, RasterPaint paint, bool copy, RasterImageFilter? filter)
    {
        var r = state.Clip.Intersect(bounds.Round());
        if (!(r.Width > 0 && r.Height > 0)) { int count = Save(); state.Clip = default; return count; }
        int w = (int)r.Width, h = (int)r.Height, x = (int)r.Left, y = (int)r.Top;
        if (!spareLayers.TryPop(out var layer)) layer = new Buffer();
        layer.Width = w;
        layer.Height = h;
        layer.X = x;
        layer.Y = y;
        layer.Solid = 0;
        if (copy && gpu != null) CopyBackdrop(layer, r, filter);
        else if (copy)
        {
            var pixels = layer.Pixels = ArrayPool<uint>.Shared.Rent(checked(w * h));
            for (int j = 0; j < h; j++)
                state.Buffer.Data.AsSpan(state.Buffer.Index(x, y + j), w).CopyTo(pixels.AsSpan(j * w));
            if (filter != null) ApplyFilter(pixels, w, h, filter);
        }
        Save();
        ref var frame = ref stack[depth - 1];
        frame.Layer = true;
        frame.Alpha = paint.Color.Alpha;
        frame.Replace = paint.BlendMode == RasterBlendMode.Src;
        state = new(layer, state.Matrix, r, null);
        return depth;
    }
    public void RestoreToCount(int count)
    {
        while (depth >= Math.Max(1, count)) Restore();
    }
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Restore()
    {
        if (depth == 0) return;
        ref var frame = ref stack[--depth];
        var buffer = state.Buffer;
        state.Buffer = frame.Previous.Buffer;
        state.Mask = frame.Previous.Mask;
        state.Matrix = frame.Previous.Matrix;
        state.Clip = frame.Previous.Clip;
        frame.Previous.Buffer = null!;
        frame.Previous.Mask = null;
        if (!frame.Layer) return;
        RestoreLayer(buffer, frame.Alpha, frame.Replace);
    }

    private void RestoreLayer(Buffer buffer, byte alpha, bool replace)
    {
        var r = RasterRect.Create(buffer.X, buffer.Y, buffer.Width, buffer.Height);
        if (buffer.Layer != null)
        {
            using var layer = buffer.Layer;
            buffer.Layer = null;
            CompositeTexture(layer, GpuDevice.Rect(r), r, alpha, replace);
            if (buffer.Pixels != null) ArrayPool<uint>.Shared.Return(buffer.Pixels);
            buffer.Pixels = null;
            spareLayers.Push(buffer);
            return;
        }
        if (buffer.Pixels == null)
        {
            uint color = RasterColor.Scale(buffer.Solid, alpha);
            if (replace || color != 0) Fill(r, color, replace);
            spareLayers.Push(buffer);
            return;
        }
        for (int y = buffer.Y; y < r.Bottom; y++)
        {
            int src = buffer.Index(buffer.X, y), dst = state.Buffer.Index(buffer.X, y);
            if (state.Mask == null)
            {
                Composite(buffer.Data.AsSpan(src, buffer.Width), state.Buffer.Data.AsSpan(dst, buffer.Width), alpha, replace);
                continue;
            }
            for (int x = buffer.X; x < r.Right; x++, src++, dst++)
            {
                uint pixel = buffer.Data[src];
                if (pixel == 0 && !replace) continue;
                Put(dst, x, y, RasterColor.Scale(pixel, alpha), replace);
            }
        }
        ArrayPool<uint>.Shared.Return(buffer.Pixels);
        buffer.Pixels = null;
        spareLayers.Push(buffer);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Put(int index, int x, int y, uint value, bool replace = false)
    {
        ref uint target = ref state.Buffer.Data[index];
        if (state.Mask != null)
        {
            uint a = state.Mask.At(x, y);
            if (a == 0) return;
            value = RasterColor.Scale(value, a);
            if (replace) { target = value + RasterColor.Scale(target, 255 - a); return; }
        }
        target = replace || value >= 0xff000000 ? value : RasterColor.Over(value, target);
    }
    private bool AxisAligned => state.Matrix.SkewX == 0 && state.Matrix.SkewY == 0;
    public void ClipRect(RasterRect r, RasterClipOperation op = default, bool antialias = false)
    {
        if (AxisAligned && op == RasterClipOperation.Intersect)
            state.Clip = state.Clip.Intersect(state.Matrix.MapRect(r).Round());
        else ClipPath(Rectangle(r), op, antialias);
    }
    private readonly record struct ClipKey(RasterRect Bounds, float X, float Y, float TL, float TR, float BR, float BL);
    private readonly Dictionary<ClipKey, ClipRow[]> roundedClips = [];
    private int clipBytes;

    // Cache coverage independent of previous clips and integer translation. Reattach the
    // previous mask on each use so nested clipping and partial damage stay local to this draw.
    internal bool TryClipRounded(RasterRect rect, float tl, float tr, float br, float bl)
    {
        if (!AxisAligned || state.Matrix.ScaleX <= 0 || state.Matrix.ScaleY <= 0) return false;
        var bounds = state.Matrix.MapRect(rect);
        var tile = Outset(bounds, 0);
        var visible = tile.Intersect(state.Clip);
        if (!(visible.Width > 0 && visible.Height > 0)) { state.Clip = default; return true; }
        if (tile.Width * tile.Height > 1024 * 1024 || tile.Height > 16384) return false;
        int x = (int)tile.Left, y = (int)tile.Top, width = (int)tile.Width, height = (int)tile.Height;
        var key = new ClipKey(new(bounds.Left - x, bounds.Top - y, bounds.Right - x, bounds.Bottom - y),
            state.Matrix.ScaleX, state.Matrix.ScaleY, tl, tr, br, bl);
        if (!roundedClips.TryGetValue(key, out var coverage))
        {
            RasterPoint Radius(float radius) => new(radius * key.X, radius * key.Y);
            using var path = RasterPath.Rent();
            path.AddRoundRect(key.Bounds, Radius(tl), Radius(tr), Radius(br), Radius(bl));
            coverage = RoundedCoverage(path, width, height);
            int bytes = coverage.Length * Unsafe.SizeOf<ClipRow>();
            if (clipBytes + bytes > 4 * 1024 * 1024 || roundedClips.Count >= 128)
            {
                roundedClips.Clear();
                clipBytes = 0;
            }
            roundedClips.Add(key, coverage);
            clipBytes += bytes;
        }
        state.Clip = visible;
        state.Mask = new(Array.Empty<byte>(), x, y, width, height, false, state.Mask, coverage);
        return true;
    }
    public void ClipRoundRect(RasterRoundRect r, bool antialias)
    {
        if (antialias && r.Radii.Length == 4 && Array.TrueForAll(r.Radii, static p => p.X == p.Y) &&
            TryClipRounded(r.Rect, r.Radii[0].X, r.Radii[1].X, r.Radii[2].X, r.Radii[3].X)) return;
        using var path = RasterPath.Rent();
        path.AddRoundRect(r.Rect, r.Radii[0], r.Radii[1], r.Radii[2], r.Radii[3]);
        ClipPath(path, default, antialias);
    }
    public void ClipPath(RasterPath path, RasterClipOperation op, bool antialias)
    {
        path.GetTightBounds(out var bounds);
        var r = Outset(state.Matrix.MapRect(bounds), 0).Intersect(state.Clip);
        if (!(r.Width > 0 && r.Height > 0))
        {
            if (op == RasterClipOperation.Intersect) state.Clip = default;
            return;
        }
        int w = (int)r.Width, h = (int)r.Height;
        var mask = new Mask(new byte[checked(w * h)], (int)r.Left, (int)r.Top, w, h, op == RasterClipOperation.Difference, state.Mask);
        Scan(path, new() { IsAntialias = antialias }, mask);
        state.Mask = mask;
        if (!mask.Invert) state.Clip = r;
    }
    private static RasterRect Outset(RasterRect r, float amount) => new(MathF.Floor(r.Left - amount), MathF.Floor(r.Top - amount),
        MathF.Ceiling(r.Right + amount), MathF.Ceiling(r.Bottom + amount));
    public void Clear(RasterColor color) => Fill(state.Clip, color.Packed, true);

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Fill(RasterRect r, uint color, bool replace)
    {
        int width = (int)r.Width;
        if (width <= 0 || r.Height <= 0) return;
        if (gpu != null)
        {
            if (state.Buffer.Layer == null && width == state.Buffer.Width && r.Height == state.Buffer.Height &&
                state.Mask == null && (replace || color >= 0xff000000)) state.Buffer.Solid = color;
            else DrawGpu(GpuDevice.Rect(r), r, color, GpuMode.Solid, replace: replace);
            return;
        }
        if (width == state.Buffer.Width && state.Mask == null && (replace || color >= 0xff000000))
        {
            if (state.Buffer.Pixels == null && r.Height == state.Buffer.Height)
            {
                state.Buffer.Solid = color;
                return;
            }
            var pixels = state.Buffer.Data.AsSpan(state.Buffer.Index((int)r.Left, (int)r.Top), checked(width * (int)r.Height));
            // Large monochrome clears can use the runtime's byte fill.
            if (pixels.Length >= 4096 && color == (byte)color * 0x01010101u && pixels.Length <= int.MaxValue / 4)
            {
                ref byte first = ref Unsafe.As<uint, byte>(ref pixels[0]);
                Unsafe.InitBlockUnaligned(ref first, (byte)color, (uint)pixels.Length * 4);
            }
            else pixels.Fill(color);
            return;
        }
        for (int y = (int)r.Top; y < r.Bottom; y++)
            FillRow((int)r.Left, y, width, color, replace);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void FillRow(int x, int y, int width, uint color, bool replace = false)
    {
        int offset = state.Buffer.Index(x, y);
        if (state.Mask == null || state.Mask.Covers(x, y, width))
        {
            var row = state.Buffer.Data.AsSpan(offset, width);
            if (replace || color >= 0xff000000) row.Fill(color);
            else if (color != 0) SolidOver(row, color);
            return;
        }
        for (int i = 0; i < width; i++) Put(offset + i, x + i, y, color, replace);
    }
    private static RasterPath Rectangle(RasterRect r)
    {
        var path = new RasterPath();
        path.MoveTo(r.Left, r.Top);
        path.LineTo(r.Right, r.Top);
        path.LineTo(r.Right, r.Bottom);
        path.LineTo(r.Left, r.Bottom);
        path.Close();
        return path;
    }
    public void DrawRect(RasterRect r, RasterPaint paint)
    {
        if (!(r.Width > 0 && r.Height > 0)) return;
        if (gpu != null && paint.Style == RasterPaintStyle.Fill && paint.Shader is { } shader &&
            paint.MaskFilter == null && paint.ImageFilter == null)
        {
            var ramp = gpu.Gradient(shader);
            DrawGpu(GpuDevice.Rect(r) * state.Matrix.Value, state.Clip, 0x01010101u * paint.Color.Alpha,
                shader.Radial ? GpuMode.Radial : GpuMode.Gradient, ramp, GpuDevice.Rect(r) * shader.Coordinates,
                param: new(shader.Tile, 0));
            return;
        }
        if (AxisAligned && paint.Style == RasterPaintStyle.Fill && paint.Shader == null && paint.MaskFilter == null && paint.ImageFilter == null)
        {
            var bounds = state.Matrix.MapRect(r);
            if (!paint.IsAntialias || bounds == bounds.Round())
            {
                Fill(bounds.Round().Intersect(state.Clip), paint.Color.Packed, paint.BlendMode == RasterBlendMode.Src);
                return;
            }
        }
        if (!FillRounded(r, 0, 0, paint)) DrawPath(Rectangle(r), paint);
    }
    public void DrawRoundRect(RasterRect r, float rx, float ry, RasterPaint paint)
    {
        if (FillRounded(r, rx, ry, paint)) return;
        var corner = new RasterPoint(rx, ry);
        using var path = RasterPath.Rent();
        path.AddRoundRect(r, corner, corner, corner, corner);
        DrawPath(path, paint);
    }
    public void DrawCircle(float x, float y, float radius, RasterPaint paint) => DrawOval(x, y, radius, radius, paint);
    public void DrawOval(float x, float y, float rx, float ry, RasterPaint paint)
    {
        var oval = new RasterRect(x - rx, y - ry, x + rx, y + ry);
        if (!FillRounded(oval, rx, ry, paint)) DrawArc(oval, 0, 360, false, paint);
    }
    public void DrawArc(RasterRect oval, float start, float sweep, bool center, RasterPaint paint)
    {
        var path = new RasterPath();
        if (center) path.MoveTo(oval.Left + oval.Width / 2, oval.Top + oval.Height / 2);
        path.ArcTo(oval, start, sweep, !center);
        if (center || Math.Abs(sweep) >= 360) path.Close();
        DrawPath(path, paint);
    }
    public void DrawLine(float x, float y, float x2, float y2, RasterPaint paint)
    {
        var path = new RasterPath();
        path.MoveTo(x, y);
        path.LineTo(x2, y2);
        DrawPath(path, paint);
    }
    public void DrawImage(RasterImage image, float x, float y, RasterSamplingOptions options) =>
        DrawImage(image, RasterRect.Create(x, y, image.Width, image.Height), options);
    public void DrawImage(RasterImage image, RasterRect dst, RasterSamplingOptions options, RasterPaint? paint = null) =>
        DrawImage(image, new(0, 0, image.Width, image.Height), dst, options, paint);
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void DrawImage(RasterImage image, RasterRect src, RasterRect dst, RasterSamplingOptions options, RasterPaint? paint = null)
    {
        if (!(dst.Width > 0 && dst.Height > 0) || !state.Matrix.TryInvert(out var inverse)) return;
        if (gpu != null) { DrawGpuImage(image, src, dst, options, paint); return; }
        var device = state.Matrix.MapRect(dst);
        var rounded = device.Round();
        if (options.Prefilter && src == new RasterRect(0, 0, image.Width, image.Height) &&
            TryGetFootprint(image.Width, image.Height, device, out var footprint))
        {
            DrawDownsampled(image.Bitmap, device, rounded.Intersect(state.Clip), footprint, paint?.ColorFilter);
            return;
        }
        // Video frames change on each decoder tick. A display-sized cache per frame
        // wastes both memory and bandwidth, especially during a full-page fade.
        if (image.OpaqueFrame && options.Filter == RasterFilterMode.Nearest && paint?.ColorFilter == null &&
            state.Mask == null && AxisAligned && src == new RasterRect(0, 0, image.Width, image.Height))
        {
            DrawOpaqueFrame(image, dst, rounded.Intersect(state.Clip), inverse);
            return;
        }
        if (AxisAligned && state.Matrix.ScaleX > 0 && state.Matrix.ScaleY > 0 &&
            Math.Abs(device.Left - rounded.Left) < .001f && Math.Abs(device.Top - rounded.Top) < .001f &&
            src == new RasterRect(0, 0, image.Width, image.Height))
        {
            // Round the extent independently of the snapped origin. At 2.625x a
            // 180px banner is 472.5 device pixels high. Rounding both edges makes
            // its height alternate with the scroll offset and bypass the cache.
            static float StableSize(float size)
            {
                // Absorb transform noise at half-pixel ties only.
                float half = MathF.Floor(size) + .5f;
                return Math.Abs(size - half) < .001f ? half : size;
            }
            float sampleWidth = StableSize(device.Width), sampleHeight = StableSize(device.Height);
            float columns = MathF.Round(sampleWidth), rows = MathF.Round(sampleHeight);
            if (columns >= 1 && rows >= 1 && columns * rows <= 2 * 1024 * 1024)
            {
                var r = RasterRect.Create(rounded.Left, rounded.Top, columns, rows).Intersect(state.Clip);
                if (r.Width <= 0 || r.Height <= 0) return;
                var scaled = image.GetScaled(sampleWidth, sampleHeight, options.Filter, paint?.ColorFilter);
                int x = (int)r.Left, width = (int)r.Width;
                for (int y = (int)r.Top; y < r.Bottom; y++)
                {
                    int start = (y - (int)rounded.Top) * scaled.Bitmap.Width + x - (int)rounded.Left;
                    var row = scaled.Bitmap.Pixels.AsSpan(start, width);
                    int offset = state.Buffer.Index(x, y);
                    int left = x, right = x + width;
                    if (state.Mask != null && !state.Mask.TryInterior(y, ref left, ref right))
                    {
                        for (int i = 0; i < width; i++) Put(offset + i, x + i, y, row[i]);
                        continue;
                    }
                    for (int i = 0; i < left - x; i++) Put(offset + i, x + i, y, row[i]);
                    Composite(row.Slice(left - x, right - left),
                        state.Buffer.Data.AsSpan(offset + left - x, right - left), 255, scaled.Opaque);
                    for (int i = right - x; i < width; i++) Put(offset + i, x + i, y, row[i]);
                }
                return;
            }
        }
        var clip = rounded.Intersect(state.Clip);
        if (clip.Width <= 0 || clip.Height <= 0) return;
        var pixels = image.Bitmap.Pixels;
        int w = image.Width, h = image.Height;
        for (int y = (int)clip.Top; y < clip.Bottom; y++)
            for (int x = (int)clip.Left; x < clip.Right; x++)
            {
                var p = Vector2.Transform(new(x + .5f, y + .5f), inverse.Value);
                if (p.X < dst.Left || p.X >= dst.Right || p.Y < dst.Top || p.Y >= dst.Bottom) continue;
                float u = src.Left + (p.X - dst.Left) * src.Width / dst.Width, v = src.Top + (p.Y - dst.Top) * src.Height / dst.Height;
                if (!(u >= 0 && v >= 0 && u < w && v < h)) continue;
                uint color = pixels[(int)v * w + (int)u];
                if (options.Filter == RasterFilterMode.Linear)
                {
                    u = Math.Max(0, u - .5f); v = Math.Max(0, v - .5f);
                    int a = (int)u, b = (int)v, c = Math.Min(a + 1, w - 1), d = Math.Min(b + 1, h - 1);
                    uint fx = (uint)((u - a) * 255), fy = (uint)((v - b) * 255);
                    static uint Mix(uint l, uint r, uint t) => RasterColor.Scale(l, 255 - t) + RasterColor.Scale(r, t);
                    color = Mix(Mix(pixels[b * w + a], pixels[b * w + c], fx), Mix(pixels[d * w + a], pixels[d * w + c], fx), fy);
                }
                Put(state.Buffer.Index(x, y), x, y, paint?.ColorFilter?.Apply(color) ?? color);
            }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void DrawOpaqueFrame(RasterImage image, RasterRect dst, RasterRect clip, RasterMatrix inverse)
    {
        int width = (int)clip.Width;
        if (width <= 0 || clip.Height <= 0) return;
        var columns = ArrayPool<int>.Shared.Rent(width);
        try
        {
            // Keep the same pixel-centre mapping for fractional origins, flipped
            // textures and cropped content. Coordinates are local to the current layer.
            int left = (int)clip.Left;
            for (int i = 0; i < width; i++)
            {
                float x = (left + i + .5f) * inverse.ScaleX + inverse.TransX;
                columns[i] = Math.Clamp((int)((x - dst.Left) * image.Width / dst.Width), 0, image.Width - 1);
            }
            var pixels = image.Bitmap.Pixels;
            var buffer = state.Buffer;
            int previous = -1;
            for (int y = (int)clip.Top; y < clip.Bottom; y++)
            {
                float local = (y + .5f) * inverse.ScaleY + inverse.TransY;
                int row = Math.Clamp((int)((local - dst.Top) * image.Height / dst.Height), 0, image.Height - 1);
                int offset = buffer.Index(left, y);
                var output = buffer.Data.AsSpan(offset, width);
                if (row == previous)
                    buffer.Data.AsSpan(offset - buffer.Width, width).CopyTo(output);
                else
                {
                    int start = row * image.Width;
                    for (int i = 0; i < width; i++) output[i] = pixels[start + columns[i]];
                    previous = row;
                }
            }
        }
        finally { ArrayPool<int>.Shared.Return(columns); }
    }

    public void Dispose()
    {
        RestoreToCount(1);
        rootBuffer.Layer?.Dispose();
        rootBuffer.Layer = null;
    }
}

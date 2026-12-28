namespace Miko.Graphics.Default;

internal sealed partial class RasterCanvas
{
    // Normalize translations to device pixels. Reusing the *unclipped* shadow is important
    // when a scroller reveals a different strip of the same item in the next frame.
    private readonly record struct ShadowKey(RasterRect Box, RasterRect Shadow, float ScaleX, float ScaleY,
        float TopLeft, float TopRight, float BottomRight, float BottomLeft, float Spread, float Sigma, RasterColor Color);
    private readonly record struct ShadowSpan(int X, int Y, int Offset, int Length);
    private sealed record ShadowTile(uint[] Pixels, ShadowSpan[] Spans, int Center, int Extra);
    private sealed class ShadowCache
    {
        internal readonly Dictionary<ShadowKey, ShadowTile> Tiles = [];
        internal int Bytes;
    }

    [ThreadStatic] private static ShadowCache? shadows;
    internal static void ClearShadowCache() => shadows = null;

    internal bool TryDrawBoxShadow(RasterRect box, RasterRect shadow, float tl, float tr, float br, float bl,
        float spread, RasterPaint paint)
        => TryDrawBoxShadow(box, shadow, tl, tr, br, bl, spread, paint.Color,
            paint.MaskFilter is { Sigma: > 0 } blur ? blur.Sigma : 0);

    // The managed Painter already knows the shadow color and blur radius. Keeping this
    // overload free of temporary RasterPaint/RasterMaskFilter objects matters because
    // Ionic headers replay the same cached shadow on every frame.
    internal bool TryDrawBoxShadow(RasterRect box, RasterRect shadow, float tl, float tr, float br, float bl,
        float spread, RasterColor color, float sigma)
    {
        if (!AxisAligned || state.Matrix.ScaleX <= 0 || state.Matrix.ScaleY <= 0 ||
            sigma <= 0 || shadow.Width <= 0 || shadow.Height <= 0)
            return false;

        // The cached canvas uses device coordinates and an identity matrix.
        // Convert before computing the tile, its stretchable spans and the key.
        sigma = state.Matrix.MapRadius(sigma);
        var device = state.Matrix.MapRect(shadow);
        var tile = Outset(device, 3 * sigma);
        var visible = tile.Intersect(state.Clip);
        if (visible.Width <= 0 || visible.Height <= 0) return true;
        int dx = (int)tile.Left, dy = (int)tile.Top;
        RasterRect Local(RasterRect r) => new(r.Left - dx, r.Top - dy, r.Right - dx, r.Bottom - dy);
        var key = new ShadowKey(Local(state.Matrix.MapRect(box)), Local(device), state.Matrix.ScaleX, state.Matrix.ScaleY,
            tl, tr, br, bl, spread, sigma, color);
        if (gpu != null) return DrawGpuShadow(key, tile, visible);
        if (!(tile.Width * tile.Height <= 1024 * 1024)) return false;
        var cache = shadows ??= new();
        if (!cache.Tiles.TryGetValue(key, out var hit))
        {
            hit = RenderShadow(key, (int)tile.Width, (int)tile.Height);
            int bytes = hit.Pixels.Length * sizeof(uint) + hit.Spans.Length * 16;
            if (cache.Bytes + bytes > 8 * 1024 * 1024 || cache.Tiles.Count >= 128)
            {
                cache.Tiles.Clear();
                cache.Bytes = 0;
            }
            cache.Tiles.Add(key, hit);
            cache.Bytes += bytes;
        }

        foreach (var span in hit.Spans)
        {
            int y = span.Y + dy;
            if (y < visible.Top || y >= visible.Bottom) continue;
            int x = span.X + dx;
            var src = hit.Pixels.AsSpan(span.Offset, span.Length);
            int center = hit.Center - span.X;
            if (hit.Extra == 0 || center >= span.Length)
                DrawShadowSpan(src, x, y, visible);
            else if (center < 0)
                DrawShadowSpan(src, x + hit.Extra, y, visible);
            else
            {
                DrawShadowSpan(src[..center], x, y, visible);
                int left = Math.Max(x + center, (int)visible.Left);
                int end = x + center + 1 + hit.Extra;
                int right = Math.Min(end, (int)visible.Right);
                if (right > left) FillRow(left, y, right - left, src[center]);
                DrawShadowSpan(src[(center + 1)..], end, y, visible);
            }
        }
        return true;
    }

    // Both the blurred silhouette and the cutout are constant along the
    // straight part of an edge. Keep the corners plus the full blur support
    // on both sides, then stretch only the uniform middle texel. A large
    // card can use the same bounded GPU path as a small button.
    private bool DrawGpuShadow(ShadowKey key, RasterRect tile, RasterRect visible)
    {
        static (int start, int extra) Collapse(float a, float b, float c, float d,
            float radius, float spreadRadius, float reach)
        {
            int start = (int)MathF.Ceiling(Math.Max(a + radius, c + spreadRadius + reach));
            int end = (int)MathF.Floor(Math.Min(b - radius, d - spreadRadius - reach));
            return end - start > 8 ? (start, end - start - 1) : default;
        }

        float corner = Math.Max(Math.Max(key.TopLeft, key.TopRight), Math.Max(key.BottomLeft, key.BottomRight));
        float spread = Math.Max(0, corner + key.Spread);
        float reach = 3 * key.Sigma + 1; // bilinear blur taps also touch the neighbouring pixel
        var box = key.Box;
        var shadow = key.Shadow;
        var (x, extraX) = Collapse(box.Left, box.Right, shadow.Left, shadow.Right,
            corner * key.ScaleX, spread * key.ScaleX, reach);
        var (y, extraY) = Collapse(box.Top, box.Bottom, shadow.Top, shadow.Bottom,
            corner * key.ScaleY, spread * key.ScaleY, reach);
        if (!(tile.Width * tile.Height <= 1024 * 1024) && extraX == 0 && extraY == 0) return false;
        int width = (int)tile.Width - extraX, height = (int)tile.Height - extraY;
        if (width <= 0 || height <= 0 || (long)width * height > 1024 * 1024) return false;
        key = key with
        {
            Box = box with { Right = box.Right - extraX, Bottom = box.Bottom - extraY },
            Shadow = shadow with { Right = shadow.Right - extraX, Bottom = shadow.Bottom - extraY }
        };
        if (!gpu!.Cached(key, out var texture))
        {
            using var canvas = new RasterCanvas(gpu, width, height);
            PaintShadow(canvas, key);
            texture = canvas.CurrentTexture;
            gpu.KeepLayer(key, texture);
            canvas.rootBuffer.Layer = null;
        }

        Span<int> xs = stackalloc int[] { 0, x, x + 1, width };
        Span<int> ys = stackalloc int[] { 0, y, y + 1, height };
        if (extraX == 0) xs[1] = width;
        if (extraY == 0) ys[1] = height;
        var scale = System.Numerics.Matrix3x2.CreateScale(1f / width, 1f / height);
        for (int j = 0; j < (extraY > 0 ? 3 : 1); j++)
        for (int i = 0; i < (extraX > 0 ? 3 : 1); i++)
        {
            var src = new RasterRect(xs[i], ys[j], xs[i + 1], ys[j + 1]);
            var dst = new RasterRect(tile.Left + src.Left + (i == 2 ? extraX : 0),
                tile.Top + src.Top + (j == 2 ? extraY : 0),
                tile.Left + src.Right + (i >= 1 ? extraX : 0),
                tile.Top + src.Bottom + (j >= 1 ? extraY : 0));
            var clip = dst.Intersect(visible);
            if (clip.Width > 0 && clip.Height > 0)
                DrawGpu(GpuDevice.Rect(dst), clip, uint.MaxValue, GpuMode.Image,
                    texture, GpuDevice.Rect(src) * scale, nearest: true);
        }
        return true;
    }

    private void DrawShadowSpan(ReadOnlySpan<uint> pixels, int x, int y, RasterRect visible)
    {
        int left = Math.Max(x, (int)visible.Left);
        int length = Math.Min(x + pixels.Length, (int)visible.Right) - left;
        if (length <= 0) return;
        int dst = state.Buffer.Index(left, y);
        var src = pixels.Slice(left - x, length);
        if (state.Mask == null || state.Mask.Covers(left, y, length))
            Composite(src, state.Buffer.Data.AsSpan(dst, length), 255, false);
        else
            for (int i = 0; i < length; i++) Put(dst + i, left + i, y, src[i]);
    }

    private static void PaintShadow(RasterCanvas canvas, ShadowKey key)
    {
        RasterPath Shape(RasterRect r, float spread)
        {
            RasterPoint Radius(float value) => new((value + spread) * key.ScaleX, (value + spread) * key.ScaleY);
            if (Math.Max(Math.Max(key.TopLeft, key.TopRight), Math.Max(key.BottomLeft, key.BottomRight)) + spread <= 0)
                return Rectangle(r);
            var path = RasterPath.Rent();
            path.AddRoundRect(r, Radius(key.TopLeft), Radius(key.TopRight),
                Radius(key.BottomRight), Radius(key.BottomLeft));
            return path;
        }

        using (var source = Shape(key.Box, 0))
            canvas.ClipPath(source, RasterClipOperation.Difference, true);
        using (var shadow = Shape(key.Shadow, key.Spread))
            canvas.DrawPath(shadow, new() { MaskFilter = new(key.Sigma), Color = key.Color });
    }

    private static ShadowTile RenderShadow(ShadowKey key, int width, int height)
    {
        // Three box passes reach at most 3 * radius pixels horizontally.
        // In a rectangular header every column farther from both edges has
        // identical coverage, including the difference clip of the source.
        // Preserve both fractional edges and blur just one interior column.
        int center = 0, extra = 0;
        if (width >= 128 && key.TopLeft == 0 && key.TopRight == 0 &&
            key.BottomLeft == 0 && key.BottomRight == 0 && key.Spread <= 0)
        {
            float reach = 3 * MathF.Round(key.Sigma);
            float start = MathF.Ceiling(Math.Max(key.Box.Left, key.Shadow.Left + reach));
            float end = MathF.Floor(Math.Min(key.Box.Right, key.Shadow.Right - reach));
            if (end - start >= 64)
            {
                center = (int)start;
                extra = (int)(end - start) - 1;
                width -= extra;
                key = key with
                {
                    Box = key.Box with { Right = key.Box.Right - extra },
                    Shadow = key.Shadow with { Right = key.Shadow.Right - extra }
                };
            }
        }

        using var bitmap = new RasterBitmap(width, height);
        using var canvas = new RasterCanvas(bitmap);
        PaintShadow(canvas, key);
        // Store only the ring outside the source box. Avoid walking the empty center on replay.
        List<ShadowSpan> spans = [];
        int used = 0;
        for (int y = 0; y < height; y++)
        {
            var row = bitmap.Pixels.AsSpan(y * width, width);
            int x = 0;
            while (x < width)
            {
                while (x < width && row[x] == 0) x++;
                int start = x;
                while (x < width && row[x] != 0) x++;
                if (start == x) break;
                spans.Add(new(start, y, used, x - start));
                row[start..x].CopyTo(bitmap.Pixels.AsSpan(used));
                used += x - start;
            }
        }
        return new(bitmap.Pixels[..used], spans.ToArray(), center, extra);
    }
}

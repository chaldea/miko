using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Miko.Graphics.Default;

internal sealed partial class RasterCanvas
{
    public void DrawPath(RasterPath path, RasterPaint paint)
    {
        if (path.IsEmpty || state.Clip.Width <= 0 || state.Clip.Height <= 0) return;
        if (paint.Style == RasterPaintStyle.Stroke)
        {
            if (gpu == null && path.Contours is [{ Count: 2 } line] && TryStrokeLine(line[0], line[1], paint)) return;
            path = Stroke(path, paint);
        }
        var filter = paint.ImageFilter;
        if (paint.MaskFilter is { } blur)
        {
            float sigma = state.Matrix.MapRadius(blur.Sigma);
            filter = RasterImageFilter.CreateBlur(sigma, sigma);
        }
        if (filter == null)
        {
            if (gpu != null) DrawGpuPath(path, paint);
            else Scan(path, paint, null);
            return;
        }
        path.GetTightBounds(out var bounds);
        var r = Outset(state.Matrix.MapRect(bounds), 3 * Math.Max(filter.X, filter.Y) + Math.Abs(filter.Dx) + Math.Abs(filter.Dy)).Intersect(state.Clip);
        if (!(r.Width > 0 && r.Height > 0)) return;
        if (gpu != null && paint.MaskFilter != null && paint.Shader == null && filter.X > MaxMaskSigma)
        {
            DrawGpuBlurredMask(path, paint, r, filter.X);
            return;
        }
        BeginLayer(r, new() { Color = RasterColors.White }, false, null);
        try
        {
            if (gpu != null)
            {
                DrawGpuPath(path, paint);
                if (state.Buffer.Layer != null) FilterLayer(state.Buffer, filter);
            }
            else
            {
                Scan(path, paint, null);
                ApplyFilter(state.Buffer.Data, (int)r.Width, (int)r.Height, filter);
            }
        }
        finally { Restore(); }
    }

    // A straight, butt-capped stroke is a rectangle. Keep the same vertical
    // sample positions and exact horizontal overlap as Scan, including at clip edges.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool TryStrokeLine(Vector2 a, Vector2 b, RasterPaint paint)
    {
        if (!AxisAligned || (a.X != b.X && a.Y != b.Y) || paint.StrokeCap != RasterStrokeCap.Butt ||
            paint.PathEffect != null || paint.MaskFilter != null || paint.ImageFilter != null ||
            paint.Shader != null || !paint.IsAntialias || paint.BlendMode != RasterBlendMode.SrcOver)
            return false;
        if (a == b) return true;
        var d = Vector2.Normalize(b - a) * (paint.StrokeWidth > 0 ? paint.StrokeWidth / 2 : .5f);
        var n = new Vector2(-d.Y, d.X);
        var bounds = state.Matrix.MapRect(new(a.X - n.X, a.Y - n.Y, b.X + n.X, b.Y + n.Y));
        var r = Outset(bounds, 0).Intersect(state.Clip);
        if (!(r.Width > 0 && r.Height > 0)) return true;
        int x = (int)r.Left, width = (int)r.Width;
        float left = Math.Max(0, bounds.Left - x), right = Math.Min(width, bounds.Right - x);
        if (right <= left) return true;
        uint color = paint.Color.Packed;
        int count = paint.CoverageSamples;
        for (int y = (int)r.Top; y < r.Bottom; y++)
        {
            int samples = 0;
            for (int i = 0; i < count; i++)
            {
                float sy = y + (i + .5f) / count;
                if (sy >= bounds.Top && sy < bounds.Bottom) samples++;
            }
            if (samples == 0) continue;
            float coverage = (float)samples / count;
            if (width == 1)
            {
                EdgePixel(x, y, (right - left) * coverage, color);
                continue;
            }
            int start = left > 0 ? 1 : 0, end = (int)right;
            if (start != 0) EdgePixel(x, y, (1 - left) * coverage, color);
            if (end > start) FillRow(x + start, y, end - start, RasterColor.Scale(color, (uint)(coverage * 255 + .5f)));
            if (right > end) EdgePixel(x + end, y, (right - end) * coverage, color);
        }
        return true;
    }

    private static RasterPath Stroke(RasterPath path, RasterPaint paint)
    {
        var result = new RasterPath();
        float half = paint.StrokeWidth > 0 ? paint.StrokeWidth / 2 : .5f;
        void Segment(Vector2 a, Vector2 b)
        {
            if (a == b) return;
            var d = Vector2.Normalize(b - a) * half;
            var n = new Vector2(-d.Y, d.X);
            if (paint.StrokeCap == RasterStrokeCap.Square) { a -= d; b += d; }
            result.Contours.Add([a - n, b - n, b + n, a + n]);
            if (paint.StrokeCap == RasterStrokeCap.Round)
                foreach (var p in new[] { a, b }) result.ArcTo(new(p.X - half, p.Y - half, p.X + half, p.Y + half), 0, 360, true);
        }
        foreach (var contour in path.Contours)
        {
            int index = 0;
            var dash = paint.PathEffect?.Dash;
            float left = 0;
            if (dash != null)
            {
                float period = dash.Sum();
                float phase = ((paint.PathEffect!.Phase % period) + period) % period;
                while (index < dash.Length - 1 && phase >= dash[index]) phase -= dash[index++];
                left = dash[index] - phase;
            }
            for (int i = 1; i < contour.Count; i++)
            {
                var a = contour[i - 1]; var b = contour[i];
                if (dash == null) { Segment(a, b); continue; }
                float length = Vector2.Distance(a, b);
                for (float t = 0; t < length;)
                {
                    float next = Math.Min(length, t + left);
                    if (!(next > t)) break;
                    if (index % 2 == 0) Segment(Vector2.Lerp(a, b, t / length), Vector2.Lerp(a, b, next / length));
                    left -= next - t;
                    t = next;
                    if (left < 1e-5f) left = dash[index = (index + 1) % dash.Length];
                }
            }
        }
        return result;
    }

    private readonly record struct Edge(float X, float Y, float End, float Slope, int Winding);
    private readonly record struct Hit(float X, int Winding) : IComparable<Hit>
    {
        public int CompareTo(Hit other) => X.CompareTo(other.X);
    }
    // Nonzero winding. Integrate horizontal coverage analytically at each subscanline.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Scan(RasterPath path, RasterPaint paint, Mask? mask)
    {
        path.GetTightBounds(out var local);
        var r = Outset(state.Matrix.MapRect(local), 0).Intersect(state.Clip);
        if (!(r.Width > 0 && r.Height > 0) || !state.Matrix.TryInvert(out var inverse)) return;
        int count = 0;
        foreach (var c in path.Contours) count += c.Count;
        int width = (int)r.Width, x0 = (int)r.Left;
        var edges = ArrayPool<Edge>.Shared.Rent(count);
        var hits = ArrayPool<Hit>.Shared.Rent(count);
        var row = ArrayPool<float>.Shared.Rent(width);
        try
        {
            int n = 0;
            foreach (var c in path.Contours)
            {
                if (c.Count < 2) continue;
                var a = Vector2.Transform(c[^1], state.Matrix.Value);
                foreach (var point in c)
                {
                    var b = Vector2.Transform(point, state.Matrix.Value);
                    if (a.Y != b.Y)
                    {
                        var p = a.Y < b.Y ? a : b;
                        edges[n++] = new(p.X, p.Y, Math.Max(a.Y, b.Y), (b.X - a.X) / (b.Y - a.Y), a.Y < b.Y ? 1 : -1);
                    }
                    a = b;
                }
            }
            int samples = paint.IsAntialias ? paint.CoverageSamples : 1;
            float alphaScale = 255f / samples;
            uint solid = paint.Color.Packed;
            for (int y = (int)r.Top; y < r.Bottom; y++)
            {
                // For high-quality AA, partition the scratch edges once per row.
                // Only edges intersecting this pixel row can hit its subscanlines.
                int active = n;
                if (samples > 4 && n > 2)
                {
                    active = 0;
                    for (int i = 0; i < n; i++)
                    {
                        if (edges[i].Y >= y + 1 || edges[i].End <= y) continue;
                        if (active != i) (edges[active], edges[i]) = (edges[i], edges[active]);
                        active++;
                    }
                    if (active == 0) continue;
                }
                row.AsSpan(0, width).Clear();
                for (int s = 0; s < samples; s++)
                {
                    float sy = y + (s + .5f) / samples;
                    int k = 0;
                    for (int i = 0; i < active; i++)
                    {
                        ref var e = ref edges[i];
                        if (sy >= e.Y && sy < e.End) hits[k++] = new(e.X + (sy - e.Y) * e.Slope, e.Winding);
                    }
                    if (k == 2)
                    {
                        if (hits[0].X > hits[1].X) (hits[0], hits[1]) = (hits[1], hits[0]);
                    }
                    else if (k > 2) hits.AsSpan(0, k).Sort();
                    int winding = 0;
                    float left = 0;
                    for (int i = 0; i < k; i++)
                    {
                        if (winding == 0) left = Math.Max(0, hits[i].X - x0);
                        winding = paint.EvenOdd ? winding ^ 1 : winding + hits[i].Winding;
                        if (winding != 0) continue;
                        float right = Math.Min(width, hits[i].X - x0);
                        if (!(right > left)) continue;
                        int begin = (int)left, end = (int)right;
                        if (begin == end) { row[begin] += right - left; continue; }
                        row[begin] += 1 - (left - begin);
                        begin++;
                        if (end < right) row[end] += right - end;
                        if (Vector.IsHardwareAccelerated)
                        {
                            for (; begin <= end - Vector<float>.Count; begin += Vector<float>.Count)
                                (new Vector<float>(row, begin) + Vector<float>.One).CopyTo(row, begin);
                        }
                        for (; begin < end; begin++) row[begin]++;
                    }
                }
                if (mask != null && !row.AsSpan(0, width).ContainsAnyExcept((float)samples))
                {
                    mask.Coverage.AsSpan((y - mask.Y) * mask.Width + x0 - mask.X, width).Fill(255);
                    continue;
                }
                for (int j = 0; j < width; j++)
                {
                    uint a = samples == 1 ? (row[j] >= .5f ? 255u : 0u) : (uint)Math.Min(255, row[j] * alphaScale + .5f);
                    if (a == 0) continue;
                    int x = x0 + j;
                    if (mask != null) { mask.Coverage[(y - mask.Y) * mask.Width + x - mask.X] = (byte)a; continue; }
                    uint color = solid;
                    if (paint.Shader is { } shader)
                        color = RasterColor.Scale(shader.Sample(Vector2.Transform(new(x + .5f, y + .5f), inverse.Value)), paint.Color.Alpha);
                    Put(state.Buffer.Index(x, y), x, y, RasterColor.Scale(color, a));
                }
            }
        }
        finally
        {
            ArrayPool<Edge>.Shared.Return(edges);
            ArrayPool<Hit>.Shared.Return(hits);
            ArrayPool<float>.Shared.Return(row);
        }
    }

    private static void ApplyFilter(uint[] data, int w, int h, RasterImageFilter filter)
    {
        if (filter.Input != null) ApplyFilter(data, w, h, filter.Input);
        if (filter.Filter != null)
        {
            for (int i = 0; i < w * h; i++) data[i] = filter.Filter.Apply(data[i]);
            return;
        }
        var tmp = ArrayPool<uint>.Shared.Rent(w * h);
        try
        {
            if (filter.Zoom > 1)
            {
                data.AsSpan(0, w * h).CopyTo(tmp);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        data[y * w + x] = tmp[(int)((y - h / 2) / filter.Zoom + h / 2) * w + (int)((x - w / 2) / filter.Zoom + w / 2)];
                return;
            }
            var original = filter.Shadow.HasValue ? data.AsSpan(0, w * h).ToArray() : null;
            for (int pass = 0; pass < 3; pass++)
            {
                Box(data, tmp, w, h, 1, w, (int)Math.Round(filter.X));
                Box(tmp, data, h, w, w, 1, (int)Math.Round(filter.Y));
            }
            if (filter.Shadow is { } color)
            {
                data.AsSpan(0, w * h).CopyTo(tmp);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int u = x - (int)filter.Dx, v = y - (int)filter.Dy;
                        uint a = (uint)u < w && (uint)v < h ? tmp[v * w + u] >> 24 : 0;
                        data[y * w + x] = RasterColor.Over(original![y * w + x], RasterColor.Scale(color.Packed, a));
                    }
            }
        }
        finally { ArrayPool<uint>.Shared.Return(tmp); }
    }
    private static void Box(uint[] src, uint[] dst, int width, int height, int step, int stride, int radius)
    {
        radius = Math.Clamp(radius, 0, Math.Min(width, 4096));
        int n = 2 * radius + 1;
        for (int y = 0; y < height; y++)
        {
            int start = y * stride, r = 0, g = 0, b = 0, a = 0;
            void Add(int x, int sign)
            {
                uint c = src[start + Math.Clamp(x, 0, width - 1) * step];
                r += sign * (byte)c; g += sign * (byte)(c >> 8); b += sign * (byte)(c >> 16); a += sign * (byte)(c >> 24);
            }
            for (int x = -radius; x <= radius; x++) Add(x, 1);
            for (int x = 0; x < width; x++)
            {
                dst[start + x * step] = (uint)(r / n | g / n << 8 | b / n << 16 | a / n << 24);
                Add(x - radius, -1); Add(x + radius + 1, 1);
            }
        }
    }
}

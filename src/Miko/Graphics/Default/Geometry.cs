using System.Numerics;

namespace Miko.Graphics.Default;

internal readonly record struct RasterPoint(float X, float Y)
{
    public static implicit operator Vector2(RasterPoint p) => new(p.X, p.Y);
    public static implicit operator RasterPoint(Vector2 v) => new(v.X, v.Y);
}

internal record struct RasterRect(float Left, float Top, float Right, float Bottom)
{
    public float Width => Right - Left;
    public float Height => Bottom - Top;
    public static RasterRect Create(float x, float y, float width, float height) => new(x, y, x + width, y + height);
    public RasterRect Intersect(RasterRect r) => new(Math.Max(Left, r.Left), Math.Max(Top, r.Top),
        Math.Min(Right, r.Right), Math.Min(Bottom, r.Bottom));
    // Reduce all radii by the same factor when adjacent corners overlap.
    // Independent axis clamps turn circular caps into ellipses.
    internal float RadiusScale(float horizontal, float vertical)
    {
        float scale = 1;
        if (horizontal > Width && horizontal > 0) scale = Math.Max(0, Width) / horizontal;
        if (vertical > Height && vertical > 0) scale = Math.Min(scale, Math.Max(0, Height) / vertical);
        return scale;
    }

    public RasterRect Round() => new(MathF.Round(Left), MathF.Round(Top), MathF.Round(Right), MathF.Round(Bottom));
}

internal readonly record struct RasterMatrix(Matrix3x2 Value)
{
    public RasterMatrix(float a, float c, float e, float b, float d, float f, float p, float q, float w)
        : this(new Matrix3x2(a, b, c, d, e, f))
    {
        if (p != 0 || q != 0 || w != 1) throw new NotSupportedException("Perspective transform");
    }
    public float ScaleX => Value.M11;
    public float ScaleY => Value.M22;
    public float SkewX => Value.M21;
    public float SkewY => Value.M12;
    public float TransX => Value.M31;
    public float TransY => Value.M32;
    public static RasterMatrix Identity => new(Matrix3x2.Identity);
    public static RasterMatrix CreateTranslation(float x, float y) => new(Matrix3x2.CreateTranslation(x, y));
    public static RasterMatrix CreateScale(float x, float y) => new(Matrix3x2.CreateScale(x, y));
    public static RasterMatrix CreateSkew(float x, float y) => new(new Matrix3x2(1, y, x, 1, 0, 0));
    public static RasterMatrix CreateRotationDegrees(float a) => new(Matrix3x2.CreateRotation(a * MathF.PI / 180));
    public RasterMatrix PreConcat(RasterMatrix m) => new(m.Value * Value);
    public bool TryInvert(out RasterMatrix inverse)
    {
        var ok = Matrix3x2.Invert(Value, out var m);
        inverse = new(m);
        return ok;
    }

    // A mask blur has one sigma, even under non-uniform scale. Map its
    // radius using the geometric mean of the transformed unit axis lengths.
    public float MapRadius(float radius)
    {
        if (SkewX == 0 && SkewY == 0) return radius * MathF.Sqrt(Math.Abs(ScaleX * ScaleY));
        return radius * MathF.Sqrt(new Vector2(ScaleX, SkewY).Length() * new Vector2(SkewX, ScaleY).Length());
    }

    public RasterRect MapRect(RasterRect rect)
    {
        var a = Vector2.Transform(new(rect.Left, rect.Top), Value);
        var b = Vector2.Transform(new(rect.Right, rect.Bottom), Value);
        var min = Vector2.Min(a, b);
        var max = Vector2.Max(a, b);
        if (SkewX != 0 || SkewY != 0)
        {
            var c = Vector2.Transform(new(rect.Right, rect.Top), Value);
            var d = Vector2.Transform(new(rect.Left, rect.Bottom), Value);
            min = Vector2.Min(min, Vector2.Min(c, d));
            max = Vector2.Max(max, Vector2.Max(c, d));
        }
        return new(min.X, min.Y, max.X, max.Y);
    }
}

internal sealed class RasterRoundRect : IDisposable
{
    public RasterRect Rect;
    public RasterPoint[] Radii = [];
    public RasterRoundRect() { }
    public RasterRoundRect(RasterRect rect, float radius)
    {
        Rect = rect;
        var r = new RasterPoint(radius, radius);
        Radii = [r, r, r, r];
    }
    public void SetRectRadii(RasterRect rect, RasterPoint[] radii) => (Rect, Radii) = (rect, radii);
    public void Dispose() { }
}

internal enum RasterPathArcSize { Small, Large }
internal enum RasterPathDirection { Clockwise, CounterClockwise }

internal sealed partial class RasterPath : IDisposable
{
    [ThreadStatic] private static Stack<RasterPath>? pool;
    internal readonly List<List<Vector2>> Contours = [];
    private bool rented;
    private List<Vector2>? spareContour;

    public static RasterPath Rent()
    {
        if (pool == null || !pool.TryPop(out var path)) path = new RasterPath();
        path.rented = true;
        return path;
    }

    // Keep vertices in local coordinates so strokes and transforms still apply once.
    internal float CurveScale { get; init; } = 1;
    internal Vector2 Current => IsEmpty ? default : Contours[^1][^1];
    public bool IsEmpty => Contours.Count == 0;
    public void Reset() => Contours.Clear();
    internal void MoveTo(RasterPoint p) => MoveTo(p.X, p.Y);
    internal void LineTo(RasterPoint p) => LineTo(p.X, p.Y);
    internal void CubicTo(RasterPoint a, RasterPoint b, RasterPoint c) => CubicTo(a.X, a.Y, b.X, b.Y, c.X, c.Y);
    public void MoveTo(float x, float y)
    {
        var contour = spareContour ?? new List<Vector2>();
        spareContour = null;
        contour.Add(new(x, y));
        Contours.Add(contour);
    }
    public void LineTo(float x, float y)
    {
        if (IsEmpty) MoveTo(0, 0);
        Contours[^1].Add(new(x, y));
    }
    public void Close()
    {
        if (!IsEmpty && Current != Contours[^1][0]) Contours[^1].Add(Contours[^1][0]);
    }
    public void GetTightBounds(out RasterRect rect)
    {
        Vector2 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var contour in Contours)
            foreach (var point in contour)
            {
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
        rect = IsEmpty ? default : new(min.X, min.Y, max.X, max.Y);
    }
    public void QuadTo(float x1, float y1, float x, float y)
    {
        Vector2 a = Current, b = new(x1, y1), c = new(x, y);
        int n = Segments((a - 2 * b + c).Length());
        for (int i = 1; i <= n; i++)
        {
            float t = (float)i / n, u = 1 - t;
            var p = u * u * a + 2 * u * t * b + t * t * c;
            LineTo(p.X, p.Y);
        }
    }
    public void CubicTo(float x1, float y1, float x2, float y2, float x, float y)
    {
        Vector2 a = Current, b = new(x1, y1), c = new(x2, y2), d = new(x, y);
        int n = Segments(3 * Math.Max((a - 2 * b + c).Length(), (b - 2 * c + d).Length()));
        for (int i = 1; i <= n; i++)
        {
            float t = (float)i / n, u = 1 - t;
            var p = u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
            LineTo(p.X, p.Y);
        }
    }
    private int Segments(float curvature) =>
        (int)Math.Clamp(MathF.Ceiling(MathF.Sqrt(curvature * CurveScale * 2)), 1, 128);

    public void ArcTo(RasterRect oval, float startAngle, float sweepAngle, bool forceMoveTo)
    {
        var center = new Vector2(oval.Left + oval.Width / 2, oval.Top + oval.Height / 2);
        Arc(center, new(oval.Width / 2, oval.Height / 2), 0, startAngle * MathF.PI / 180, sweepAngle * MathF.PI / 180, forceMoveTo);
    }
    private void Arc(Vector2 center, Vector2 radius, float angle, float start, float sweep, bool move)
    {
        var matrix = Matrix3x2.CreateRotation(angle);
        int n = (int)Math.Clamp(MathF.Ceiling(Math.Abs(sweep) * MathF.Sqrt(radius.Length() * CurveScale * 2)), 1, 512);
        for (int i = 0; i <= n; i++)
        {
            var (s, c) = MathF.SinCos(start + sweep * i / n);
            var p = center + Vector2.Transform(new Vector2(c, s) * radius, matrix);
            if (i == 0 && (move || IsEmpty)) MoveTo(p.X, p.Y);
            else LineTo(p.X, p.Y);
        }
    }
    // SVG endpoint to center conversion, including radii correction.
    public void ArcTo(RasterPoint radii, float degrees, RasterPathArcSize size, RasterPathDirection direction, RasterPoint end)
    {
        if (Current == (Vector2)end) return;
        if (radii.X == 0 || radii.Y == 0) { LineTo(end.X, end.Y); return; }
        float angle = degrees * MathF.PI / 180;
        Vector2 r = Vector2.Abs(radii), to = end;
        var v = Vector2.Transform((Current - to) / 2, Matrix3x2.CreateRotation(-angle)) / r;
        float k = v.LengthSquared();
        if (k > 1) { r *= MathF.Sqrt(k); v /= MathF.Sqrt(k); k = 1; }
        bool cw = direction == RasterPathDirection.Clockwise;
        var offset = new Vector2(v.Y, -v.X) * MathF.Sqrt((1 - k) / k) * ((size == RasterPathArcSize.Large) == cw ? -1 : 1);
        var center = (Current + to) / 2 + Vector2.Transform(offset * r, Matrix3x2.CreateRotation(angle));
        float start = MathF.Atan2(v.Y - offset.Y, v.X - offset.X);
        float sweep = MathF.Atan2(-v.Y - offset.Y, -v.X - offset.X) - start;
        if (cw && sweep < 0) sweep += MathF.Tau;
        if (!cw && sweep > 0) sweep -= MathF.Tau;
        Arc(center, r, angle, start, sweep, false);
        Contours[^1][^1] = to;
    }
    public void ArcTo(RasterPoint corner, RasterPoint end, float radius)
    {
        Vector2 b = corner, c = end, u = Vector2.Normalize(Current - b), v = Vector2.Normalize(c - b);
        float cross = u.X * v.Y - v.X * u.Y;
        if (!float.IsFinite(cross) || Math.Abs(cross) < 1e-5f || radius <= 0) { LineTo(b.X, b.Y); return; }
        float d = radius * (1 + Vector2.Dot(u, v)) / Math.Abs(cross);
        var start = b + u * d;
        LineTo(start.X, start.Y);
        ArcTo(new(radius, radius), 0, RasterPathArcSize.Small, cross < 0 ? RasterPathDirection.Clockwise : RasterPathDirection.CounterClockwise, b + v * d);
    }
    public void AddRoundRect(RasterRoundRect round)
    {
        AddRoundRect(round.Rect, round.Radii[0], round.Radii[1], round.Radii[2], round.Radii[3]);
    }

    // Avoid allocating a RasterRoundRect and a four-element radii array for the
    // common managed painter path. The Skia-compatible overload above remains
    // available for callers that already have a round-rect value.
    public void AddRoundRect(RasterRect rect, RasterPoint topLeft, RasterPoint topRight,
        RasterPoint bottomRight, RasterPoint bottomLeft)
    {
        static RasterPoint Corner(RasterPoint p) => p.X > 0 && p.Y > 0 ? p : default;
        topLeft = Corner(topLeft);
        topRight = Corner(topRight);
        bottomRight = Corner(bottomRight);
        bottomLeft = Corner(bottomLeft);
        float scale = rect.RadiusScale(
            Math.Max(topLeft.X + topRight.X, bottomLeft.X + bottomRight.X),
            Math.Max(topLeft.Y + bottomLeft.Y, topRight.Y + bottomRight.Y));
        for (int i = 0; i < 4; i++)
        {
            var radius = i switch
            {
                0 => topLeft,
                1 => topRight,
                2 => bottomRight,
                _ => bottomLeft
            };
            float rx = radius.X * scale;
            float ry = radius.Y * scale;
            var p = new Vector2(i is 0 or 3 ? rect.Left + rx : rect.Right - rx, i < 2 ? rect.Top + ry : rect.Bottom - ry);
            Arc(p, new(rx, ry), 0, (i - 2) * MathF.PI / 2, MathF.PI / 2, i == 0);
        }
        Close();
    }
    public void Dispose()
    {
        // Only Rent callers transfer ownership to the thread cache. Keep the common
        // round-rect contour, but never retain arbitrarily large paths or glyphs.
        if (!rented) return;
        rented = false;
        if (pool is { Count: >= 8 } || Contours.Capacity > 16) return;
        if (Contours.Count > 0 && Contours[0].Capacity <= 256)
        {
            spareContour = Contours[0];
            spareContour.Clear();
        }
        Reset();
        (pool ??= new Stack<RasterPath>(8)).Push(this);
    }
}

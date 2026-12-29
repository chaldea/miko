using System.Numerics;

namespace Miko.Graphics.Default;

internal enum RasterPaintStyle { Fill, Stroke }
internal enum RasterStrokeCap { Butt, Round, Square }
internal enum RasterStrokeJoin { Miter, Round, Bevel }
internal enum RasterClipOperation { Intersect, Difference }
internal enum RasterBlendMode { SrcOver, Src, SrcIn }
internal enum RasterShaderTileMode { Clamp, Repeat, Mirror }
internal enum RasterFilterMode { Nearest, Linear }
internal enum RasterMipmapMode { None, Linear }
internal enum RasterBlurStyle { Normal }
internal enum RasterCanvasSaveLayerRecFlags { None, InitializeWithPrevious }
internal record struct RasterCanvasSaveLayerRec(RasterRect Bounds, RasterPaint Paint,
    RasterImageFilter? Backdrop, RasterCanvasSaveLayerRecFlags Flags);
internal readonly record struct RasterCubicResampler(float B, float C)
{
    public static RasterCubicResampler Mitchell => new(1f / 3, 1f / 3);
}
internal readonly record struct RasterSamplingOptions(RasterFilterMode Filter, RasterMipmapMode Mipmap = default)
{
    public RasterSamplingOptions(RasterCubicResampler cubic) : this(RasterFilterMode.Linear)
        => Prefilter = cubic == RasterCubicResampler.Mitchell;
    internal bool Prefilter { get; }
    public static RasterSamplingOptions Default => default;
}
internal sealed class RasterPaint : IDisposable
{
    public RasterColor Color = new(0, 0, 0);
    public RasterPaintStyle Style;
    public bool EvenOdd;
    public int CoverageSamples = 4;
    public bool IsAntialias { get; set; } = true;
    public float StrokeWidth { get; set; }
    public RasterStrokeCap StrokeCap { get; set; }
    public RasterStrokeJoin StrokeJoin { get; set; }
    public float StrokeMiter { get; set; } = 4;
    public RasterBlendMode BlendMode { get; set; }
    public RasterShader? Shader { get; set; }
    public RasterColorFilter? ColorFilter { get; set; }
    public RasterPathEffect? PathEffect { get; set; }
    public RasterImageFilter? ImageFilter { get; set; }
    public RasterMaskFilter? MaskFilter { get; set; }
    public void Dispose() { }
}
internal sealed record RasterPathEffect(float[] Dash, float Phase) : IDisposable
{
    public static RasterPathEffect? CreateDash(float[] dash, float phase) =>
        dash.Length == 0 || dash.Any(x => x <= 0 || !float.IsFinite(x)) ? null : new(dash, phase);
    public void Dispose() { }
}
internal sealed record RasterMaskFilter(float Sigma) : IDisposable
{
    public static RasterMaskFilter CreateBlur(RasterBlurStyle style, float sigma) => new(sigma);
    public void Dispose() { }
}
internal sealed record RasterColorFilter(RasterColor Color, RasterBlendMode Mode, float[]? Matrix = null) : IDisposable
{
    public static RasterColorFilter CreateBlendMode(RasterColor c, RasterBlendMode mode) => new(c, mode);
    public static RasterColorFilter CreateColorMatrix(float[] m) => new(default, default, m);
    public uint Apply(uint p)
    {
        if (Matrix is not { } m) return Mode == RasterBlendMode.SrcIn ? RasterColor.Scale(Color.Packed, p >> 24) : RasterColor.Over(Color.Packed, p);
        var c = RasterColor.Unpack(p);
        byte Channel(int i) => (byte)Math.Clamp(m[i] * c.Red + m[i + 1] * c.Green + m[i + 2] * c.Blue + m[i + 3] * c.Alpha + 255 * m[i + 4], 0, 255);
        return new RasterColor(Channel(0), Channel(5), Channel(10), Channel(15)).Packed;
    }
    public void Dispose() { }
}
internal sealed record RasterImageFilter(float X, float Y, RasterImageFilter? Input = null, RasterColorFilter? Filter = null,
    float Zoom = 1, RasterColor? Shadow = null, float Dx = 0, float Dy = 0) : IDisposable
{
    public static RasterImageFilter CreateBlur(float x, float y, RasterShaderTileMode tile = default, RasterImageFilter? input = null) => new(x, y, input);
    public static RasterImageFilter CreateColorFilter(RasterColorFilter color, RasterImageFilter? input) => new(0, 0, input, color);
    public static RasterImageFilter CreateMagnifier(RasterRect bounds, float zoom, float inset, RasterSamplingOptions options, RasterImageFilter? input) => new(0, 0, input, Zoom: zoom);
    public static RasterImageFilter CreateDropShadow(float dx, float dy, float x, float y, RasterColor color) => new(x, y, Shadow: color, Dx: dx, Dy: dy);
    public void Dispose() { }
}
internal sealed class RasterShader(Vector2 origin, Vector2 axis, float radius, RasterColor[] colors, float[]? stops, RasterShaderTileMode tile) : IDisposable
{
    public static RasterShader CreateLinearGradient(RasterPoint a, RasterPoint b, RasterColor[] colors, float[]? positions, RasterShaderTileMode tile)
        => new(a, (Vector2)b - (Vector2)a, 0, colors, positions, tile);
    public static RasterShader CreateRadialGradient(RasterPoint a, float r, RasterColor[] colors, float[]? positions, RasterShaderTileMode tile)
        => new(a, default, r, colors, positions, tile);
    internal bool Radial => radius > 0;
    internal int Tile => (int)tile;
    internal Matrix3x2 Coordinates
    {
        get
        {
            var direction = axis / Math.Max(1e-10f, axis.LengthSquared());
            return Matrix3x2.CreateTranslation(-origin) * (Radial ? Matrix3x2.CreateScale(1 / radius)
                : new Matrix3x2(direction.X, 0, direction.Y, 0, 0, 0));
        }
    }
    internal uint[] Ramp()
    {
        var pixels = new uint[256];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = At(i / 255f);
        return pixels;
    }
    public uint Sample(Vector2 point)
    {
        var d = point - origin;
        float t = radius > 0 ? d.Length() / radius : Vector2.Dot(d, axis) / Math.Max(1e-10f, axis.LengthSquared());
        t = tile switch
        {
            RasterShaderTileMode.Repeat => t - MathF.Floor(t),
            RasterShaderTileMode.Mirror => 1 - Math.Abs(t - 2 * MathF.Floor(t / 2) - 1),
            _ => Math.Clamp(t, 0, 1)
        };
        return At(t);
    }
    private uint At(float t)
    {
        float Stop(int i) => stops?[i] ?? (float)i / (colors.Length - 1);
        int j = 1;
        while (j < colors.Length && Stop(j) < t) j++;
        if (j == colors.Length) return colors[^1].Packed;
        float u = Math.Clamp((t - Stop(j - 1)) / Math.Max(1e-8f, Stop(j) - Stop(j - 1)), 0, 1);
        var a = colors[j - 1]; var b = colors[j];
        byte Mix(byte x, byte y) => (byte)(x + (y - x) * u);
        return new RasterColor(Mix(a.Red, b.Red), Mix(a.Green, b.Green), Mix(a.Blue, b.Blue), Mix(a.Alpha, b.Alpha)).Packed;
    }
    public void Dispose() { }
}

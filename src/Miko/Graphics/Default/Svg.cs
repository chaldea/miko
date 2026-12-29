using System.Globalization;
using System.Numerics;
using System.Xml;
using System.Xml.Linq;

namespace Miko.Graphics.Default;

internal ref struct SvgReader(ReadOnlySpan<char> source)
{
    private ReadOnlySpan<char> rest = source;
    public char Peek
    {
        get
        {
            while (!rest.IsEmpty && (char.IsWhiteSpace(rest[0]) || rest[0] == ',')) rest = rest[1..];
            return rest.IsEmpty ? '\0' : rest[0];
        }
    }
    public bool End => Peek == '\0' && rest.IsEmpty;
    public char Take()
    {
        char c = Peek;
        if (c == '\0') throw new FormatException();
        rest = rest[1..];
        return c;
    }
    public float Number()
    {
        _ = Peek;
        int i = 0;
        if (i < rest.Length && rest[i] is '-' or '+') i++;
        while (i < rest.Length && char.IsAsciiDigit(rest[i])) i++;
        if (i < rest.Length && rest[i] == '.')
        {
            i++;
            while (i < rest.Length && char.IsAsciiDigit(rest[i])) i++;
        }
        if (i < rest.Length && rest[i] is 'e' or 'E')
        {
            i++;
            if (i < rest.Length && rest[i] is '-' or '+') i++;
            while (i < rest.Length && char.IsAsciiDigit(rest[i])) i++;
        }
        if (!float.TryParse(rest[..i], NumberStyles.Float, CultureInfo.InvariantCulture, out float n)
            || !float.IsFinite(n) || Math.Abs(n) > 1e7) throw new FormatException();
        rest = rest[i..];
        return n;
    }
    public Vector2 Point() => new(Number(), Number());
}
internal sealed partial class RasterPath
{
    public static RasterPath? ParseSvgPathData(string data, float scale = 1)
    {
        var reader = new SvgReader(data);
        var p = new RasterPath { CurveScale = scale };
        char op = ' ', prev = ' ';
        Vector2 control = default;
        try
        {
            while (!reader.End)
            {
                if (char.IsAsciiLetter(reader.Peek)) op = reader.Take();
                var origin = char.IsAsciiLetterLower(op) ? p.Current : default;
                char cmd = char.ToUpperInvariant(op);
                if (p.IsEmpty && cmd != 'M') return null;
                switch (cmd)
                {
                    case 'M':
                        var start = reader.Point() + origin;
                        p.MoveTo(start.X, start.Y);
                        op = op == 'm' ? 'l' : 'L';
                        break;
                    case 'L':
                        var line = reader.Point() + origin;
                        p.LineTo(line.X, line.Y);
                        break;
                    case 'V': p.LineTo(p.Current.X, reader.Number() + origin.Y); break;
                    case 'H': p.LineTo(reader.Number() + origin.X, p.Current.Y); break;
                    case 'C':
                    case 'S':
                        var a = cmd == 'C' ? reader.Point() + origin : prev is 'C' or 'S' ? 2 * p.Current - control : p.Current;
                        control = reader.Point() + origin;
                        var b = reader.Point() + origin;
                        p.CubicTo(a.X, a.Y, control.X, control.Y, b.X, b.Y);
                        break;
                    case 'Q':
                    case 'T':
                        control = cmd == 'Q' ? reader.Point() + origin : prev is 'Q' or 'T' ? 2 * p.Current - control : p.Current;
                        var end = reader.Point() + origin;
                        p.QuadTo(control.X, control.Y, end.X, end.Y);
                        break;
                    case 'A':
                        var radii = reader.Point();
                        float angle = reader.Number();
                        char large = reader.Take(), cw = reader.Take();
                        if (large is not ('0' or '1') || cw is not ('0' or '1')) return null;
                        p.ArcTo(radii, angle, large == '1' ? RasterPathArcSize.Large : RasterPathArcSize.Small,
                            cw == '1' ? RasterPathDirection.Clockwise : RasterPathDirection.CounterClockwise, reader.Point() + origin);
                        break;
                    case 'Z': p.Close(); op = ' '; break;
                    default: return null;
                }
                prev = cmd;
            }
            return p;
        }
        catch (FormatException) { return null; }
    }
}
// Images can be shared between surfaces. Publish complete contours and keep only
// the finest version so zooming does not reparse path data on every frame.
internal sealed class SvgGeometry(RasterPath initial, Func<float, RasterPath>? refine)
{
    private volatile RasterPath cached = initial;

    public RasterPath ForTransform(RasterMatrix matrix)
    {
        var path = cached;
        if (refine == null) return path;
        // Upper bound on the largest stretch, including skew and nonuniform scale.
        float scale = Math.Max(Math.Abs(matrix.ScaleX), Math.Abs(matrix.ScaleY)) +
                      Math.Max(Math.Abs(matrix.SkewX), Math.Abs(matrix.SkewY));
        if (!(scale > path.CurveScale) || !float.IsFinite(scale)) return path;
        lock (this)
        {
            if (scale > cached.CurveScale)
                cached = refine(MathF.Pow(2, MathF.Ceiling(MathF.Log2(scale))));
            return cached;
        }
    }
}

internal sealed class RasterPicture(RasterRect bounds) : IDisposable
{
    public RasterRect CullRect => bounds;
    internal readonly List<(SvgGeometry Geometry, RasterPaint Paint, RasterMatrix Matrix)> Commands = [];
    public void Dispose() { }
}
internal sealed class RasterSvg : IDisposable
{
    // Horizontal span coverage is exact. 32 vertical samples limit the
    // quantization error on a shallow edge to about four alpha levels.
    private const int SvgCoverageSamples = 32;

    public RasterPicture? Picture { get; private set; }
    public void Load(Stream stream)
    {
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersInDocument = 4 * 1024 * 1024
        });
        var root = XElement.Load(reader);
        if (root.Name.LocalName != "svg") return;
        float x = 0, y = 0, w = Number(root, "width"), h = Number(root, "height");
        if (root.Attribute("viewBox") is { } view)
        {
            var v = new SvgReader(view.Value);
            x = v.Number(); y = v.Number(); w = v.Number(); h = v.Number();
        }
        if (!(w > 0 && h > 0) || w > 32768 || h > 32768 || w * h > 32 * 1024 * 1024) return;
        var picture = new RasterPicture(new(0, 0, w, h));
        ApplyClassStyles(root);
        Visit(root, picture, RasterMatrix.CreateTranslation(-x, -y), "black", "none", 1, 1, 0);
        Picture = picture;
    }
    private static float Number(XElement e, string key, float fallback = 0)
        => e.Attribute(key) is { } a ? new SvgReader(a.Value).Number() : fallback;
    private static RasterColor Color(string value, float opacity)
    {
        string hex = value switch
        {
            "white" => "ffffff",
            "red" => "ff0000",
            "green" => "008000",
            "blue" => "0000ff",
            "transparent" => "00000000",
            _ when value.StartsWith('#') => value[1..],
            _ => "000000"
        };
        if (hex.Length is 3 or 4) hex = string.Concat(hex.Select(c => new string(c, 2)));
        if (hex.Length == 6) hex += "ff";
        uint c = uint.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)((byte)c * Math.Clamp(opacity, 0, 1)));
    }
    // SVG exporters often define a palette in <style> and reference it from
    // multiple paths. Resolve simple .class rules before visiting the tree so
    // a later stylesheet also applies to earlier elements and inherited fills.
    private static void ApplyClassStyles(XElement root)
    {
        ILookup<string, XElement>? elements = null;
        foreach (var style in root.Descendants(root.Name.Namespace + "style"))
        {
            if (style.Attribute("type") is { } type && !type.Value.Equals("text/css", StringComparison.OrdinalIgnoreCase))
                continue;
            elements ??= root.DescendantsAndSelf()
                .Attributes("class")
                .SelectMany(a => a.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries),
                    (a, name) => (Name: name, Element: a.Parent!))
                .ToLookup(item => item.Name, item => item.Element, StringComparer.Ordinal);

            var css = StripComments(style.Value).AsSpan();
            int end;
            while ((end = css.IndexOf('}')) >= 0)
            {
                var rule = css[..end];
                css = css[(end + 1)..];
                int open = rule.IndexOf('{');
                if (open < 0 || rule[(open + 1)..].Contains('{')) continue;
                var declarations = Declarations(rule[(open + 1)..].ToString()).ToArray();
                foreach (var range in rule[..open].Split(','))
                {
                    var selector = rule[range].Trim();
                    if (selector.Length < 2 || selector[0] != '.') continue;
                    foreach (var element in elements[selector[1..].ToString()])
                        foreach (var (name, value) in declarations)
                            element.SetAttributeValue(name, value);
                }
            }
        }
    }

    private static string StripComments(string css)
    {
        int start = css.IndexOf("/*", StringComparison.Ordinal);
        if (start < 0) return css;
        var result = new System.Text.StringBuilder(css.Length);
        int pos = 0;
        while (start >= 0)
        {
            result.Append(css, pos, start - pos);
            int end = css.IndexOf("*/", start + 2, StringComparison.Ordinal);
            if (end < 0) return result.ToString();
            pos = end + 2;
            start = css.IndexOf("/*", pos, StringComparison.Ordinal);
        }
        return result.Append(css, pos, css.Length - pos).ToString();
    }

    private static IEnumerable<(string Name, string Value)> Declarations(string css)
    {
        foreach (var item in css.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = item.IndexOf(':');
            if (colon < 1) continue;
            string name = item[..colon].Trim().ToLowerInvariant();
            string value = item[(colon + 1)..].Trim();
            if (value.Length > 0 && name is "fill" or "stroke" or "stroke-width" or "stroke-linecap"
                or "fill-opacity" or "stroke-opacity" or "opacity" or "fill-rule")
                yield return (name, value);
        }
    }

    private static void Visit(XElement e, RasterPicture picture, RasterMatrix matrix, string fill, string stroke, float width, float alpha, int depth)
    {
        if (depth > 64) throw new FormatException();
        // Inline declarations take precedence over both class rules and attributes.
        if (e.Attribute("style") is { } style)
            foreach (var (name, value) in Declarations(style.Value))
                e.SetAttributeValue(name, value);
        fill = (string?)e.Attribute("fill") ?? fill;
        stroke = (string?)e.Attribute("stroke") ?? stroke;
        width = Number(e, "stroke-width", width);
        alpha *= Number(e, "opacity", 1);
        if (e.Attribute("transform") is { } transform)
        {
            foreach (var op in transform.Value.Split(')', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int i = op.IndexOf('(');
                if (i < 0) continue;
                var n = new SvgReader(op.AsSpan(i + 1));
                float a = n.Number();
                matrix = matrix.PreConcat(op[..i].Trim() switch
                {
                    "translate" => RasterMatrix.CreateTranslation(a, n.End ? 0 : n.Number()),
                    "scale" => RasterMatrix.CreateScale(a, n.End ? a : n.Number()),
                    "rotate" => n.End ? RasterMatrix.CreateRotationDegrees(a) : new(Matrix3x2.CreateRotation(a * MathF.PI / 180, n.Point())),
                    "matrix" => new(new Matrix3x2(a, n.Number(), n.Number(), n.Number(), n.Number(), n.Number())),
                    _ => RasterMatrix.Identity
                });
            }
        }
        var path = new RasterPath();
        Func<float, RasterPath>? refine = null;
        switch (e.Name.LocalName)
        {
            case "svg":
            case "g":
                foreach (var child in e.Elements()) Visit(child, picture, matrix, fill, stroke, width, alpha, depth + 1);
                return;
            case "path":
                string data = (string?)e.Attribute("d") ?? "";
                path = RasterPath.ParseSvgPathData(data);
                if (path == null) return;
                if (data.AsSpan().ContainsAny("AaCcQqSsTt"))
                    refine = scale => RasterPath.ParseSvgPathData(data, scale)!;
                break;
            case "polygon":
            case "polyline":
                var points = new SvgReader((string?)e.Attribute("points"));
                while (!points.End)
                    if (path.IsEmpty) path.MoveTo(points.Number(), points.Number());
                    else path.LineTo(points.Number(), points.Number());
                if (e.Name.LocalName == "polygon") path.Close();
                break;
            case "rect":
                float corner = Number(e, "rx");
                var rect = new RasterRoundRect(RasterRect.Create(Number(e, "x"), Number(e, "y"),
                    Number(e, "width"), Number(e, "height")), corner);
                path.AddRoundRect(rect);
                if (corner > 0) refine = scale =>
                {
                    var rounded = new RasterPath { CurveScale = scale };
                    rounded.AddRoundRect(rect);
                    return rounded;
                };
                break;
            case "line":
                path.MoveTo(Number(e, "x1"), Number(e, "y1")); path.LineTo(Number(e, "x2"), Number(e, "y2"));
                break;
            case "circle":
            case "ellipse":
                float cx = Number(e, "cx"), cy = Number(e, "cy"), r = Number(e, "r"), rx = Number(e, "rx", r), ry = Number(e, "ry", r);
                var bounds = new RasterRect(cx - rx, cy - ry, cx + rx, cy + ry);
                refine = scale =>
                {
                    var oval = new RasterPath { CurveScale = scale };
                    oval.ArcTo(bounds, 0, 360, true);
                    oval.Close();
                    return oval;
                };
                path = refine(1);
                break;
            default: return;
        }
        var geometry = new SvgGeometry(path, refine);
        if (fill != "none") picture.Commands.Add((geometry, new()
        {
            CoverageSamples = SvgCoverageSamples,
            EvenOdd = (string?)e.Attribute("fill-rule") == "evenodd",
            Color = Color(fill, alpha * Number(e, "fill-opacity", 1))
        }, matrix));
        if (stroke != "none" && width > 0) picture.Commands.Add((geometry, new()
        {
            CoverageSamples = SvgCoverageSamples,
            Style = RasterPaintStyle.Stroke,
            StrokeWidth = width,
            Color = Color(stroke, alpha * Number(e, "stroke-opacity", 1)),
            StrokeCap = (string?)e.Attribute("stroke-linecap") == "round" ? RasterStrokeCap.Round : RasterStrokeCap.Butt
        }, matrix));
    }
    public void Dispose() { }
}
internal sealed partial class RasterCanvas
{
    // SVG paints belong to immutable commands. Refinement changes CurveScale.
    // Keep the full, untinted coverage on the device so a new Metal drawable,
    // damage clip or integer scroll offset can reuse it on the next frame.
    internal readonly record struct SvgMaskKey(RasterPaint Style, float CurveScale, Matrix3x2 Transform);
    internal readonly record struct SvgTile(byte[] Coverage, RasterRect Bounds);

    private void DrawGpuSvg(RasterPath path, RasterPaint style, RasterColorFilter? tint, bool multipart)
    {
        if (path.IsEmpty || state.Clip.Width <= 0 || state.Clip.Height <= 0) return;
        var transform = state.Matrix.Value;
        float dx = MathF.Floor(transform.M31), dy = MathF.Floor(transform.M32);
        transform.M31 -= dx;
        transform.M32 -= dy;
        var key = new SvgMaskKey(style, path.CurveScale, transform);
        if (!gpu!.TryGetSvgMask(key, out var tile))
        {
            if (style.Style == RasterPaintStyle.Stroke) path = Stroke(path, style);
            path.GetTightBounds(out var local);
            var bounds = Outset(state.Matrix.MapRect(local), 0);
            var visible = bounds.Intersect(state.Clip);
            if (!(visible.Width > 0 && visible.Height > 0) || !state.Matrix.TryInvert(out _)) return;
            // Large illustrations keep the normal damage-limited path.
            if (bounds.Width > 512 || bounds.Height > 512)
            {
                DrawGpuPath(path, SvgBrush(style, tint));
                return;
            }
            int w = (int)bounds.Width, h = (int)bounds.Height;
            var coverage = new byte[w * h];
            var clip = state.Clip;
            state.Clip = bounds;
            Scan(path, style, new Mask(coverage, (int)bounds.Left, (int)bounds.Top, w, h, false, null));
            state.Clip = clip;
            tile = new(coverage, RasterRect.Create(bounds.Left - dx, bounds.Top - dy, w, h));
            gpu.CacheSvgMask(key, tile);
        }
        var r = tile.Bounds;
        int width = (int)r.Width, height = (int)r.Height;
        var rect = RasterRect.Create(r.Left + dx, r.Top + dy, width, height);
        var area = rect.Intersect(state.Clip);
        if (area.Width <= 0 || area.Height <= 0) return;
        uint color = style.Color.Packed;
        if (tint != null) color = RasterColor.Unpack(tint.Apply(color)).Packed;
        // Small multipart icons share the existing single-channel glyph atlas.
        // Consecutive commands can then be submitted as one batch.
        if (multipart && width <= 96 && height <= 96)
        {
            var atlas = gpu.Glyph(tile.Coverage, width, height, out var uv);
            DrawGpu(GpuDevice.Rect(rect), area, color, GpuMode.Glyph, atlas, uv, nearest: true);
        }
        else
        {
            state.Mask = new Mask(tile.Coverage, (int)rect.Left, (int)rect.Top, width, height, false, state.Mask);
            DrawGpu(GpuDevice.Rect(area), area, color, GpuMode.Solid);
        }
    }

    private static RasterPaint SvgBrush(RasterPaint style, RasterColorFilter? tint) => tint == null ? style : new()
    {
        Color = RasterColor.Unpack(tint.Apply(style.Color.Packed)),
        CoverageSamples = style.CoverageSamples,
        Style = style.Style,
        EvenOdd = style.EvenOdd,
        StrokeWidth = style.StrokeWidth,
        StrokeCap = style.StrokeCap
    };

    public void DrawPicture(RasterPicture picture, RasterPaint? paint = null)
    {
        foreach (var (geometry, style, matrix) in picture.Commands)
        {
            Save();
            try
            {
                Concat(matrix);
                var path = geometry.ForTransform(state.Matrix);
                if (gpu != null) DrawGpuSvg(path, style, paint?.ColorFilter, picture.Commands.Count > 1);
                else DrawPath(path, SvgBrush(style, paint?.ColorFilter));
            }
            finally { Restore(); }
        }
    }
}

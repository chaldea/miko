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
    public static RasterPath? ParseSvgPathData(string data)
    {
        var reader = new SvgReader(data);
        var p = new RasterPath();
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
internal sealed class RasterPicture(RasterRect bounds) : IDisposable
{
    public RasterRect CullRect => bounds;
    internal readonly List<(RasterPath Path, RasterPaint Paint, RasterMatrix Matrix)> Commands = [];
    public void Dispose() { }
}
internal sealed class RasterSvg : IDisposable
{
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
    private static void Visit(XElement e, RasterPicture picture, RasterMatrix matrix, string fill, string stroke, float width, float alpha, int depth)
    {
        if (depth > 64) throw new FormatException();
        // Ionicons uses inline CSS for presentation, including "fill:none" on outlines.
        // Inline declarations override presentation attributes on the same element.
        if (e.Attribute("style") is { } style)
        {
            foreach (var item in style.Value.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = item.IndexOf(':');
                if (colon < 1) continue;
                string name = item[..colon].Trim().ToLowerInvariant();
                string value = item[(colon + 1)..].Trim();
                if (value.Length > 0 && name is "fill" or "stroke" or "stroke-width" or "stroke-linecap"
                    or "fill-opacity" or "stroke-opacity" or "opacity" or "fill-rule")
                    e.SetAttributeValue(name, value);
            }
        }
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
        switch (e.Name.LocalName)
        {
            case "svg":
            case "g":
                foreach (var child in e.Elements()) Visit(child, picture, matrix, fill, stroke, width, alpha, depth + 1);
                return;
            case "path":
                path = RasterPath.ParseSvgPathData((string?)e.Attribute("d") ?? "");
                if (path == null) return;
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
                path.AddRoundRect(new(RasterRect.Create(Number(e, "x"), Number(e, "y"), Number(e, "width"), Number(e, "height")), Number(e, "rx")));
                break;
            case "line":
                path.MoveTo(Number(e, "x1"), Number(e, "y1")); path.LineTo(Number(e, "x2"), Number(e, "y2"));
                break;
            case "circle":
            case "ellipse":
                float cx = Number(e, "cx"), cy = Number(e, "cy"), r = Number(e, "r"), rx = Number(e, "rx", r), ry = Number(e, "ry", r);
                path.ArcTo(new(cx - rx, cy - ry, cx + rx, cy + ry), 0, 360, true);
                path.Close();
                break;
            default: return;
        }
        if (fill != "none") picture.Commands.Add((path, new() { EvenOdd = (string?)e.Attribute("fill-rule") == "evenodd", Color = Color(fill, alpha * Number(e, "fill-opacity", 1)) }, matrix));
        if (stroke != "none" && width > 0) picture.Commands.Add((path, new()
        {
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
    public void DrawPicture(RasterPicture picture, RasterPaint? paint = null)
    {
        foreach (var (path, style, matrix) in picture.Commands)
        {
            Save();
            try
            {
                Concat(matrix);
                var brush = paint?.ColorFilter is { } tint ? new RasterPaint
                {
                    Color = RasterColor.Unpack(tint.Apply(style.Color.Packed)),
                    Style = style.Style,
                    EvenOdd = style.EvenOdd,
                    StrokeWidth = style.StrokeWidth,
                    StrokeCap = style.StrokeCap
                } : style;
                DrawPath(path, brush);
            }
            finally { Restore(); }
        }
    }
}

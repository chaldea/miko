global using SkiaSharp;
global using TextComplexity = Miko.Text.TextComplexity;
global using Miko.Graphics.Skia.Rendering;
global using UnicodeScript = Miko.Fonts.UnicodeScript;
using Miko.Common;

namespace Miko.Graphics.Skia;

internal static class Conversions
{
    internal static SKColor ToSKColor(this Color c) => new(c.R, c.G, c.B, c.A);
    internal static SKRect ToSKRect(this RectF r) => new(r.X, r.Y, r.Right, r.Bottom);
}

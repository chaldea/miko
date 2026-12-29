using System.Collections.Concurrent;
using Miko.Common;
using Registry = Miko.Fonts.FontManager;

namespace Miko.Graphics.Skia.Fonts;

internal sealed class FontManager
{
    internal static readonly FontManager Instance = new();
    private readonly ConcurrentDictionary<(string, FontWeight), SKTypeface?> _faces = new();
    private static readonly ConcurrentDictionary<(SKTypeface, int), bool> Glyphs = new();

    private FontManager()
    {
        Registry.FontsChanged += () =>
        {
            _faces.Clear();
            Glyphs.Clear();
            FontFallbackResolver.ClearCache();
            Text.TextShaping.ClearCache();
            Rendering.Painter.ClearFontCache();
        };
    }

    internal List<string> DefaultFallbackChain => Registry.Instance.DefaultFallbackChain;
    internal List<string> ParseFontFamilyChain(string family) => Registry.Instance.ParseFontFamilyChain(family);

    internal SKTypeface GetTypeface(string family, FontWeight weight)
    {
        foreach (var name in ParseFontFamilyChain(family))
            if (MatchTypeface(name, weight) is { } face) return face;
        return SKTypeface.Default;
    }

    internal SKTypeface? MatchTypeface(string family, FontWeight weight) =>
        _faces.GetOrAdd((family, weight), static key =>
        {
            var (name, weight) = key;
            if (Registry.Instance.RegisteredFace(name, weight) is { } registered)
            {
                using var stream = registered.OpenStream();
                return SKTypeface.FromStream(stream);
            }
            using var style = new SKFontStyle((int)weight, (int)SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
            return SKFontManager.Default.MatchFamily(name, style);
        });

    internal static bool ContainsGlyph(SKTypeface face, int codepoint) =>
        Glyphs.GetOrAdd((face, codepoint), static key =>
        {
            using var font = new SKFont(key.Item1);
            return font.GetGlyph(key.Item2) != 0;
        });
}

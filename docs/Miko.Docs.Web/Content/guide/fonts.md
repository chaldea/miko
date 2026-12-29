# Fonts & Text

Miko resolves fonts for each run of text. You can combine system fonts with
fonts bundled in your app. The built-in renderer reads font data and measures
glyphs in C#.

## Specifying fonts in styles

`FontFamily` accepts a comma-separated list, just like CSS. The families are tried in
order, and any glyph missing from the first family falls back to the next:

```csharp
new Style
{
    FontFamily = "Inter, Microsoft YaHei, Arial",
    FontSize = Length.Px(14),
    FontWeight = FontWeight.SemiBold
};
```

This is what makes mixed Latin/CJK text render correctly: a Latin font for the Latin runs
and a CJK font for the CJK runs, resolved per character.

## Font fallback

Miko tries the requested families in order, looking for a font with a glyph for
the character. It then tries `FontManager.DefaultFallbackChain`.

```text
Arial → Segoe UI → Microsoft YaHei → SimSun → MS Gothic → Malgun Gothic → sans-serif
```

The list contains family names. Actual coverage depends on the fonts registered by
the app and the system fonts available to the renderer. For example, on macOS the
built-in renderer looks for PingFang in system font folders and versioned font assets.
If it cannot load PingFang, it tries Hiragino Sans GB and then STHeiti Light.

For consistent coverage across devices, especially in the browser, bundle a font
that contains the characters you need and include its registered family in `FontFamily`.
Combining marks, variation selectors and joined emoji stay with the base character,
so choose a font that covers the whole sequence.

## Complex scripts and right-to-left text

The built-in renderer orders mixed-direction text using the Unicode Bidirectional
Algorithm and maps characters to glyphs. For scripts that need contextual shaping,
the [optional Skia provider](../engine/drawing.md#choosing-a-graphics-provider)
uses HarfBuzz. See [Localization & Right-to-Left](./localization.md#complex-scripts)
for details.

## Registering custom fonts

`FontManager` is a singleton. Register a custom family from a file, a byte array, or a
stream, then use its name in any `FontFamily`:

```csharp
using Miko.Fonts;

// From a file path
FontManager.Instance.RegisterFont("MyFont", "/path/to/font.woff2");

// From bytes
byte[] data = File.ReadAllBytes("font.ttf");
FontManager.Instance.RegisterFont("MyFont", data);

// From a stream
using var stream = File.OpenRead("font.otf");
FontManager.Instance.RegisterFont("MyFont", stream);
```

You can register **TTF, OTF, WOFF and WOFF2** files. Miko decompresses WOFF and
WOFF2 data before loading the font.

## Registering fonts via the app builder

When building an app, prefer the `UseFonts` builder, which registers fonts from embedded
assembly resources:

```csharp
using System.Reflection;
using Miko.Hosting;

builder.UseFonts(fonts =>
{
    fonts.AddResource(
        familyName: "Inter",
        assembly: Assembly.GetExecutingAssembly(),
        resourceName: "MyApp.Resources.Fonts.Inter.woff2");
});
```

Mark the font file as an embedded resource in your project so the resource name resolves
at runtime, then reference `"Inter"` from your styles.

## Text measurement

During [layout](./layout.md), Miko uses font metrics and glyph advances to
calculate line height, wrapping and box sizes. A change of fallback font can
change where a line wraps.

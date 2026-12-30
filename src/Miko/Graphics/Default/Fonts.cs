using System.Runtime.CompilerServices;
using System.Collections.Concurrent;
using System.Numerics;
using System.Text;

namespace Miko.Graphics.Default;

internal enum RasterFontStyleWeight { Normal = 400 }
internal enum RasterFontStyleWidth { Normal = 5 }
internal enum RasterFontStyleSlant { Upright, Italic }
internal enum RasterFontEdging { SubpixelAntialias }
internal enum RasterFontHinting { Normal }
internal enum RasterTextAlign { Left }
internal sealed record RasterFontStyle(int Weight, int Width, RasterFontStyleSlant Slant) : IDisposable
{
    public void Dispose() { }
}
internal sealed class RasterFontManager
{
    public static RasterFontManager Default { get; } = new();
    // PingFang.ttc may start with HK, which lacks some simplified characters.
    // Keep its coverage and load SC only on a miss, once per process.
    private readonly Lazy<RasterTypeface?> simplified;
    private RasterFontManager()
    {
        simplified = new(() => cjk.Value?.FindCollectionFace("PingFangSC-Regular"));
    }

    private static RasterTypeface? Load(params string[] files)
    {
        foreach (string file in files)
        {
            if (!File.Exists(file)) continue;
            try
            {
                using var stream = File.OpenRead(file);
                if (LoadSystemFont(stream) is { } face) return face;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    private static RasterTypeface? LoadSystemFont(FileStream stream)
    {
        // Mapping setup costs more than the copy for small faces on a cold runtime.
        const int mapThreshold = 8 * 1024 * 1024;
        if (OperatingSystem.IsBrowser() || stream.Length < mapThreshold)
            return RasterTypeface.FromStream(stream);
        if (stream.Length > int.MaxValue) return null;

        MappedFontFile mapping;
        try { mapping = new(stream); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            stream.Position = 0;
            return RasterTypeface.FromStream(stream);
        }

        // A valid face is rooted by the singleton font manager. Release failed probes here.
        RasterTypeface? face = null;
        try { return face = RasterTypeface.FromOwnedBytes(mapping.Bytes); }
        finally { if (face == null) ((IDisposable)mapping).Dispose(); }
    }

    private static RasterTypeface Embedded()
    {
        using var input = typeof(RasterFontManager).Assembly.GetManifestResourceStream("Inter-Latin.ttf")!;
        return RasterTypeface.FromStream(input)!;
    }
    private static string WindowsFont(string name) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), name);
    public RasterTypeface Primary { get; } = Load("/system/fonts/Roboto-Regular.ttf", "/system/fonts/HarmonyOS_Sans.ttf",
        "/System/Library/Fonts/SFNS.ttf", "/System/Library/Fonts/CoreUI/SFUI.ttf", WindowsFont("segoeui.ttf"),
        "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf") ?? Embedded();
    private readonly Lazy<RasterTypeface?> arial = new(() => Load("/System/Library/Fonts/Supplemental/Arial.ttf",
        WindowsFont("arial.ttf"), "/usr/share/fonts/truetype/msttcorefonts/Arial.ttf"));
    private readonly Lazy<RasterTypeface?> bold = new(() => Load("/system/fonts/Roboto-Bold.ttf", WindowsFont("segoeuib.ttf"),
        "/System/Library/Fonts/Supplemental/Arial Bold.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"));
    private readonly Lazy<RasterTypeface?> symbols = new(() => Load("/system/fonts/NotoSansSymbols-Regular-Subsetted.ttf",
        "/system/fonts/NotoSansSymbols-Regular.ttf", "/System/Library/Fonts/Apple Symbols.ttf",
        "/System/Library/Fonts/Core/Apple Symbols.ttf", WindowsFont("seguisym.ttf"), "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"));
    // iOS stores system fonts in versioned assets. Ask the host for the location only
    // when a glyph actually needs the fallback, and parse the returned file in C#.
    internal static Func<string?>? ResolvePingFang { get; set; }

    internal static RasterTypeface? LoadAppleCjk(string library)
    {
        string fonts = Path.Combine(library, "Fonts");
        var face = Load(Path.Combine(fonts, "PingFang.ttc"), Path.Combine(fonts, "LanguageSupport", "PingFang.ttc"),
            Path.Combine(fonts, "Cache", "PingFang.ttc"), Path.Combine(fonts, "Core", "PingFang.ttc"));
        if (face != null) return face;
        if (OperatingSystem.IsIOS() && ResolvePingFang?.Invoke() is { } path && Load(path) is { } resolved)
            return resolved;

        // The MobileAsset font directory version changes with the OS. Search only
        // font assets, and keep working when an asset is missing or inaccessible.
        string assets = Path.Combine(library, "AssetsV2");
        try
        {
            if (Directory.Exists(assets))
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
                foreach (var folder in Directory.EnumerateDirectories(assets, "com_apple_MobileAsset_Font*"))
                {
                    foreach (var file in Directory.EnumerateFiles(folder, "PingFang.ttc", options))
                        if (Load(file) is { } asset) return asset;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        return Load(Path.Combine(fonts, "Hiragino Sans GB.ttc"), Path.Combine(fonts, "STHeiti Light.ttc"));
    }

    private readonly Lazy<RasterTypeface?> cjk = new(() => OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()
        ? LoadAppleCjk("/System/Library")
        : Load("/system/fonts/HarmonyOS_Sans_SC.ttf", WindowsFont("msyh.ttc"),
            "/usr/share/fonts/truetype/wqy/wqy-zenhei.ttc", "/system/fonts/NotoSansCJK-Regular.ttc",
            "/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc", "/system/fonts/DroidSansFallback.ttf"));
    public RasterTypeface? MatchFamily(string family, RasterFontStyle style)
    {
        if (style.Weight < 600 && family.Equals("Arial", StringComparison.OrdinalIgnoreCase))
            return arial.Value ?? Primary;
        if (family.Contains("PingFang") || family.Contains("YaHei")) return cjk.Value;
        if (!family.Equals(Primary.FamilyName, StringComparison.OrdinalIgnoreCase) &&
            family.ToLowerInvariant() is not ("system-ui" or "arial" or "sans-serif" or "helvetica" or "roboto" or "segoe ui" or "default"))
            return null;
        return style.Weight >= 600 ? bold.Value ?? Primary : Primary;
    }
    public RasterTypeface? MatchCharacter(string? family, RasterFontStyleWeight weight, RasterFontStyleWidth width,
        RasterFontStyleSlant slant, string[]? languages, int code)
    {
        if (Primary.Glyph(code) != 0) return Primary;
        if (cjk.Value is { } face && face.Glyph(code) != 0) return face;
        if (code is >= 0x2190 and <= 0x2bff && symbols.Value is { } symbol && symbol.Glyph(code) != 0)
            return symbol;
        if ((OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()) &&
            simplified.Value is { } sc && sc.Glyph(code) != 0) return sc;
        return null;
    }
}
internal sealed class RasterFont(RasterTypeface face, float size = 12) : IDisposable
{
    public bool Subpixel { get; init; }
    public bool LinearMetrics { get; init; }
    public RasterFontEdging Edging { get; init; }
    public RasterFontHinting Hinting { get; init; }
    private readonly float scale = size / face.UnitsPerEm;
    public (float Ascent, float Descent) Metrics => (-face.Ascent * scale, -face.Descent * scale);
    public ushort GetGlyph(int code) => face.Glyph(code);
    public ushort[] GetGlyphs(ReadOnlySpan<char> text)
    {
        var ids = new ushort[text.Length];
        int i = 0;
        foreach (var rune in text.EnumerateRunes()) ids[i++] = GetGlyph(rune.Value);
        return i == ids.Length ? ids : ids[..i];
    }
    public float Advance(ushort id) => face.Advance(id) * scale;
    public float[] GetGlyphWidths(ushort[] ids, RasterPaint paint) => Array.ConvertAll(ids, Advance);
    public float MeasureText(ReadOnlySpan<char> text, RasterPaint? paint = null)
    {
        float advance = 0;
        foreach (var rune in text.EnumerateRunes()) advance += Advance(GetGlyph(rune.Value));
        return advance;
    }
    private readonly ConcurrentDictionary<ushort, RasterPath> outlines = new();
    private readonly ConcurrentDictionary<(ushort, float), GlyphMask> masks = new();
    public RasterPath Outline(ushort id)
    {
        if (outlines.TryGetValue(id, out var path)) return path;
        if (outlines.Count >= 1024) outlines.Clear();
        return outlines[id] = face.Outline(id, scale);
    }
    public GlyphMask? Mask(ushort id, float factor)
    {
        if (masks.TryGetValue((id, factor), out var mask)) return mask;
        var path = Outline(id);
        path.GetTightBounds(out var r);
        int x = (int)Math.Floor(r.Left * factor), y = (int)Math.Floor(r.Top * factor);
        int w = (int)Math.Ceiling(r.Right * factor) - x, h = (int)Math.Ceiling(r.Bottom * factor) - y;
        if (w <= 0 || h <= 0)
        {
            if (masks.Count >= 1024) masks.Clear();
            return masks[(id, factor)] = GlyphMask.Empty;
        }
        if (w > 128 || h > 128) return null;
        var coverage = RasterCanvas.GlyphCoverage(path, x, y, w, h, factor);
        if (masks.Count >= 1024) masks.Clear();
        return masks[(id, factor)] = new(x, y, w, h, coverage);
    }
    public void Dispose() { }
}
internal sealed record GlyphMask(int X, int Y, int Width, int Height, byte[] Data)
{
    internal static readonly GlyphMask Empty = new(0, 0, 0, 0, []);

    // Sparse coordinates avoid processing the empty counters and margins of small glyphs.
    // A packed entry is [row:8][column:8][coverage:8]. Large masks keep just the dense plane.
    internal readonly int[]? Ink = Pack(Data, Width);
    private static int[]? Pack(byte[] data, int width)
    {
        if (data.Length is 0 or > 1024) return null;
        int count = data.Length - data.AsSpan().Count((byte)0);
        if (count > data.Length * 3 / 4) return null;
        var ink = new int[count];
        int n = 0;
        for (int i = 0; i < data.Length; i++)
            if (data[i] != 0) ink[n++] = (i / width << 16) | (i % width << 8) | data[i];
        return ink;
    }
}
internal sealed class RasterTextBlob : IDisposable
{
    public readonly List<(ushort[] Ids, RasterFont Font, RasterPoint[] Positions)> Runs = [];
    public void Dispose() { }
}
internal sealed class RasterTextBlobBuilder : IDisposable
{
    private readonly RasterTextBlob blob = new();
    public void AddPositionedRun(ushort[] ids, RasterFont font, RasterPoint[] positions) => blob.Runs.Add((ids, font, positions));
    public RasterTextBlob Build() => blob;
    public void Dispose() { }
}
internal sealed partial class RasterCanvas
{
    // Cold glyphs only need alpha. Scan directly into the cached mask and
    // avoid materializing a temporary RGBA buffer and extracting it again.
    private RasterCanvas(Mask mask)
    {
        rootBuffer = new Buffer { Width = mask.Width, Height = mask.Height };
        state = new(rootBuffer, RasterMatrix.Identity, new(0, 0, mask.Width, mask.Height), null);
    }

    internal static byte[] GlyphCoverage(RasterPath path, int x, int y, int width, int height, float factor)
    {
        var mask = new Mask(new byte[width * height], 0, 0, width, height, false, null);
        using var canvas = new RasterCanvas(mask);
        canvas.Translate(-x, -y);
        canvas.Scale(factor);
        canvas.Scan(path, new(), mask);
        return mask.Coverage;
    }

    public void DrawText(string text, float x, float y, RasterTextAlign align, RasterFont font, RasterPaint paint)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            ushort id = font.GetGlyph(rune.Value);
            DrawGlyph(id, x, y, font, paint);
            x += font.Advance(id);
        }
    }
    public void DrawText(RasterTextBlob blob, float x, float y, RasterPaint paint)
    {
        foreach (var (ids, font, positions) in blob.Runs)
            for (int i = 0; i < ids.Length; i++) DrawGlyph(ids[i], x + positions[i].X, y + positions[i].Y, font, paint);
    }
    // A run shares one foreground color. Compute the 256 premultiplied colors once
    // instead of multiplying all channels at each covered glyph pixel.
    private readonly uint[] textColors = new uint[256];
    private uint textColor;
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void DrawGlyph(ushort id, float x, float y, RasterFont font, RasterPaint paint)
    {
        var m = state.Matrix;
        if (AxisAligned && m.ScaleX == m.ScaleY && m.ScaleX > 0 && paint.Style == RasterPaintStyle.Fill &&
            paint.Shader == null && paint.ImageFilter == null && font.Mask(id, m.ScaleX) is { } glyph)
        {
            if (glyph.Width == 0) return;
            int left = (int)MathF.Round(x * m.ScaleX + m.TransX) + glyph.X, top = (int)MathF.Round(y * m.ScaleY + m.TransY) + glyph.Y;
            var bounds = state.Clip.Intersect(RasterRect.Create(left, top, glyph.Width, glyph.Height));
            uint color = paint.Color.Packed;
            int width = (int)bounds.Width;
            if (width <= 0 || bounds.Height <= 0) return;
            if (gpu != null)
            {
                var atlas = gpu.Glyph(glyph.Data, glyph.Width, glyph.Height, out var uv);
                DrawGpu(new(glyph.Width, 0, 0, glyph.Height, left, top), bounds, color, GpuMode.Glyph, atlas, uv, nearest: true);
                return;
            }
            if (textColor != color)
            {
                for (uint i = 0; i < 256; i++) textColors[i] = RasterColor.Scale(color, i);
                textColor = color;
            }
            if (state.Mask == null && width == glyph.Width && bounds.Height == glyph.Height && glyph.Ink is { } ink)
            {
                int origin = state.Buffer.Index(left, top);
                var pixels = state.Buffer.Data;
                int stride = state.Buffer.Width;
                foreach (int entry in ink)
                {
                    int index = origin + (entry >> 16) * stride + ((entry >> 8) & 255);
                    uint source = textColors[entry & 255];
                    pixels[index] = RasterColor.Over(source, pixels[index]);
                }
                return;
            }
            for (int v = (int)bounds.Top; v < bounds.Bottom; v++)
            {
                int u = (int)bounds.Left;
                var coverage = glyph.Data.AsSpan((v - top) * glyph.Width + u - left, width);
                int index = state.Buffer.Index(u, v);
                if (state.Mask == null || state.Mask.Covers(u, v, width))
                {
                    var row = state.Buffer.Data.AsSpan(index, width);
                    for (int i = 0; i < coverage.Length; i++)
                    {
                        uint a = coverage[i];
                        if (a == 0) continue;
                        if (a == 255 && color >= 0xff000000) row[i] = color;
                        else row[i] = RasterColor.Over(textColors[a], row[i]);
                    }
                }
                else for (int i = 0; i < coverage.Length; i++)
                    if (coverage[i] != 0) Put(index + i, u + i, v, textColors[coverage[i]]);
            }
            return;
        }
        Translate(x, y);
        try { DrawPath(font.Outline(id), paint); }
        finally { state.Matrix = m; }
    }
}

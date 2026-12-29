using System.Collections.Concurrent;
using System.Globalization;
using Miko.Common;

#if MIKO_MANAGED
namespace Miko.Fonts;
#else
namespace Miko.Graphics.Skia.Fonts;
#endif

/// <summary>
/// Resolves font fallback for text rendering, especially for mixed-script text
/// </summary>
#if MIKO_MANAGED
public
#else
internal
#endif
class FontFallbackResolver
{
    /// <summary>
    /// 分段结果缓存键。分段是 (文本, 字体族链, 字重) 的纯函数——与
    /// <see cref="Utils.TextMeasurer"/> 的 <c>MeasureKey</c> 同款内容寻址。
    /// </summary>
    private readonly record struct RunKey(string Text, string FontFamily, FontWeight Weight);

    /// <summary>
    /// 分段结果缓存。<see cref="ResolveTextRuns"/> 逐字符解析回退字体，绘制路径上
    /// 每个文本节点每帧都要走一遍（ISSUE-144：Android 上 45 个文本节点占掉 28–41ms）。
    /// 结果只取决于键里那三项，故可跨帧、跨元素、跨线程复用。
    ///
    /// <para>进程级静态，与 <see cref="FontManager.Instance"/> 的字形缓存及
    /// <see cref="Utils.TextMeasurer"/> 的度量缓存同一模型：内容寻址使共享既正确又划算。
    /// 字体注册/注销会改变分段结果，由 <see cref="Clear"/> 在
    /// <see cref="FontManager"/> 失效字形缓存的同一处一并清空。</para>
    /// </summary>
    private static readonly ConcurrentDictionary<RunKey, IReadOnlyList<TextRun>> _runCache = new();

    /// <summary>缓存容量上限，超限时整体清空（对齐 <see cref="Utils.TextMeasurer"/> 的做法）。</summary>
    private const int MaxCacheEntries = 4096;

    private static readonly IReadOnlyList<TextRun> EmptyRuns = Array.Empty<TextRun>();

    private readonly FontManager _fontManager;

    public FontFallbackResolver(FontManager fontManager)
    {
        _fontManager = fontManager;
    }

    /// <summary>
    /// 丢弃分段缓存。字体注册表变化会改变回退解析结果，使已缓存的分段失效。
    /// 由 <see cref="FontManager"/> 在清除字形/度量缓存的同一处调用。
    /// </summary>
    public static void ClearCache() => _runCache.Clear();

    /// <summary>
    /// Segment text into runs, each with an appropriate font
    /// </summary>
    public IReadOnlyList<TextRun> ResolveTextRuns(string text, string fontFamily, FontWeight weight)
    {
        if (string.IsNullOrEmpty(text))
        {
            return EmptyRuns;
        }

        var key = new RunKey(text, fontFamily, weight);
        if (_runCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var runs = ResolveTextRunsUncached(text, fontFamily, weight);

        if (_runCache.Count >= MaxCacheEntries)
        {
            _runCache.Clear();
        }
        _runCache[key] = runs;

        return runs;
    }

    private IReadOnlyList<TextRun> ResolveTextRunsUncached(string text, string fontFamily, FontWeight weight)
    {
        var fallbackChain = _fontManager.ParseFontFamilyChain(fontFamily);
        var runs = new List<TextRun>();

        int runStart = 0;
        int previousCodePoint = -1;
        SKTypeface? currentTypeface = null;

        // Per code point, not per UTF-16 unit: the two halves of a surrogate pair resolved separately
        // never match a font (ISSUE-157). A character that continues the previous one (combining
        // mark, joiner, variation selector, emoji modifier) stays in its font, so a cluster is never
        // split across fonts — the shaper could not attach the mark to its base otherwise. The code
        // point after a ZWJ belongs to that cluster too; resolving it independently can return a new
        // SKTypeface instance for the same family and prevent the emoji ligature from shaping.
        for (int i = 0; i < text.Length;)
        {
            int codePoint = char.IsSurrogatePair(text, i) ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i];
            int width = codePoint > 0xFFFF ? 2 : 1;

            SKTypeface? typeface = currentTypeface != null &&
                (IsClusterContinuation(codePoint) || previousCodePoint == 0x200D)
                ? currentTypeface
                : ResolveFont(codePoint, fallbackChain, weight);

            // If typeface changed, start a new run
            if (currentTypeface != null && typeface != currentTypeface)
            {
                runs.Add(new TextRun(
                    text.Substring(runStart, i - runStart),
                    runStart,
                    i - runStart,
                    currentTypeface
                ));
                runStart = i;
            }

            currentTypeface = typeface;
            previousCodePoint = codePoint;
            i += width;
        }

        // Add final run
        if (runStart < text.Length && currentTypeface != null)
        {
            runs.Add(new TextRun(
                text.Substring(runStart),
                runStart,
                text.Length - runStart,
                currentTypeface
            ));
        }

        return runs;
    }

    /// <summary>
    /// Whether a code point belongs to the cluster of the character before it, so it must be drawn
    /// with the same font: combining marks (including variation selectors), ZWJ / ZWNJ, emoji
    /// modifiers and tag characters.
    /// </summary>
    internal static bool IsClusterContinuation(int codePoint)
    {
        if (codePoint is 0x200C or 0x200D) return true;
        if (codePoint is >= 0x1F3FB and <= 0x1F3FF) return true; // emoji skin-tone modifiers
        if (codePoint is >= 0xE0020 and <= 0xE007F) return true; // tag characters (subdivision flags)
        var category = CharUnicodeInfo.GetUnicodeCategory(codePoint);
        return category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.EnclosingMark;
    }

    /// <summary>
    /// Get the best font for a specific character from the fallback chain
    /// </summary>
    internal SKTypeface? ResolveFont(char character, List<string> fallbackChain, FontWeight weight)
        => ResolveFont((int)character, fallbackChain, weight);

    /// <summary>
    /// Get the best font for a code point (BMP or supplementary) from the fallback chain
    /// </summary>
    internal SKTypeface? ResolveFont(int character, List<string> fallbackChain, FontWeight weight)
    {
        // Try each font in the fallback chain
        foreach (var familyName in fallbackChain)
        {
            var typeface = _fontManager.MatchTypeface(familyName, weight);
            if (typeface != null && FontManager.ContainsGlyph(typeface, character))
            {
                return typeface;
            }
        }

        // Try default fallback chain
        foreach (var familyName in _fontManager.DefaultFallbackChain)
        {
            var typeface = _fontManager.MatchTypeface(familyName, weight);
            if (typeface != null && FontManager.ContainsGlyph(typeface, character))
            {
                return typeface;
            }
        }

        // Try system fallback based on script
        var script = GetCharacterScript(character);
        var systemFallback = GetSystemFallbackForScript(script, character, weight);
        if (systemFallback != null)
        {
            return systemFallback;
        }

        // 让操作系统字体管理器按码点匹配字体（跨平台兜底）：硬编码的脚本草单以
        // Windows 字体名为主，macOS（PingFang SC）/ Linux（Noto Sans CJK）上可能全部
        // 不中；MatchCharacter 由系统返回真正覆盖该码点的字体。
        var matched = SKFontManager.Default.MatchCharacter(
            null,
            (SKFontStyleWeight)(int)weight,
            SKFontStyleWidth.Normal,
            SKFontStyleSlant.Upright,
            null,
            character);
        if (matched != null)
        {
            return matched;
        }

        // Some backends cannot match by code point but their default face covers emoji.
        if (FontManager.ContainsGlyph(SKTypeface.Default, character)) return SKTypeface.Default;

        // Use the primary face's missing-glyph box as a last resort.
        return _fontManager.GetTypeface(fallbackChain.FirstOrDefault() ?? "Arial", weight);
    }

    /// <summary>
    /// Detect the script/language of a character
    /// </summary>
    public static UnicodeScript GetCharacterScript(char character) => GetCharacterScript((int)character);

    /// <summary>
    /// Detect the script/language of a code point (BMP or supplementary)
    /// </summary>
    public static UnicodeScript GetCharacterScript(int codePoint)
    {
        // CJK Unified Ideographs
        if (codePoint >= 0x4E00 && codePoint <= 0x9FFF) return UnicodeScript.CJK;

        // CJK Extension A
        if (codePoint >= 0x3400 && codePoint <= 0x4DBF) return UnicodeScript.CJK;

        // CJK Compatibility Ideographs
        if (codePoint >= 0xF900 && codePoint <= 0xFAFF) return UnicodeScript.CJK;

        // CJK Unified Ideographs Extension B (surrogate pairs needed for full range)
        // Simplified check for BMP portion
        if (codePoint >= 0x20000 && codePoint <= 0x2A6DF) return UnicodeScript.CJK;

        // Hiragana
        if (codePoint >= 0x3040 && codePoint <= 0x309F) return UnicodeScript.CJK;

        // Katakana
        if (codePoint >= 0x30A0 && codePoint <= 0x30FF) return UnicodeScript.CJK;

        // Hangul Syllables
        if (codePoint >= 0xAC00 && codePoint <= 0xD7AF) return UnicodeScript.CJK;

        // Hangul Jamo
        if (codePoint >= 0x1100 && codePoint <= 0x11FF) return UnicodeScript.CJK;

        // Bopomofo
        if (codePoint >= 0x3100 && codePoint <= 0x312F) return UnicodeScript.CJK;

        // CJK Symbols and Punctuation
        if (codePoint >= 0x3000 && codePoint <= 0x303F) return UnicodeScript.CJK;

        // Fullwidth ASCII variants
        if (codePoint >= 0xFF00 && codePoint <= 0xFFEF) return UnicodeScript.CJK;

        // Basic Latin
        if (codePoint >= 0x0000 && codePoint <= 0x007F) return UnicodeScript.Latin;

        // Latin-1 Supplement
        if (codePoint >= 0x0080 && codePoint <= 0x00FF) return UnicodeScript.Latin;

        // Latin Extended-A
        if (codePoint >= 0x0100 && codePoint <= 0x017F) return UnicodeScript.Latin;

        // Latin Extended-B
        if (codePoint >= 0x0180 && codePoint <= 0x024F) return UnicodeScript.Latin;

        // Latin Extended Additional
        if (codePoint >= 0x1E00 && codePoint <= 0x1EFF) return UnicodeScript.Latin;

        // Cyrillic
        if (codePoint >= 0x0400 && codePoint <= 0x04FF) return UnicodeScript.Cyrillic;

        // Cyrillic Supplement
        if (codePoint >= 0x0500 && codePoint <= 0x052F) return UnicodeScript.Cyrillic;

        // Arabic
        if (codePoint >= 0x0600 && codePoint <= 0x06FF) return UnicodeScript.Arabic;

        // Arabic Supplement
        if (codePoint >= 0x0750 && codePoint <= 0x077F) return UnicodeScript.Arabic;

        // Hebrew
        if (codePoint >= 0x0590 && codePoint <= 0x05FF) return UnicodeScript.Hebrew;

        // Thai
        if (codePoint >= 0x0E00 && codePoint <= 0x0E7F) return UnicodeScript.Thai;

        // General Punctuation, Symbols, etc.
        if (codePoint >= 0x2000 && codePoint <= 0x2BFF) return UnicodeScript.Symbol;

        // Private Use Area (often used for icon fonts)
        if (codePoint >= 0xE000 && codePoint <= 0xF8FF) return UnicodeScript.Symbol;

        return UnicodeScript.Unknown;
    }

    private SKTypeface? GetSystemFallbackForScript(UnicodeScript script, int character, FontWeight weight)
    {
        var fallbackFonts = script switch
        {
            UnicodeScript.CJK => new[] { "Microsoft YaHei", "SimSun", "SimHei", "MS Gothic", "Malgun Gothic", "PingFang SC", "Hiragino Sans GB", "Noto Sans CJK SC", "WenQuanYi Micro Hei" },
            UnicodeScript.Cyrillic => new[] { "Arial", "Segoe UI", "Times New Roman" },
            UnicodeScript.Arabic => new[] { "Arial", "Segoe UI", "Tahoma" },
            UnicodeScript.Hebrew => new[] { "Arial", "Segoe UI", "Times New Roman" },
            UnicodeScript.Thai => new[] { "Tahoma", "Leelawadee", "Cordia New" },
            UnicodeScript.Symbol => new[] { "Segoe UI Symbol", "Arial Unicode MS", "Symbola" },
            _ => new[] { "Arial", "Segoe UI" }
        };

        foreach (var fontName in fallbackFonts)
        {
            var typeface = _fontManager.MatchTypeface(fontName, weight);
            if (typeface != null && FontManager.ContainsGlyph(typeface, character))
            {
                return typeface;
            }
        }

        return null;
    }
}


#if MIKO_MANAGED
namespace Miko.Fonts;
#else
namespace Miko.Graphics.Skia.Fonts;
#endif

/// <summary>
/// Represents a segment of text with a specific font for rendering
/// </summary>
#if MIKO_MANAGED
public
#else
internal
#endif
class TextRun
{
    /// <summary>
    /// The text content of this run
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Starting index in the original string
    /// </summary>
    public int StartIndex { get; }

    /// <summary>
    /// Length of this run in characters
    /// </summary>
    public int Length { get; }

    /// <summary>
    /// The typeface to use for rendering this run
    /// </summary>
    internal SKTypeface Typeface { get; }

    internal TextRun(string text, int startIndex, int length, SKTypeface typeface)
    {
        Text = text;
        StartIndex = startIndex;
        Length = length;
        Typeface = typeface;
    }
}

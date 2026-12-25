using Miko.Common;
using Miko.Graphics;
using Miko.Highlight;
using Miko.Styling;

namespace Miko.Rendering;

/// <summary>A drawable surface with a DOM painter. The context owns and reuses its painter.</summary>
public interface IRenderContext : IDrawingContext
{
    IRenderPainter Painter { get; }
}

/// <summary>Painting operations used by the layout tree. Coordinates are logical pixels.</summary>
public interface IRenderPainter
{
    float DeviceScale { get; }
    void DrawBackdrop(RectF rect, List<BackdropEffect> effects);
    void DrawBoxShadow(List<BoxShadow> shadows, RectF rect, float topLeftRadius = 0, float topRightRadius = 0, float bottomRightRadius = 0, float bottomLeftRadius = 0);
    void DrawBackground(RectF rect, Color color, float topLeftRadius = 0, float topRightRadius = 0, float bottomRightRadius = 0, float bottomLeftRadius = 0);
    void DrawOutline(RectF borderBox, float width, Color color, BorderStyle style, float offset,
        float topLeftRadius = 0, float topRightRadius = 0, float bottomRightRadius = 0, float bottomLeftRadius = 0);
    void DrawBorderSides(
        RectF rect,
        BorderSide top, BorderSide right, BorderSide bottom, BorderSide left,
        float topLeftRadius = 0, float topRightRadius = 0,
        float bottomRightRadius = 0, float bottomLeftRadius = 0);
    void DrawText(string text, RectF rect, Color color, string fontFamily, float fontSize, FontWeight fontWeight, TextAlign textAlign, VerticalAlign verticalAlign = VerticalAlign.Top, float letterSpacing = 0, TextOverflow textOverflow = TextOverflow.Clip, Direction direction = Direction.Ltr);
    void DrawTextLine(string text, RectF rect, Color color, string fontFamily, float fontSize, FontWeight fontWeight, float letterSpacing = 0, Direction direction = Direction.Ltr);
    void DrawMultilineText(string text, RectF rect, Color color, string fontFamily, float fontSize, FontWeight fontWeight, TextAlign textAlign, float lineHeight, WhiteSpace whiteSpace, VerticalAlign verticalAlign = VerticalAlign.Top, bool breakLongWords = false, float letterSpacing = 0, Direction direction = Direction.Ltr);
    void DrawHighlightedText(
        string text,
        IReadOnlyList<CodeToken> tokens,
        SyntaxTheme theme,
        RectF rect,
        Color defaultColor,
        string fontFamily,
        float fontSize,
        FontWeight fontWeight,
        TextAlign textAlign,
        float lineHeight,
        float letterSpacing = 0);
    void DrawImage(Image image, RectF rect, Color? tint = null, bool snapToPixels = true);
    int Save();
    int SaveLayerAlpha(byte alpha, RectF bounds, bool initializeWithPrevious = false);
    int SaveLayerAlpha(byte alpha);
    void Restore();
    void ClipRect(RectF rect);
    void SaveClip(RectF rect);
    void SaveClipRounded(RectF rect, float topLeftRadius, float topRightRadius, float bottomRightRadius, float bottomLeftRadius);
    void DrawCheckbox(RectF rect, bool isChecked, Color borderColor, Color checkColor, Color backgroundColor);
    void DrawRadio(RectF rect, bool isChecked, Color borderColor, Color dotColor, Color backgroundColor);
    void DrawRange(RectF rect, float value, float min, float max, Color trackColor, Color fillColor, Color thumbColor);
    void DrawRange(RectF rect, float value, float min, float max,
        Style? trackStyle, Style? progressStyle, Style? thumbStyle, float fontSize);
    void DrawPasswordText(int length, RectF rect, Color color, float fontSize);
    void DrawSelect(RectF rect, string displayText, bool isOpen, Color borderColor, Color backgroundColor, Color textColor, Color arrowColor, float fontSize);
    void DrawSelectDropdown(RectF rect, List<(string text, bool isSelected, bool isDisabled, bool isGroupLabel)> options, Color backgroundColor, Color borderColor, Color textColor, Color selectedBackgroundColor, Color selectedTextColor, Color disabledTextColor, Color groupLabelColor, float fontSize);
    void DrawVerticalScrollbar(RectF trackRect, float scrollTop, float contentHeight, float viewportHeight);
    void DrawHorizontalScrollbar(RectF trackRect, float scrollLeft, float contentWidth, float viewportWidth);
    void DrawOverlayVerticalScrollbar(RectF trackRect, float scrollTop, float contentHeight, float viewportHeight, float opacity);
    void DrawOverlayHorizontalScrollbar(RectF trackRect, float scrollLeft, float contentWidth, float viewportWidth, float opacity);
    void DrawTextCursor(
        RectF contentRect,
        string text,
        int cursorPosition,
        string fontFamily,
        float fontSize,
        FontWeight fontWeight,
        Color caretColor,
        TextAlign textAlign = TextAlign.Left,
        Direction direction = Direction.Ltr);
    void DrawTextDecoration(string text, RectF rect, Color color, string fontFamily, float fontSize, FontWeight fontWeight, TextAlign textAlign, TextDecoration decoration, VerticalAlign verticalAlign = VerticalAlign.Top, Direction direction = Direction.Ltr);
    void Translate(float dx, float dy);
    void Rotate(float degrees);
    void Scale(float sx, float sy);
    void Skew(float degreesX, float degreesY);
    void DrawOverscrollGlow(RectF viewport, float overscroll, bool horizontal);
}

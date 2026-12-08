using Miko.Animation;
using Miko.Common;
using Miko.Core;
using Miko.Diagnostics;
using Miko.Styling.Selectors;
using System.Collections.Concurrent;

namespace Miko.Styling;

/// <summary>
/// 样式对象
/// </summary>
public partial class Style
{
    public Style() => LayoutAllocationDiagnostics.RecordStyleCreated();

    // 布局属性
    public StyleProperty<Display>? Display { get; set; }
    public StyleProperty<FlexDirection>? FlexDirection { get; set; }
    public StyleProperty<JustifyContent>? JustifyContent { get; set; }
    public StyleProperty<AlignItems>? AlignItems { get; set; }

    // 书写方向与书写模式（CSS 可继承）。逻辑属性（margin-inline-start、inline-size 等，
    // 见 ISSUE-103）按它们映射到物理边/轴；默认 Ltr + HorizontalTb 时与物理属性完全一致。
    public StyleProperty<Direction>? Direction { get; set; }
    public StyleProperty<WritingMode>? WritingMode { get; set; }

    // Flex 子元素属性
    public StyleProperty<float>? FlexGrow { get; set; }
    public StyleProperty<float>? FlexShrink { get; set; }
    public StyleProperty<Length>? FlexBasis { get; set; }

    /// <summary>
    /// flex 简写属性，展开为 flex-grow / flex-shrink / flex-basis。
    /// 支持 <see cref="Flex"/> 的多种写法，并保留 <c>Flex = 1</c> 的单数值兼容
    /// （通过 <see cref="Flex"/> 的隐式转换，等价于 <c>N 1 0%</c>）。
    /// </summary>
    public Flex Flex
    {
        set
        {
            FlexGrow = value.Grow;
            FlexShrink = value.Shrink;
            FlexBasis = value.Basis;
        }
    }

    // 盒子模型
    public StyleProperty<BoxSizing>? BoxSizing { get; set; }
    public StyleProperty<Length>? Width { get; set; }
    public StyleProperty<Length>? Height { get; set; }
    public StyleProperty<Length>? MinWidth { get; set; }
    public StyleProperty<Length>? MinHeight { get; set; }
    public StyleProperty<Length>? MaxWidth { get; set; }
    public StyleProperty<Length>? MaxHeight { get; set; }

    /// <summary>
    /// 首选纵横比（CSS <c>aspect-ratio</c>，ISSUE-150）。width / height 至少一边为 auto 时，
    /// 由另一边按比值推导；两边都已指定时不起作用。
    /// </summary>
    public StyleProperty<AspectRatio>? AspectRatio { get; set; }

    // 逻辑尺寸（inline-size / block-size 等，见 ISSUE-103）。horizontal-tb 下
    // inline 轴 = 水平（inline-size ↔ width），垂直书写模式下 inline 轴 = 垂直。
    // 与对应物理属性同时设置时逻辑属性优先（声明顺序决定生成代码的赋值顺序）。
    public StyleProperty<Length>? InlineSize { get; set; }
    public StyleProperty<Length>? BlockSize { get; set; }
    public StyleProperty<Length>? MinInlineSize { get; set; }
    public StyleProperty<Length>? MinBlockSize { get; set; }
    public StyleProperty<Length>? MaxInlineSize { get; set; }
    public StyleProperty<Length>? MaxBlockSize { get; set; }

    // 内边
    public StyleProperty<Length>? PaddingTop { get; set; }
    public StyleProperty<Length>? PaddingRight { get; set; }
    public StyleProperty<Length>? PaddingBottom { get; set; }
    public StyleProperty<Length>? PaddingLeft { get; set; }

    // 逻辑内边距（padding-inline-start/end、padding-block-start/end，见 ISSUE-103）。
    public StyleProperty<Length>? PaddingInlineStart { get; set; }
    public StyleProperty<Length>? PaddingInlineEnd { get; set; }
    public StyleProperty<Length>? PaddingBlockStart { get; set; }
    public StyleProperty<Length>? PaddingBlockEnd { get; set; }

    /// <summary>
    /// 内边距简写属性
    /// </summary>
    public Padding Padding
    {
        get => new Padding(
            PaddingTop.ValueOrNull() ?? Length.Px(0),
            PaddingRight.ValueOrNull() ?? Length.Px(0),
            PaddingBottom.ValueOrNull() ?? Length.Px(0),
            PaddingLeft.ValueOrNull() ?? Length.Px(0));
        set
        {
            PaddingTop = value.Top;
            PaddingRight = value.Right;
            PaddingBottom = value.Bottom;
            PaddingLeft = value.Left;
        }
    }

    /// <summary>padding-inline 简写（同时设置 inline-start/end）。</summary>
    public Length PaddingInline
    {
        set
        {
            PaddingInlineStart = value;
            PaddingInlineEnd = value;
        }
    }

    /// <summary>padding-block 简写（同时设置 block-start/end）。</summary>
    public Length PaddingBlock
    {
        set
        {
            PaddingBlockStart = value;
            PaddingBlockEnd = value;
        }
    }

    // 外边距
    public StyleProperty<Length>? MarginTop { get; set; }
    public StyleProperty<Length>? MarginRight { get; set; }
    public StyleProperty<Length>? MarginBottom { get; set; }
    public StyleProperty<Length>? MarginLeft { get; set; }

    // 逻辑外边距（margin-inline-start/end、margin-block-start/end，见 ISSUE-103）。
    public StyleProperty<Length>? MarginInlineStart { get; set; }
    public StyleProperty<Length>? MarginInlineEnd { get; set; }
    public StyleProperty<Length>? MarginBlockStart { get; set; }
    public StyleProperty<Length>? MarginBlockEnd { get; set; }

    /// <summary>
    /// 外边距简写属性
    /// </summary>
    public Margin Margin
    {
        get => new Margin(
            MarginTop.ValueOrNull() ?? Length.Px(0),
            MarginRight.ValueOrNull() ?? Length.Px(0),
            MarginBottom.ValueOrNull() ?? Length.Px(0),
            MarginLeft.ValueOrNull() ?? Length.Px(0));
        set
        {
            MarginTop = value.Top;
            MarginRight = value.Right;
            MarginBottom = value.Bottom;
            MarginLeft = value.Left;
        }
    }

    /// <summary>margin-inline 简写（同时设置 inline-start/end）。</summary>
    public Length MarginInline
    {
        set
        {
            MarginInlineStart = value;
            MarginInlineEnd = value;
        }
    }

    /// <summary>margin-block 简写（同时设置 block-start/end）。</summary>
    public Length MarginBlock
    {
        set
        {
            MarginBlockStart = value;
            MarginBlockEnd = value;
        }
    }

    // 边框（统一属性，作为各边的后备值）
    public StyleProperty<Length>? BorderWidth { get; set; }
    public StyleProperty<Color>? BorderColor { get; set; }
    public StyleProperty<BorderStyle>? BorderStyle { get; set; }

    // 边框宽度（每边单独设置）
    public StyleProperty<Length>? BorderTopWidth { get; set; }
    public StyleProperty<Length>? BorderRightWidth { get; set; }
    public StyleProperty<Length>? BorderBottomWidth { get; set; }
    public StyleProperty<Length>? BorderLeftWidth { get; set; }

    // 边框颜色（每边单独设置）
    public StyleProperty<Color>? BorderTopColor { get; set; }
    public StyleProperty<Color>? BorderRightColor { get; set; }
    public StyleProperty<Color>? BorderBottomColor { get; set; }
    public StyleProperty<Color>? BorderLeftColor { get; set; }

    // 边框样式（每边单独设置）
    public StyleProperty<BorderStyle>? BorderTopStyle { get; set; }
    public StyleProperty<BorderStyle>? BorderRightStyle { get; set; }
    public StyleProperty<BorderStyle>? BorderBottomStyle { get; set; }
    public StyleProperty<BorderStyle>? BorderLeftStyle { get; set; }

    // 逻辑边框（border-inline-start/end、border-block-start/end 的宽度/颜色/样式，见 ISSUE-103）。
    // 与统一属性（BorderWidth/BorderColor/BorderStyle）的回退关系和物理边一致：
    // 统一属性只填充未单独设置的逻辑边。
    public StyleProperty<Length>? BorderInlineStartWidth { get; set; }
    public StyleProperty<Length>? BorderInlineEndWidth { get; set; }
    public StyleProperty<Length>? BorderBlockStartWidth { get; set; }
    public StyleProperty<Length>? BorderBlockEndWidth { get; set; }

    public StyleProperty<Color>? BorderInlineStartColor { get; set; }
    public StyleProperty<Color>? BorderInlineEndColor { get; set; }
    public StyleProperty<Color>? BorderBlockStartColor { get; set; }
    public StyleProperty<Color>? BorderBlockEndColor { get; set; }

    public StyleProperty<BorderStyle>? BorderInlineStartStyle { get; set; }
    public StyleProperty<BorderStyle>? BorderInlineEndStyle { get; set; }
    public StyleProperty<BorderStyle>? BorderBlockStartStyle { get; set; }
    public StyleProperty<BorderStyle>? BorderBlockEndStyle { get; set; }

    /// <summary>
    /// 边框简写属性（设置所有边）
    /// </summary>
    public Border Border
    {
        get => new Border(
            BorderWidth.ValueOrNull() ?? Length.Px(0),
            BorderStyle.ValueOrNull() ?? Common.BorderStyle.None,
            BorderColor.ValueOrNull() ?? Common.Color.Transparent);
        set
        {
            BorderWidth = value.Width;
            BorderColor = value.Color;
            BorderStyle = value.Style;
            BorderTopWidth = BorderRightWidth = BorderBottomWidth = BorderLeftWidth = null;
            BorderTopColor = BorderRightColor = BorderBottomColor = BorderLeftColor = null;
            BorderTopStyle = BorderRightStyle = BorderBottomStyle = BorderLeftStyle = null;
        }
    }

    /// <summary>
    /// 上边框简写属性
    /// </summary>
    public BorderSide BorderTop
    {
        get => new BorderSide(
            BorderTopWidth.ValueOrNull() ?? BorderWidth.ValueOrNull() ?? Length.Px(0),
            BorderTopStyle.ValueOrNull() ?? BorderStyle.ValueOrNull() ?? Common.BorderStyle.None,
            BorderTopColor.ValueOrNull() ?? BorderColor.ValueOrNull() ?? Common.Color.Transparent);
        set
        {
            BorderTopWidth = value.Width;
            BorderTopStyle = value.Style;
            BorderTopColor = value.Color;
        }
    }

    /// <summary>
    /// 右边框简写属性
    /// </summary>
    public BorderSide BorderRight
    {
        get => new BorderSide(
            BorderRightWidth.ValueOrNull() ?? BorderWidth.ValueOrNull() ?? Length.Px(0),
            BorderRightStyle.ValueOrNull() ?? BorderStyle.ValueOrNull() ?? Common.BorderStyle.None,
            BorderRightColor.ValueOrNull() ?? BorderColor.ValueOrNull() ?? Common.Color.Transparent);
        set
        {
            BorderRightWidth = value.Width;
            BorderRightStyle = value.Style;
            BorderRightColor = value.Color;
        }
    }

    /// <summary>
    /// 下边框简写属性
    /// </summary>
    public BorderSide BorderBottom
    {
        get => new BorderSide(
            BorderBottomWidth.ValueOrNull() ?? BorderWidth.ValueOrNull() ?? Length.Px(0),
            BorderBottomStyle.ValueOrNull() ?? BorderStyle.ValueOrNull() ?? Common.BorderStyle.None,
            BorderBottomColor.ValueOrNull() ?? BorderColor.ValueOrNull() ?? Common.Color.Transparent);
        set
        {
            BorderBottomWidth = value.Width;
            BorderBottomStyle = value.Style;
            BorderBottomColor = value.Color;
        }
    }

    /// <summary>
    /// 左边框简写属性
    /// </summary>
    public BorderSide BorderLeft
    {
        get => new BorderSide(
            BorderLeftWidth.ValueOrNull() ?? BorderWidth.ValueOrNull() ?? Length.Px(0),
            BorderLeftStyle.ValueOrNull() ?? BorderStyle.ValueOrNull() ?? Common.BorderStyle.None,
            BorderLeftColor.ValueOrNull() ?? BorderColor.ValueOrNull() ?? Common.Color.Transparent);
        set
        {
            BorderLeftWidth = value.Width;
            BorderLeftStyle = value.Style;
            BorderLeftColor = value.Color;
        }
    }

    /// <summary>
    /// 逻辑 inline-start 边框简写属性（border-inline-start）。
    /// </summary>
    public BorderSide BorderInlineStart
    {
        get => new BorderSide(
            BorderInlineStartWidth.ValueOrNull() ?? BorderWidth.ValueOrNull() ?? Length.Px(0),
            BorderInlineStartStyle.ValueOrNull() ?? BorderStyle.ValueOrNull() ?? Common.BorderStyle.None,
            BorderInlineStartColor.ValueOrNull() ?? BorderColor.ValueOrNull() ?? Common.Color.Transparent);
        set
        {
            BorderInlineStartWidth = value.Width;
            BorderInlineStartStyle = value.Style;
            BorderInlineStartColor = value.Color;
        }
    }

    /// <summary>
    /// 逻辑 inline-end 边框简写属性（border-inline-end）。
    /// </summary>
    public BorderSide BorderInlineEnd
    {
        get => new BorderSide(
            BorderInlineEndWidth.ValueOrNull() ?? BorderWidth.ValueOrNull() ?? Length.Px(0),
            BorderInlineEndStyle.ValueOrNull() ?? BorderStyle.ValueOrNull() ?? Common.BorderStyle.None,
            BorderInlineEndColor.ValueOrNull() ?? BorderColor.ValueOrNull() ?? Common.Color.Transparent);
        set
        {
            BorderInlineEndWidth = value.Width;
            BorderInlineEndStyle = value.Style;
            BorderInlineEndColor = value.Color;
        }
    }

    /// <summary>
    /// 逻辑 block-start 边框简写属性（border-block-start）。
    /// </summary>
    public BorderSide BorderBlockStart
    {
        get => new BorderSide(
            BorderBlockStartWidth.ValueOrNull() ?? BorderWidth.ValueOrNull() ?? Length.Px(0),
            BorderBlockStartStyle.ValueOrNull() ?? BorderStyle.ValueOrNull() ?? Common.BorderStyle.None,
            BorderBlockStartColor.ValueOrNull() ?? BorderColor.ValueOrNull() ?? Common.Color.Transparent);
        set
        {
            BorderBlockStartWidth = value.Width;
            BorderBlockStartStyle = value.Style;
            BorderBlockStartColor = value.Color;
        }
    }

    /// <summary>
    /// 逻辑 block-end 边框简写属性（border-block-end）。
    /// </summary>
    public BorderSide BorderBlockEnd
    {
        get => new BorderSide(
            BorderBlockEndWidth.ValueOrNull() ?? BorderWidth.ValueOrNull() ?? Length.Px(0),
            BorderBlockEndStyle.ValueOrNull() ?? BorderStyle.ValueOrNull() ?? Common.BorderStyle.None,
            BorderBlockEndColor.ValueOrNull() ?? BorderColor.ValueOrNull() ?? Common.Color.Transparent);
        set
        {
            BorderBlockEndWidth = value.Width;
            BorderBlockEndStyle = value.Style;
            BorderBlockEndColor = value.Color;
        }
    }

    /// <summary>border-inline 简写（同时设置 inline-start/end 两条逻辑边）。</summary>
    public BorderSide BorderInline
    {
        set
        {
            BorderInlineStart = value;
            BorderInlineEnd = value;
        }
    }

    /// <summary>border-block 简写（同时设置 block-start/end 两条逻辑边）。</summary>
    public BorderSide BorderBlock
    {
        set
        {
            BorderBlockStart = value;
            BorderBlockEnd = value;
        }
    }

    // 轮廓（outline）：绘制在边框盒之外，不占据布局空间。复用 BorderStyle 表示线型。
    public StyleProperty<Length>? OutlineWidth { get; set; }
    public StyleProperty<Color>? OutlineColor { get; set; }
    public StyleProperty<BorderStyle>? OutlineStyle { get; set; }
    public StyleProperty<Length>? OutlineOffset { get; set; }

    /// <summary>
    /// 轮廓简写属性。设置宽度/线型/颜色（不含 outline-offset，需单独设置）。
    /// </summary>
    public Outline Outline
    {
        get => new Outline(
            OutlineWidth.ValueOrNull() ?? Length.Px(0),
            OutlineStyle.ValueOrNull() ?? Common.BorderStyle.None,
            OutlineColor.ValueOrNull() ?? Common.Color.Transparent);
        set
        {
            OutlineWidth = value.Width;
            OutlineStyle = value.Style;
            OutlineColor = value.Color;
        }
    }

    // 圆角
    public StyleProperty<Length>? BorderTopLeftRadius { get; set; }
    public StyleProperty<Length>? BorderTopRightRadius { get; set; }
    public StyleProperty<Length>? BorderBottomRightRadius { get; set; }
    public StyleProperty<Length>? BorderBottomLeftRadius { get; set; }

    public BorderRadius BorderRadius
    {
        get => new BorderRadius(
            BorderTopLeftRadius.ValueOrNull() ?? 0,
            BorderTopRightRadius.ValueOrNull() ?? 0,
            BorderBottomLeftRadius.ValueOrNull() ?? 0,
            BorderBottomRightRadius.ValueOrNull() ?? 0);
        set
        {
            BorderTopLeftRadius = value.TopLeft;
            BorderTopRightRadius = value.TopRight;
            BorderBottomLeftRadius = value.BottomLeft;
            BorderBottomRightRadius = value.BottomRight;
        }
    }

    // 视觉属性
    public StyleProperty<Color>? BackgroundColor { get; set; }
    public StyleProperty<BackgroundImage>? BackgroundImage { get; set; }
    public StyleProperty<BackgroundRepeat>? BackgroundRepeat { get; set; }
    public StyleProperty<BackgroundSize>? BackgroundSize { get; set; }
    public StyleProperty<BackgroundPosition>? BackgroundPosition { get; set; }
    public StyleProperty<Color>? Color { get; set; }

    /// <summary>
    /// 文本插入光标（caret）的颜色。对应 CSS <c>caret-color</c>，作用于可编辑文本控件
    /// （<c>input</c> / <c>textarea</c>）聚焦时绘制的光标竖线。
    /// <para>与 CSS 一致：该属性可继承，且未设置时光标取该元素的 <see cref="Color"/>
    /// （CSS 初始值 <c>auto</c> 的行为）。</para>
    /// </summary>
    public StyleProperty<Color>? CaretColor { get; set; }

    public StyleProperty<string>? FontFamily { get; set; }
    public StyleProperty<Length>? FontSize { get; set; }
    public StyleProperty<FontWeight>? FontWeight { get; set; }
    public StyleProperty<TextAlign>? TextAlign { get; set; }
    public StyleProperty<Length>? LineHeight { get; set; }

    // 定位
    public StyleProperty<Position>? Position { get; set; }
    public StyleProperty<Length>? Top { get; set; }
    public StyleProperty<Length>? Right { get; set; }
    public StyleProperty<Length>? Bottom { get; set; }
    public StyleProperty<Length>? Left { get; set; }

    // 逻辑定位偏移（inset-inline-start/end、inset-block-start/end，见 ISSUE-103）。
    public StyleProperty<Length>? InsetInlineStart { get; set; }
    public StyleProperty<Length>? InsetInlineEnd { get; set; }
    public StyleProperty<Length>? InsetBlockStart { get; set; }
    public StyleProperty<Length>? InsetBlockEnd { get; set; }

    /// <summary>inset-inline 简写（同时设置 inline-start/end）。</summary>
    public Length InsetInline
    {
        set
        {
            InsetInlineStart = value;
            InsetInlineEnd = value;
        }
    }

    /// <summary>inset-block 简写（同时设置 block-start/end）。</summary>
    public Length InsetBlock
    {
        set
        {
            InsetBlockStart = value;
            InsetBlockEnd = value;
        }
    }

    public StyleProperty<TextDecoration>? TextDecoration { get; set; }
    public StyleProperty<TextTransform>? TextTransform { get; set; }
    public StyleProperty<FontStyle>? FontStyle { get; set; }
    public StyleProperty<WhiteSpace>? WhiteSpace { get; set; }
    public StyleProperty<Length>? LetterSpacing { get; set; }
    public StyleProperty<VerticalAlign>? VerticalAlign { get; set; }

    // 文本换行与溢出
    public StyleProperty<OverflowWrap>? OverflowWrap { get; set; }
    public StyleProperty<WordBreak>? WordBreak { get; set; }
    public StyleProperty<TextOverflow>? TextOverflow { get; set; }

    // 表格布局算法（仅对 Display.Table 生效）
    public StyleProperty<TableLayoutAlgorithm>? TableLayout { get; set; }

    public StyleProperty<float>? Opacity { get; set; }
    public StyleProperty<int>? ZIndex { get; set; }
    public StyleProperty<Visibility>? Visibility { get; set; }
    public StyleProperty<Cursor>? Cursor { get; set; }
    public StyleProperty<PointerEvents>? PointerEvents { get; set; }
    public StyleProperty<UserSelect>? UserSelect { get; set; }

    // Flex extras
    public StyleProperty<FlexWrap>? FlexWrap { get; set; }
    public StyleProperty<AlignSelf>? AlignSelf { get; set; }
    public StyleProperty<AlignContent>? AlignContent { get; set; }
    public StyleProperty<int>? Order { get; set; }
    public StyleProperty<Length>? Gap { get; set; }
    public StyleProperty<Length>? RowGap { get; set; }
    public StyleProperty<Length>? ColumnGap { get; set; }

    // Grid 容器属性（仅对 Display.Grid 生效，见 ISSUE-097 / ISSUE-159）
    /// <summary>
    /// 显式列轨道列表（grid-template-columns）：轨道尺寸、<c>repeat()</c> 与线名，见 <see cref="GridTrackSize"/>。
    /// null = 无显式列模板（单列 auto 流）。
    /// </summary>
    public StyleProperty<List<GridTrackSize>>? GridTemplateColumns { get; set; }
    /// <summary>显式行轨道列表（grid-template-rows），写法同 <see cref="GridTemplateColumns"/>。null = 无显式行模板（行按需隐式创建）。</summary>
    public StyleProperty<List<GridTrackSize>>? GridTemplateRows { get; set; }
    /// <summary>命名区域（grid-template-areas），见 <see cref="Common.GridTemplateAreas"/>。null = 无命名区域。</summary>
    public StyleProperty<GridTemplateAreas>? GridTemplateAreas { get; set; }
    /// <summary>隐式行轨道尺寸（grid-auto-rows），默认 auto；可为 <c>minmax()</c> 等单个轨道尺寸。</summary>
    public StyleProperty<GridTrackSize>? GridAutoRows { get; set; }
    /// <summary>隐式列轨道尺寸（grid-auto-columns），默认 auto。仅越界放置会产生隐式列。</summary>
    public StyleProperty<GridTrackSize>? GridAutoColumns { get; set; }

    // Grid 子项放置属性（grid-column-start/end、grid-row-start/end）：线编号、线名/区域名或跨度，
    // 见 GridLine。默认 auto = 自动放置。
    public StyleProperty<GridLine>? GridColumnStart { get; set; }
    public StyleProperty<GridLine>? GridColumnEnd { get; set; }
    public StyleProperty<GridLine>? GridRowStart { get; set; }
    public StyleProperty<GridLine>? GridRowEnd { get; set; }

    /// <summary>grid-column 简写（同时设置 grid-column-start/end），如 <c>GridColumn = new(1, GridLine.Span(2))</c>。</summary>
    public GridPlacement GridColumn
    {
        set
        {
            GridColumnStart = value.Start;
            GridColumnEnd = value.End;
        }
    }

    /// <summary>grid-row 简写（同时设置 grid-row-start/end）。</summary>
    public GridPlacement GridRow
    {
        set
        {
            GridRowStart = value.Start;
            GridRowEnd = value.End;
        }
    }

    /// <summary>
    /// grid-area 简写：把子项放进所给名字的区域（四条放置线都设为该名字，
    /// 分别解析为区域的 <c>-start</c> / <c>-end</c> 边线，见 <see cref="Common.GridTemplateAreas"/>）。
    /// </summary>
    public string GridArea
    {
        set
        {
            var line = GridLine.Named(value);
            GridRowStart = line;
            GridColumnStart = line;
            GridRowEnd = line;
            GridColumnEnd = line;
        }
    }

    // Grid inline（行内/水平）轴对齐（仅对 Display.Grid 生效，见 ISSUE-101）。
    /// <summary>所有 grid 子项在各自 area 内的 inline 轴对齐（justify-items），默认 normal（表现为 stretch）。</summary>
    public StyleProperty<JustifyItems>? JustifyItems { get; set; }
    /// <summary>单个 grid 子项在自身 area 内的 inline 轴对齐（justify-self），覆盖容器 justify-items；默认 auto。</summary>
    public StyleProperty<JustifySelf>? JustifySelf { get; set; }

    /// <summary>
    /// Box shadow layers. Multiple shadows are applied in order (first shadow is on top).
    /// Matches CSS box-shadow which supports comma-separated shadow definitions.
    /// </summary>
    public StyleProperty<List<BoxShadow>>? BoxShadow { get; set; }

    // Keep an unset filter to one reference per ComputedStyle. Only a declared
    // filter needs storage for the full value / variable / cascade keyword.
    private object? _backdropFilter;

    /// <summary>Ordered filters applied to pixels behind the element's border box.</summary>
    public StyleProperty<List<BackdropEffect>>? BackdropFilter
    {
        get => (StyleProperty<List<BackdropEffect>>?)_backdropFilter;
        set => _backdropFilter = value;
    }

    // 溢出
    public StyleProperty<Overflow>? OverflowX { get; set; }
    public StyleProperty<Overflow>? OverflowY { get; set; }
    public StyleProperty<ScrollbarWidth>? ScrollbarWidth { get; set; }

    /// <summary>
    /// 到达滚动边界后继续推动时的表现（ISSUE-135）。默认 <c>None</c>（硬停）；
    /// <c>Elastic</c> 平移内容，<c>Stretch</c> 缩放内容，<c>Glow</c> 在边缘显示光晕。需宿主装配 <c>ElasticScrollBehavior</c> 方能生效。
    /// </summary>
    public StyleProperty<OverscrollEffect>? OverscrollEffect { get; set; }

    // 动画与过渡
    public StyleProperty<Transform>? Transform { get; set; }
    public StyleProperty<TransformOrigin>? TransformOrigin { get; set; }
    public StyleProperty<List<Transition>>? Transitions { get; set; }
    public StyleProperty<List<KeyframeAnimation>>? Animations { get; set; }

    // 伪元素
    public StyleProperty<string>? Content { get; set; }

    /// <summary>
    /// 自定义样式变量（CSS custom properties）：本 scope 上定义的变量名 → 值。
    /// 通过 <c>Var("--name")</c> 引用，沿 DOM 树级联与继承（见 <see cref="StyleResolver"/>）。
    /// 该属性不参与源生成器的通用合并/应用逻辑，按键手动合并（见 <see cref="Merge"/>）。
    /// </summary>
    public Dictionary<string, VarValue>? Vars { get; set; }

    /// <summary>
    /// 溢出简写属性（同时设置 X 和 Y）
    /// </summary>
    public Overflow Overflow
    {
        set
        {
            OverflowX = value;
            OverflowY = value;
        }
    }

    /// <summary>
    /// 合并样式（用于级联）
    /// </summary>
    public void Merge(Style other)
    {
        MergeGenerated(other);

        // 自定义变量按键合并：已存在的键保留（this 优先，与 ??= 语义一致），
        // 缺失的键从 other 补入。
        if (other.Vars != null)
        {
            Vars ??= new Dictionary<string, VarValue>();
            foreach (var kv in other.Vars)
            {
                if (!Vars.ContainsKey(kv.Key))
                    Vars[kv.Key] = kv.Value;
            }
        }
    }

    /// <summary>
    /// 由 Source Generator 实现的合并逻辑
    /// </summary>
    partial void MergeGenerated(Style other);

    /// <summary>
    /// 由 Source Generator 实现的属性清空逻辑
    /// </summary>
    partial void ResetGenerated();

    /// <summary>
    /// 清空所有属性与自定义变量，使实例回到初始状态。
    /// 供 <see cref="StyleResolver"/> 在每次样式解析后回收池化实例，避免每个元素
    /// 每次布局都新建 <see cref="Style"/>（见 ISSUE-096）。调用后不得再读取旧内容。
    /// </summary>
    public void Reset()
    {
        ResetGenerated();
        Vars = null;
    }

    /// <summary>
    /// 是否包含任意已设置的属性或自定义变量定义。用于判断一条规则是否需要产出
    /// （仅含 <see cref="Vars"/> 定义、无任何普通属性的规则也应产出）。
    /// </summary>
    public bool HasAnyPropertyOrVars() => HasAnyProperty() || (Vars?.Count > 0);

    /// <summary>
    /// 克隆样式
    /// </summary>
    public Style Clone()
    {
        var clone = (Style)MemberwiseClone();
        // MemberwiseClone 为浅拷贝：Vars 字典会被引用共享。变量在样式解析期被按键
        // 合并/读写，若共享会导致不同规则相互污染，故深拷贝。
        if (Vars != null)
            clone.Vars = new Dictionary<string, VarValue>(Vars);
        return clone;
    }

    private static readonly ConcurrentDictionary<Type, string> _tagNameCache = new();

    public static TypedStyleBuilder<T> For<T>() where T : Element, new()
    {
        var tagName = _tagNameCache.GetOrAdd(typeof(T), _ => new T().TagName);
        return new TypedStyleBuilder<T>(new TagSelector(tagName));
    }

    public static TypedStyleBuilder<Element> Class(string className)
        => new TypedStyleBuilder<Element>(new ClassSelector(className));

    public static TypedStyleBuilder<Element> Id(string id)
        => new TypedStyleBuilder<Element>(new IdSelector(id));

    public static CombinatorStyleBuilder<Element> Group(params Selector[] selectors)
        => new(new GroupSelector(selectors));

    /// <summary>
    /// 后代选择器 (ancestor descendant)
    /// </summary>
    public static CombinatorStyleBuilder<Element> Descendant(Selector ancestor, Selector descendant)
        => new(new DescendantSelector(ancestor, descendant));

    /// <summary>
    /// 子选择器 (parent > child)
    /// </summary>
    public static CombinatorStyleBuilder<Element> Child(Selector parent, Selector child)
        => new(new ChildSelector(parent, child));

    /// <summary>
    /// 相邻兄弟选择器 (previous + target)
    /// </summary>
    public static CombinatorStyleBuilder<Element> Adjacent(Selector previous, Selector target)
        => new(new AdjacentSiblingSelector(previous, target));

    /// <summary>
    /// 通用兄弟选择器 (previous ~ target)
    /// </summary>
    public static CombinatorStyleBuilder<Element> Sibling(Selector previous, Selector target)
        => new(new GeneralSiblingSelector(previous, target));
}

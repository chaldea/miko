namespace Miko.Common;

/// <summary>
/// Display 显示类型
/// </summary>
public enum Display
{
    Block,
    Inline,
    InlineBlock,
    Flex,
    None,
    Table,
    TableRow,
    TableCell,
    // 行内级 flex 容器：外层按 inline-block 参与行内流（shrink-to-fit），内层按 flex 布局子项。
    InlineFlex,
    // 块级 grid 容器：子项按显式/自动放置进网格轨道。
    Grid
}

/// <summary>
/// Position 定位方式
/// </summary>
public enum Position
{
    Static,
    Relative,
    Absolute,
    Fixed,
    /// <summary>
    /// 粘性定位（ISSUE-159）：在常规流中占位，随最近的滚动容器滚动时被 top/right/bottom/left
    /// 限定在其可视区（无滚动容器时为视口）之内，且不越出包含块。
    /// </summary>
    Sticky
}

/// <summary>
/// Flex 方向
/// </summary>
public enum FlexDirection
{
    Row,
    RowReverse,
    Column,
    ColumnReverse
}

/// <summary>
/// 主轴对齐方式
/// </summary>
public enum JustifyContent
{
    /// <summary>CSS 初始值 normal：不在主轴分配剩余空间，行为等同 <see cref="FlexStart"/>。</summary>
    Normal,
    FlexStart,
    FlexEnd,
    Center,
    SpaceBetween,
    SpaceAround,
    SpaceEvenly,
    /// <summary>
    /// CSS <c>start</c>：绝对（书写方向相关）起边对齐。与 <see cref="FlexStart"/> 的区别只在
    /// reverse 方向上——<see cref="FlexStart"/> 是 flex 相对的，<c>row-reverse</c> 时主轴起点变成
    /// 右边；而 <c>start</c> 由书写方向决定，不受 <c>flex-direction</c> 影响，LTR 下始终是左边。
    /// Ionic 的表单控件（checkbox / toggle / radio / select 的 <c>justify</c>）用的正是这组逻辑
    /// 关键字，故 <c>label-placement="end"</c>（row-reverse）叠加 <c>justify="start"</c> 时整体
    /// 仍应靠左（见 ISSUE-116 问题4）。
    /// </summary>
    Start,
    /// <summary>CSS <c>end</c>：绝对（书写方向相关）终边对齐，LTR 下始终是右边。
    /// 与 <see cref="Start"/> 同理，不随 reverse 翻转。</summary>
    End
}

/// <summary>
/// 交叉轴对齐方式
/// </summary>
public enum AlignItems
{
    /// <summary>CSS 初始值 normal：行为等同 <see cref="Stretch"/>。</summary>
    Normal,
    FlexStart,
    FlexEnd,
    Center,
    Stretch,
    Baseline
}

/// <summary>
/// Grid 容器内所有子项在各自 grid area 内的 inline（行内/水平）轴对齐（CSS <c>justify-items</c>）。
/// 仅作用于 grid 布局；命名沿用 <see cref="AlignItems"/> 的 <c>FlexStart</c>/<c>FlexEnd</c> 约定
/// （对应 CSS 的 <c>start</c>/<c>end</c>）。见 ISSUE-101。
/// </summary>
public enum JustifyItems
{
    /// <summary>CSS 初始值 normal：grid 子项行为等同 <see cref="Stretch"/>。</summary>
    Normal,
    FlexStart,
    FlexEnd,
    Center,
    Stretch
}

/// <summary>
/// 单个 grid 子项在自身 grid area 内的 inline 轴对齐（CSS <c>justify-self</c>），
/// 覆盖容器的 <see cref="JustifyItems"/>；<c>Auto</c> 回退到容器设置。见 ISSUE-101。
/// </summary>
public enum JustifySelf { Auto, FlexStart, FlexEnd, Center, Stretch }

/// <summary>
/// 边框样式
/// </summary>
public enum BorderStyle
{
    None,
    Solid,
    Dotted,
    Dashed,
    Double
}

/// <summary>
/// 字体粗细
/// </summary>
public enum FontWeight
{
    Thin = 100,
    ExtraLight = 200,
    Light = 300,
    Normal = 400,
    Medium = 500,
    SemiBold = 600,
    Bold = 700,
    ExtraBold = 800,
    Black = 900,
    Lighter = 300,
    Bolder = 900
}

/// <summary>
/// 文本对齐
/// </summary>
public enum TextAlign
{
    Left,
    Right,
    Center,
    Justify,
    /// <summary>The start edge of the line: left in <c>ltr</c>, right in <c>rtl</c> (CSS initial value).</summary>
    Start,
    /// <summary>The end edge of the line: right in <c>ltr</c>, left in <c>rtl</c>.</summary>
    End
}

/// <summary>
/// 布局类型
/// </summary>
public enum LayoutType
{
    Block,
    Inline,
    InlineBlock,
    Flex,
    FlexItem,
    Anonymous,
    Table,
    TableRow,
    TableCell,
    // 匿名文本节点（TextNode）：仅测量文本外接矩形写入 Content，无 padding/border/margin。
    Text,
    // 行内级 flex 容器：外层行内级（参与行内行流），内层由 FlexLayout 布局（见 ISSUE-097）。
    InlineFlex,
    // grid 容器：由 GridLayout 布局（见 ISSUE-097）。
    Grid
}

/// <summary>
/// 长度单位
/// </summary>
public enum LengthUnit
{
    Px,
    Percent,
    Auto,
    Rem,
    Em,
    /// <summary>视窗宽度单位：<c>1vw</c> = 视口宽度的 1%。</summary>
    Vw,
    /// <summary>视窗高度单位：<c>1vh</c> = 视口高度的 1%。</summary>
    Vh,
    /// <summary>无单位数值。用于无单位 line-height：实际像素 = 该系数 × 字体大小。</summary>
    Number,
    /// <summary>
    /// CSS <c>fit-content</c>：尺寸收缩到内容。与 <see cref="Auto"/> 一样按内容测量，但它是一个
    /// 「确定尺寸」——脱离文档流时不会被对边偏移（left+right / top+bottom）方程接管，
    /// 因此剩余空间可分配给 auto 外边距（绝对居中收缩盒的惯用写法，见 ion-fab）。
    /// </summary>
    FitContent
}

/// <summary>
/// 输入框类型
/// </summary>
public enum InputType
{
    Text,
    Password,
    Checkbox,
    Radio,
    Range,
    Search,
    Number
}

/// <summary>
/// 溢出处理方式
/// </summary>
public enum Overflow
{
    Visible,
    Hidden,
    Scroll,
    Auto
}

/// <summary>
/// Classic scrollbar presentation. This does not change whether an overflow container can scroll.
/// </summary>
public enum ScrollbarWidth
{
    Auto,
    Thin,
    None
}

/// <summary>
/// How the platform presents scrollbars whose <c>scrollbar-width</c> is <c>auto</c> or <c>thin</c>
/// (ISSUE-156). Not a CSS property: browsers leave this to the operating system, and so does Miko —
/// each host picks it from the platform (see <c>Miko.Platform.PlatformScrollbars</c>).
/// Whatever the presentation, an <c>overflow: auto/scroll</c> container still scrolls.
/// </summary>
public enum ScrollbarStyle
{
    /// <summary>Always-visible track and thumb that take layout space (Windows, Linux).</summary>
    Classic,

    /// <summary>
    /// A thumb drawn over the content without taking layout space; shown while the container
    /// scrolls, then faded out (macOS).
    /// </summary>
    Overlay,

    /// <summary>Never drawn and takes no space (iOS, Android).</summary>
    None
}

/// <summary>
/// 滚动容器到达边界后，继续被推的增量如何呈现（ISSUE-135）。
/// </summary>
public enum OverscrollEffect
{
    /// <summary>越界增量被丢弃，画面在边界处硬停（CSS 初始值）。</summary>
    None,

    /// <summary>
    /// 橡皮筋：越界增量按阻尼转为内容的临时位移，松手后以弹簧回弹归零。
    /// 该位移只影响绘制与命中，不参与布局，也不改变 <c>scrollTop</c>/<c>scrollLeft</c>。
    /// </summary>
    Elastic,
    /// <summary>拖动触边时沿越界轴拉伸内容，松手后恢复。</summary>
    Stretch,
    /// <summary>触边时在滚动区域的边缘绘制渐隐光晕。</summary>
    Glow
}

/// <summary>
/// 文本装饰
/// </summary>
public enum TextDecoration
{
    None,
    Underline,
    Overline,
    LineThrough
}

public enum TextTransform { None, Uppercase, Lowercase, Capitalize }

/// <summary>
/// CSS <c>overflow-wrap</c>（旧称 <c>word-wrap</c>）：控制是否允许在单词内部断行以避免溢出。
/// </summary>
public enum OverflowWrap
{
    /// <summary>仅在正常的换行点（如空格）断行，长单词允许溢出。</summary>
    Normal,
    /// <summary>当单词整体放不下一行时，允许在其内部断行。</summary>
    BreakWord,
    /// <summary>可在任意字符间断行（软换行机会，包括收缩容器时）。</summary>
    Anywhere
}

/// <summary>
/// CSS <c>word-break</c>：控制断行时如何处理单词内部的断点。
/// </summary>
public enum WordBreak
{
    /// <summary>默认换行规则（仅在允许的断点处断行）。</summary>
    Normal,
    /// <summary>允许在任意字符间断行（等价于强制长单词逐字符断行）。</summary>
    BreakAll,
    /// <summary>对 CJK 文本不在字符间断行（对本引擎的拉丁文本等同 Normal）。</summary>
    KeepAll
}

/// <summary>
/// CSS <c>text-overflow</c>：单行文本溢出容器时的呈现方式（需配合 overflow: hidden + white-space: nowrap）。
/// </summary>
public enum TextOverflow
{
    /// <summary>在内容盒边缘裁剪溢出文本。</summary>
    Clip,
    /// <summary>用省略号（…）表示被裁剪的溢出文本。</summary>
    Ellipsis
}
public enum FontStyle { Normal, Italic, Oblique }
public enum WhiteSpace { Normal, Nowrap, Pre, PreWrap, PreLine }
/// <summary>
/// The mouse cursor over an element (CSS <c>cursor</c>). <see cref="None"/> hides it, for elements that draw
/// their own (a remote desktop's pointer); hosts without a mouse cursor ignore the value.
/// </summary>
public enum Cursor { Default, Pointer, Text, Wait, NotAllowed, Move, Help, None }
public enum Visibility { Visible, Hidden, Collapse }
/// <summary>
/// Whether an element is a hit-test target. <see cref="None"/> makes the element transparent
/// to pointer hits (taps pass through to whatever is behind it), while its descendants remain
/// hittable. Inherited, like CSS <c>pointer-events</c>.
/// </summary>
public enum PointerEvents { Auto, None }
public enum FlexWrap { Nowrap, Wrap, WrapReverse }
public enum AlignSelf { Auto, FlexStart, FlexEnd, Center, Stretch, Baseline }
/// <summary>多行/多列 flex 容器或 grid 容器的行/列级交叉轴分布。</summary>
public enum AlignContent
{
    /// <summary>CSS 初始值 normal：行为等同 <see cref="Stretch"/>（等分剩余空间增大各行/列交叉尺寸）。</summary>
    Normal,
    FlexStart,
    FlexEnd,
    Center,
    SpaceBetween,
    SpaceAround,
    Stretch
}
public enum UserSelect { Auto, None, Text, All }
public enum VerticalAlign { Baseline, Top, Middle, Bottom, TextTop, TextBottom }
public enum BoxSizing { ContentBox, BorderBox }

/// <summary>
/// 书写方向（CSS direction）。影响逻辑属性 inline 轴的起始/结束边映射
/// （margin-inline-start 等，见 ISSUE-103），段落的双向文本排序与 <c>text-align: start/end</c>，
/// 以及 flex 行方向的主轴起点（ISSUE-157）。
/// </summary>
public enum Direction
{
    /// <summary>从左到右（CSS 初始值 ltr）。</summary>
    Ltr,
    /// <summary>从右到左（rtl）。</summary>
    Rtl
}

/// <summary>
/// 书写模式（CSS writing-mode）。决定 inline/block 轴与物理水平/垂直轴的对应关系，
/// 是逻辑属性（inline-size、margin-block-start 等，见 ISSUE-103）的映射基础。
/// </summary>
public enum WritingMode
{
    /// <summary>水平书写，块方向自上而下（CSS 初始值 horizontal-tb）。</summary>
    HorizontalTb,
    /// <summary>垂直书写，块方向自右而左（vertical-rl）。</summary>
    VerticalRl,
    /// <summary>垂直书写，块方向自左而右（vertical-lr）。</summary>
    VerticalLr
}
public enum BackgroundRepeat { Repeat, RepeatX, RepeatY, NoRepeat }
public enum BackgroundSizeMode { Auto, Cover, Contain, Explicit }
public enum BackgroundPosition { LeftTop, CenterTop, RightTop, LeftCenter, Center, RightCenter, LeftBottom, CenterBottom, RightBottom }

/// <summary>
/// 表格布局算法（CSS table-layout 属性）
/// </summary>
public enum TableLayoutAlgorithm
{
    /// <summary>自动布局（默认）：根据内容计算列宽。</summary>
    Auto,
    /// <summary>固定布局：根据表格首行/colgroup 平均分配列宽，性能更好。</summary>
    Fixed
}

using Miko.Common;
using Miko.Core;
using Miko.Diagnostics;
using Miko.Styling;

namespace Miko.Layout;

/// <summary>
/// 布局盒子
/// </summary>
public class LayoutBox
{
    public LayoutBox() => LayoutAllocationDiagnostics.RecordLayoutBoxCreated();

    public Element Element { get; set; } = null!;
    public ComputedStyle ComputedStyle { get; set; } = null!;

    /// <summary>
    /// 文本类 input / textarea 的 <c>::placeholder</c> 计算样式（ISSUE-158）；没有规则匹配时为 null，
    /// 占位符按 UA 默认（灰色、宿主字体）绘制。与 <see cref="ComputedStyle"/> 同在样式阶段产出，
    /// 沿用计算样式的路径（样式复用、跨代搬运布局盒）必须一并带上它。
    /// </summary>
    public ComputedStyle? PlaceholderStyle { get; set; }

    // 盒子维度
    public BoxModel BoxModel { get; set; } = new();

    // 子盒子
    public List<LayoutBox> Children { get; set; } = new();

    // 布局类型
    public LayoutType Type { get; set; }

    // 滚动状态
    public float ScrollTop
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Element?.Owner?.InvalidateAccessibility();
        }
    }
    public float ScrollLeft
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Element?.Owner?.InvalidateAccessibility();
        }
    }

    // 瞬时越界量，负值对应左侧或顶部。与实际滚动位置分开存储。
    public float OverscrollX
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Element?.Owner?.InvalidateAccessibility();
        }
    }
    public float OverscrollY
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Element?.Owner?.InvalidateAccessibility();
        }
    }

    /// <summary>本容器是否开启了橡皮筋越界效果。</summary>
    public bool IsElastic => ComputedStyle.OverscrollEffect == OverscrollEffect.Elastic;

    internal bool HasOverscrollEffect => ComputedStyle.OverscrollEffect is
        OverscrollEffect.Elastic or OverscrollEffect.Stretch or OverscrollEffect.Glow;

    internal float ElasticOffsetX => IsElastic ? OverscrollX : 0f;
    internal float ElasticOffsetY => IsElastic ? OverscrollY : 0f;

    /// <summary>当前是否有越界效果。</summary>
    public bool HasOverscroll => OverscrollX != 0f || OverscrollY != 0f;

    // 内容实际尺寸（可能超出 Content 区域）
    public float ScrollableContentWidth { get; set; }
    public float ScrollableContentHeight { get; set; }

    // ---- 行内盒的逐行片段（ISSUE-126）----
    // 非替换 inline 盒在行内格式化上下文中是「透明」的：其内容参与父级行内流、可跨多行断开，
    // 因此它自身的可视几何不是单个矩形，而是每条行盒上一段矩形（浏览器的 inline box fragment）。
    // 元素存**绝对坐标的 border box** 矩形（不像 TextNode.LayoutFragments 那样相对内容盒原点——
    // 跨行 inline 盒没有单一内容盒可作基准）；BoxModel.Content 仍是全部片段的并集，
    // 供 ScrollableContent* 度量、绝对定位包含块等既有消费者使用。
    // 为 null 表示未经行内断行（inline-block / flex 项 / 块级盒等），按 BorderBox 单矩形绘制。
    internal List<RectF>? InlineFragments;

    // 是否需要显示滚动条
    // ScrollableContent* 表示包含内边距的滚动区域，因此与 padding box 的视口尺寸比较。
    public bool HasVerticalScrollbar => ComputedStyle.OverflowY == Overflow.Scroll ||
        (ComputedStyle.OverflowY == Overflow.Auto && ScrollableContentHeight > BoxModel.PaddingBox.Height + 0.01f);
    public bool HasHorizontalScrollbar => ComputedStyle.OverflowX == Overflow.Scroll ||
        (ComputedStyle.OverflowX == Overflow.Auto && ScrollableContentWidth > BoxModel.PaddingBox.Width + 0.01f);

    // scrollbar-width and the platform's ScrollbarStyle control presentation only. A hidden
    // scrollbar remains a scroll container. An overlay scrollbar "shows" even while faded out:
    // whether it is visible right now is engine runtime state (OverlayScrollbarActivity).
    public bool ShowsVerticalScrollbar => HasVerticalScrollbar && GetScrollbarThickness(ComputedStyle) > 0f;
    public bool ShowsHorizontalScrollbar => HasHorizontalScrollbar && GetScrollbarThickness(ComputedStyle) > 0f;

    /// <summary>Whether this box's scrollbars are overlay scrollbars (ISSUE-156).</summary>
    public bool UsesOverlayScrollbars => ComputedStyle.ScrollbarStyle == ScrollbarStyle.Overlay;

    // 滚动条轨道的绘制/命中厚度。
    public float VerticalScrollbarThickness => ShowsVerticalScrollbar ? GetScrollbarThickness(ComputedStyle) : 0f;
    public float HorizontalScrollbarThickness => ShowsHorizontalScrollbar ? GetScrollbarThickness(ComputedStyle) : 0f;

    // 滚动条从可视区里占走的宽度（ISSUE-156）：只有 Classic 滚动条占位；overlay 盖在内容之上，
    // 不缩小裁剪区，也不改变最大滚动量。内容裁剪、最大滚动量与 scroll-into-view 用它，
    // 轨道几何（绘制、命中、拖拽）用上面的 *Thickness。
    public float VerticalScrollbarGutter => ShowsVerticalScrollbar ? GetScrollbarGutter(ComputedStyle) : 0f;
    public float HorizontalScrollbarGutter => ShowsHorizontalScrollbar ? GetScrollbarGutter(ComputedStyle) : 0f;

    // Prevent scroll-state restoration from overwriting a component's explicit initial position.
    internal bool InitialScrollTopApplied { get; set; }

    // ---- position: sticky（ISSUE-159）----
    // 当前已施加到本盒几何上的粘性偏移。偏移随滚动逐帧重算并增量平移（见 StickyPositioning），
    // 布局缓存复用同一棵盒树时靠它还原常规流位置；新建的盒子为 0。
    internal float StickyOffsetX;
    internal float StickyOffsetY;

    // 仅布局根持有：整棵树的粘性盒及其参照（文档先序）。没有粘性盒时为 null。
    internal StickyPositioning.BoxSet? StickyBoxes;

    // 仅布局根持有：整棵树的视口观察者（ISSUE-151，文档先序）。没有观察者时为 null。
    internal ViewportObservers.Set? ViewportObserverSet;

    // ---- 内在尺寸测量缓存（ISSUE-132）----
    //
    // Flex 布局要知道每个子项的「内容自然尺寸」（flex-basis: auto / width: auto），做法是以
    // (null, null) 约束把该子项**整棵子树**预排一遍，再读它的内容盒——见
    // FlexLayout.ComputeFlexBasis。问题在于同一个子项在一次布局里会被这样测量**多次**：
    // PartitionIntoLines 分行时一次、LayoutLine 求解主轴尺寸时又一次，随后才是真正的排布。
    //
    // 每一层 flex 容器都这样对下一层做 2 次以上的完整子树预排，于是派发次数**逐层翻倍**：
    // 实测嵌套 n 层 flex、总共 n+2 个节点时，一次布局的派发数是 2^(n+1)
    // （depth 1→4 次、3→22、5→94、7→382）。真实的 Ionic RangePage 里
    // ion-page → item-native → item-inner → input-wrapper → ion-range → range-wrapper →
    // native-wrapper → range-knob-handle 共 7 层 flex 嵌套，87 个元素的页面一帧要派发
    // 12905 次、同一个盒子被排布 1276 遍，约 2 MB 分配——这才是拖动 IonRange 时 G2 暴涨的根因。
    //
    // 修复：内在尺寸只取决于子树自身内容，与外部约束无关，因此在**一次布局遍历内**测一次就够。
    // 这里按「测量代号」缓存结果：代号由 LayoutDispatcher 在每次顶层布局开始时递增，
    // 因此缓存天然限定在单次布局内，跨帧不会漏掉 DOM 变化。
    internal long IntrinsicMeasureStamp = -1;
    // Intrinsic sizing can encounter a cyclic flex/inline dependency while a
    // subtree is being measured. Guard the re-entrant request so it reuses the
    // box's current geometry instead of recursively laying out the same tree.
    internal bool IntrinsicMeasuring;
    internal float IntrinsicContentWidth;
    internal float IntrinsicContentHeight;

    // 两轴都由对边偏移定型的脱离流盒子，其常规流布局被推迟到定位阶段（ISSUE-151，见
    // LayoutDispatcher.IsSizedByInsets）：此时盒子只是静态位置上的空矩形，边距尚未求值，
    // 由 LayoutEngine.ResolveOutOfFlowSize 按真实包含块求出边距并排布整棵子树。
    internal bool OutOfFlowLayoutDeferred;

    // Classic 滚动条宽度（占用布局空间）
    public const float ScrollbarThickness = 12f;
    public const float ThinScrollbarThickness = 6f;

    // Overlay 滚动条轨道宽度（不占布局空间；滑块在轨道内各留 2px，即 7px / 3px 宽）。
    public const float OverlayScrollbarThickness = 11f;
    public const float ThinOverlayScrollbarThickness = 7f;

    /// <summary>轨道厚度：<c>scrollbar-width</c> 选粗细，平台的 <see cref="ScrollbarStyle"/> 选样式。</summary>
    public static float GetScrollbarThickness(ComputedStyle style)
    {
        if (style.ScrollbarWidth == ScrollbarWidth.None) return 0f;
        bool thin = style.ScrollbarWidth == ScrollbarWidth.Thin;
        return style.ScrollbarStyle switch
        {
            ScrollbarStyle.None => 0f,
            ScrollbarStyle.Overlay => thin ? ThinOverlayScrollbarThickness : OverlayScrollbarThickness,
            _ => thin ? ThinScrollbarThickness : ScrollbarThickness,
        };
    }

    /// <summary>布局要为滚动条预留的宽度：只有 Classic 滚动条占位（ISSUE-156）。</summary>
    public static float GetScrollbarGutter(ComputedStyle style)
        => style.ScrollbarStyle == ScrollbarStyle.Classic ? GetScrollbarThickness(style) : 0f;

    public override string ToString() => $"LayoutBox({Element.TagName}, Type: {Type})";
}

using Miko.Common;

namespace Miko.Core.DomElements;

/// <summary>
/// 锚点（超链接）元素
/// </summary>
public class AnchorElement : Element
{
    public override string TagName => "a";

    /// <summary>
    /// 链接目标 URL
    /// </summary>
    public string? Href
    {
        get;
        set => SetAccessibleValue(ref field, value);
    }

    /// <summary>
    /// 链接打开方式（_self, _blank, _parent, _top）
    /// </summary>
    public string? Target { get; set; }

    /// <summary>
    /// 链接与目标之间的关系（如 noopener, noreferrer）
    /// </summary>
    public string? Rel { get; set; }
}

/// <summary>
/// 按钮元素
/// </summary>
public class ButtonElement : Element
{
    public override string TagName => "button";
}

/// <summary>
/// 输入框元素
/// </summary>
public class InputElement : Element, ITextEditable
{
    public override string TagName => "input";

    /// <summary>
    /// 输入框类型，默认为 Text
    /// </summary>
    public InputType Type
    {
        get;
        set => SetAccessibleValue(ref field, value);
    } = InputType.Text;

    /// <summary>
    /// input 在文本类类型（text / password / search / number）下接受键盘文本编辑；
    /// checkbox / radio / range 不是文本控件，不参与编辑。禁用的 input 不可编辑（HTML 语义；
    /// ISSUE-153 之后标记里的 <c>disabled</c> 才真正生效，此前只靠 pointer-events 挡住点击）。
    /// </summary>
    public bool IsEditable => !IsDisabled && !ReadOnly &&
        Type is InputType.Text or InputType.Password or InputType.Search or InputType.Number;

    /// <summary>
    /// HTML <c>readonly</c>：可以获得焦点（光标、选区、失焦事件照常），但不接受编辑
    /// （<see cref="IsEditable"/> 为 false，也不弹出软键盘）。ISSUE-153 之前 Ionic 用
    /// <c>pointer-events: none</c> 代替它，于是只读输入框连焦点都拿不到。
    /// </summary>
    public bool ReadOnly
    {
        get;
        set => SetAccessibleValue(ref field, value);
    }

    /// <summary>
    /// HTML <c>maxlength</c>：用户输入最多到这么多个 UTF-16 码元（与浏览器一致），超出部分在插入时
    /// 按整个字素簇截掉，不会留下半个 emoji；从代码赋的 <see cref="Value"/> 不受限制。null 表示不限。
    /// </summary>
    public int? MaxLength { get; set; }

    /// <summary>
    /// input 始终为单行控件。
    /// </summary>
    public bool IsMultiline => false;

    private string? _value;

    /// <summary>
    /// 输入框的值。
    /// <para>由外部（组件参数 / <c>value</c> 属性）赋值即视为「声明值」，见
    /// <see cref="DeclaredValue"/>；用户键入经 <see cref="InsertText"/> 等方法写入，不改变声明值。</para>
    /// </summary>
    public string? Value
    {
        get => _value;
        set
        {
            SetUserValue(value);
            DeclaredValue = value;
        }
    }

    /// <summary>
    /// 最近一次由外部<b>声明</b>的值（组件参数或 <c>value</c> 属性），与用户键入无关。
    /// <para>重渲染时用它判断「新树是否声明了值」：为 <c>null</c> 说明没有声明（<c>value</c>
    /// 属性缺席），用户键入的内容应当保留；有声明（含 <see cref="string.Empty"/>，如清除按钮）
    /// 则以其为准。对齐浏览器：缺席的属性不会去动元素上的当前值，因此祖先重渲染不会冲掉用户
    /// 正在输入的内容（ISSUE-121：页面级重渲染清空了未绑定的兄弟输入框）。</para>
    /// </summary>
    internal string? DeclaredValue { get; private set; }

    /// <summary>用户键入路径：只改值，不动声明值。</summary>
    private void SetUserValue(string? value)
    {
        if (_value == value) return;
        _value = value;
        Owner?.InvalidateAccessibility();
    }

    /// <summary>
    /// 占位符文本
    /// </summary>
    public string? Placeholder
    {
        get;
        set => SetAccessibleValue(ref field, value);
    }

    /// <summary>
    /// 是否选中（用于 Checkbox 和 Radio）
    /// </summary>
    public bool Checked
    {
        get;
        set => SetAccessibleValue(ref field, value);
    }

    /// <summary>
    /// 最小值（用于 Range）
    /// </summary>
    public float Min
    {
        get;
        set => SetAccessibleValue(ref field, value);
    } = 0;

    /// <summary>
    /// 最大值（用于 Range）
    /// </summary>
    public float Max
    {
        get;
        set => SetAccessibleValue(ref field, value);
    } = 100;

    /// <summary>
    /// 当前数值（用于 Range）
    /// </summary>
    public float NumericValue
    {
        get;
        set => SetAccessibleValue(ref field, value);
    } = 50;

    /// <summary>
    /// 光标位置：<see cref="Value"/> 中的 UTF-16 码元索引（见 <see cref="ITextEditable"/> 的单位说明）。
    /// </summary>
    public int CursorPosition { get; set; }

    /// <summary>
    /// 把整段文本插入到当前光标位置；超出 <see cref="MaxLength"/> 的字素簇整个丢弃。
    /// </summary>
    public void InsertText(string text)
    {
        var current = Value ?? string.Empty;
        text = TextEditing.LimitInsertion(text, current.Length, MaxLength);
        if (text.Length == 0) return;
        var pos = TextEditing.SnapToBoundary(current, CursorPosition);
        SetUserValue(current.Insert(pos, text));
        CursorPosition = pos + text.Length;
        IsDirty = true;
    }

    /// <summary>
    /// 删除光标前一个字素簇
    /// </summary>
    public bool Backspace()
    {
        var current = Value ?? string.Empty;
        var pos = TextEditing.SnapToBoundary(current, CursorPosition);
        if (pos == 0) return false;
        var start = TextEditing.PreviousBoundary(current, pos);
        SetUserValue(current.Remove(start, pos - start));
        CursorPosition = start;
        IsDirty = true;
        return true;
    }

    /// <summary>
    /// 删除光标后一个字素簇
    /// </summary>
    public bool Delete()
    {
        var current = Value ?? string.Empty;
        var pos = TextEditing.SnapToBoundary(current, CursorPosition);
        if (pos >= current.Length) return false;
        var end = TextEditing.NextBoundary(current, pos);
        SetUserValue(current.Remove(pos, end - pos));
        CursorPosition = pos;
        IsDirty = true;
        return true;
    }

    /// <summary>
    /// 将光标移动到文本末尾
    /// </summary>
    public void MoveCursorToEnd()
    {
        CursorPosition = (Value ?? string.Empty).Length;
    }

    /// <summary>
    /// 除交互状态标志位外，还接过光标位置：它由键盘输入推进，组件重渲染不会重新写入
    /// （<c>Value</c> 会，光标位置不会），丢掉它会让光标跳回行首（ISSUE-121）。
    /// 位置按新值夹取并退到字素簇边界——重渲染可能同时改变了 <see cref="Value"/>。
    /// </summary>
    protected internal override void CopyInteractionStateFrom(Element old)
    {
        base.CopyInteractionStateFrom(old);
        if (old is not InputElement oldInput) return;

        // 新树<b>没有</b>声明值（value 属性缺席）时，保留用户键入的内容——对齐浏览器：
        // 缺席的属性不会去动元素上的当前值。未绑定的输入框其文本只活在元素上，而页面级重渲染
        // 会重建一个 Value 参数为 null 的新组件实例，不保留就等于被清空（ISSUE-121 问题 2）。
        // 显式声明（含 string.Empty，如清除按钮）视为组件的明确意图，照旧覆盖。
        if (DeclaredValue is null)
            SetUserValue(oldInput.Value);

        CursorPosition = TextEditing.SnapToBoundary(Value ?? string.Empty, oldInput.CursorPosition);
    }

    /// <summary>公开属性已整体搬过来；<see cref="Value"/> 的 setter 会把值记成声明值，这里还原两者。</summary>
    private protected override void AdoptStateCore(Element source)
    {
        var input = (InputElement)source;
        _value = input._value;
        DeclaredValue = input.DeclaredValue;
    }
}

/// <summary>
/// 多行文本输入框元素 (textarea)。
///
/// 与 <see cref="InputElement"/>（单行）不同，textarea 支持多行文本：其内容高度默认由
/// <see cref="Rows"/> 行文本撑起（见 UA 默认样式），并支持插入换行符。文本编辑逻辑
/// （插入 / 删除 / 光标移动）与 <see cref="InputElement"/> 保持一致的语义。
///
/// HTML 中 textarea 的初始文本写在标签内容里而非 value 属性，因此
/// <see cref="Miko.Components.RenderTreeBuilder"/> 会把其子文本节点回收进 <see cref="Value"/>，
/// 使这些文本不作为普通子节点参与布局，而是作为可编辑内容由本元素统一渲染。
/// </summary>
public class TextAreaElement : Element, ITextEditable
{
    public override string TagName => "textarea";

    private string? _value;

    /// <summary>
    /// 文本内容。外部赋值即「声明值」，见 <see cref="InputElement.DeclaredValue"/> 的说明。
    /// </summary>
    public string? Value
    {
        get => _value;
        set
        {
            SetValueCore(value);
            DeclaredValue = value;
        }
    }

    /// <summary>见 <see cref="InputElement.DeclaredValue"/>。</summary>
    internal string? DeclaredValue { get; private set; }

    /// <summary>用户键入路径：只改值，不动声明值。</summary>
    private void SetUserValue(string? value) => SetValueCore(value);

    private void SetValueCore(string? value)
    {
        if (_value == value) return;
        _value = value;
        Owner?.InvalidateAccessibility();
        // 自动长高时文本决定盒子高度：值一变就必须重排。只记内容账——没有选择器读 textarea 的值，
        // 计算样式不受影响（见 MutationTracker.BumpContent）。不长高时值只影响绘制，照旧不记账。
        if (AutoGrow) BumpContentVersion();
    }

    private bool _autoGrow;

    /// <summary>
    /// When true, the auto height fits the soft-wrapped text — at least <see cref="Rows"/> lines,
    /// more as the text grows (CSS <c>field-sizing: content</c> for the block axis). The width is
    /// unchanged.
    /// </summary>
    public bool AutoGrow
    {
        get => _autoGrow;
        set
        {
            if (_autoGrow == value) return;
            _autoGrow = value;
            BumpContentVersion();
        }
    }

    /// <summary>
    /// textarea 接受键盘文本编辑，禁用时除外（见 InputElement.IsEditable）。
    /// </summary>
    public bool IsEditable => !IsDisabled && !ReadOnly;

    /// <summary>见 <see cref="InputElement.ReadOnly"/>。</summary>
    public bool ReadOnly
    {
        get;
        set => SetAccessibleValue(ref field, value);
    }

    /// <summary>见 <see cref="InputElement.MaxLength"/>。</summary>
    public int? MaxLength { get; set; }

    /// <summary>
    /// textarea 是多行控件（回车插入换行）。
    /// </summary>
    public bool IsMultiline => true;

    /// <summary>
    /// 占位符文本
    /// </summary>
    public string? Placeholder
    {
        get;
        set => SetAccessibleValue(ref field, value);
    }

    /// <summary>
    /// 可见行数（默认 2，与浏览器一致），用于自动高度计算
    /// </summary>
    public int Rows { get; set; } = 2;

    /// <summary>
    /// 可见列数（默认 20，与浏览器一致），用于自动宽度计算
    /// </summary>
    public int Cols { get; set; } = 20;

    /// <summary>
    /// 光标位置：<see cref="Value"/> 中的 UTF-16 码元索引（见 <see cref="ITextEditable"/> 的单位说明）。
    /// </summary>
    public int CursorPosition { get; set; }

    /// <summary>
    /// 把整段文本插入到当前光标位置；超出 <see cref="MaxLength"/> 的字素簇整个丢弃。
    /// </summary>
    public void InsertText(string text)
    {
        var current = Value ?? string.Empty;
        text = TextEditing.LimitInsertion(text, current.Length, MaxLength);
        if (text.Length == 0) return;
        var pos = TextEditing.SnapToBoundary(current, CursorPosition);
        SetUserValue(current.Insert(pos, text));
        CursorPosition = pos + text.Length;
        IsDirty = true;
    }

    /// <summary>
    /// 删除光标前一个字素簇（<c>\r\n</c> 算一个）
    /// </summary>
    public bool Backspace()
    {
        var current = Value ?? string.Empty;
        var pos = TextEditing.SnapToBoundary(current, CursorPosition);
        if (pos == 0) return false;
        var start = TextEditing.PreviousBoundary(current, pos);
        SetUserValue(current.Remove(start, pos - start));
        CursorPosition = start;
        IsDirty = true;
        return true;
    }

    /// <summary>
    /// 删除光标后一个字素簇
    /// </summary>
    public bool Delete()
    {
        var current = Value ?? string.Empty;
        var pos = TextEditing.SnapToBoundary(current, CursorPosition);
        if (pos >= current.Length) return false;
        var end = TextEditing.NextBoundary(current, pos);
        SetUserValue(current.Remove(pos, end - pos));
        CursorPosition = pos;
        IsDirty = true;
        return true;
    }

    /// <summary>
    /// 将光标移动到文本末尾
    /// </summary>
    public void MoveCursorToEnd()
    {
        CursorPosition = (Value ?? string.Empty).Length;
    }

    /// <summary>见 <see cref="InputElement.CopyInteractionStateFrom"/>（同款文本与光标位置迁移）。</summary>
    protected internal override void CopyInteractionStateFrom(Element old)
    {
        base.CopyInteractionStateFrom(old);
        if (old is not TextAreaElement oldTextArea) return;

        if (DeclaredValue is null)
            SetUserValue(oldTextArea.Value);

        CursorPosition = TextEditing.SnapToBoundary(Value ?? string.Empty, oldTextArea.CursorPosition);
    }

    /// <summary>见 <see cref="InputElement"/> 的同名方法。</summary>
    private protected override void AdoptStateCore(Element source)
    {
        var textArea = (TextAreaElement)source;
        AutoGrow = textArea.AutoGrow;
        SetValueCore(textArea._value);
        DeclaredValue = textArea.DeclaredValue;
    }
}

/// <summary>
/// 下拉选择框元素
/// </summary>
public class SelectElement : Element
{
    public override string TagName => "select";

    private int _selectedIndex = -1;
    private bool _isOpen;

    /// <summary>
    /// 当前选中的选项索引
    /// </summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (_selectedIndex != value)
            {
                _selectedIndex = value;
                Owner?.InvalidateAccessibility();
                IsDirty = true;
            }
        }
    }

    /// <summary>
    /// 当前选中的值
    /// </summary>
    public string? Value
    {
        get
        {
            var option = GetSelectedOption();
            return option?.Value ?? option?.TextContent;
        }
        set
        {
            var options = GetAllOptions();
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Value == value || (options[i].Value == null && options[i].TextContent == value))
                {
                    SelectedIndex = i;
                    return;
                }
            }
            SelectedIndex = -1;
        }
    }

    /// <summary>
    /// 标记中声明的 <c>value</c> 属性（ISSUE-153 问题 3）。选项是 select 的子元素、晚于属性构建，
    /// 因此 <c>RenderTreeBuilder</c> 先记在这里，select 闭合、选项齐全后再写入 <see cref="Value"/>。
    /// </summary>
    internal string? DeclaredValue { get; set; }

    /// <summary>
    /// 是否允许多选
    /// </summary>
    public bool Multiple { get; set; }

    /// <summary>
    /// 可见选项数量（用于多选模式）
    /// </summary>
    public int Size { get; set; } = 1;

    /// <summary>
    /// 下拉框是否展开
    /// </summary>
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen != value)
            {
                _isOpen = value;
                Owner?.InvalidateAccessibility();
                IsDirty = true;
            }
        }
    }

    /// <summary>
    /// 切换下拉框展开状态
    /// </summary>
    public void Toggle()
    {
        if (!IsDisabled)
        {
            IsOpen = !IsOpen;
        }
    }

    /// <summary>
    /// 选择指定索引的选项并关闭下拉框
    /// </summary>
    /// <param name="index">选项索引</param>
    /// <returns>如果选择成功且值发生变化返回 true</returns>
    public bool SelectOption(int index)
    {
        var options = GetAllOptions();
        if (index >= 0 && index < options.Count && !options[index].IsDisabled)
        {
            var oldValue = Value;
            SelectedIndex = index;
            IsOpen = false;

            // Return true if value changed (for OnChange event)
            return oldValue != Value;
        }
        return false;
    }

    /// <summary>
    /// 关闭下拉框
    /// </summary>
    public void Close()
    {
        IsOpen = false;
    }

    /// <summary>
    /// 处理失去焦点事件的默认行为
    /// </summary>
    public void HandleBlur()
    {
        Close();
    }

    /// <summary>
    /// 获取所有选项（包括optgroup中的选项）
    /// </summary>
    public List<OptionElement> GetAllOptions()
    {
        var options = new List<OptionElement>();
        CollectOptions(this, options);
        return options;
    }

    /// <summary>
    /// 获取当前选中的选项
    /// </summary>
    public OptionElement? GetSelectedOption()
    {
        var options = GetAllOptions();
        if (SelectedIndex >= 0 && SelectedIndex < options.Count)
        {
            return options[SelectedIndex];
        }
        return options.FirstOrDefault(o => o.Selected);
    }

    /// <summary>
    /// 获取显示文本
    /// </summary>
    public string GetDisplayText()
    {
        var option = GetSelectedOption();
        return option?.TextContent ?? string.Empty;
    }

    private void CollectOptions(Element parent, List<OptionElement> options)
    {
        foreach (var child in parent.Children)
        {
            if (child is OptionElement option)
            {
                options.Add(option);
            }
            else if (child is OptGroupElement)
            {
                CollectOptions(child, options);
            }
        }
    }
}

/// <summary>
/// 选项分组元素
/// </summary>
public class OptGroupElement : Element
{
    public override string TagName => "optgroup";

    /// <summary>
    /// 分组标签
    /// </summary>
    public string? Label
    {
        get;
        set => SetAccessibleValue(ref field, value);
    }
}

/// <summary>
/// 选项元素
/// </summary>
public class OptionElement : Element
{
    public override string TagName => "option";

    /// <summary>
    /// 选项值（如果未设置，则使用 TextContent）
    /// </summary>
    public string? Value
    {
        get;
        set => SetAccessibleValue(ref field, value);
    }

    /// <summary>
    /// 是否选中
    /// </summary>
    public bool Selected
    {
        get;
        set => SetAccessibleValue(ref field, value);
    }
}

/// <summary>
/// 标签元素，用于关联表单控件
/// </summary>
public class LabelElement : Element
{
    public override string TagName => "label";

    /// <summary>
    /// 关联的表单控件 ID
    /// </summary>
    public string? For
    {
        get;
        set => SetAccessibleValue(ref field, value);
    }
}

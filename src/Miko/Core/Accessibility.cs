using System.Runtime.CompilerServices;
using Miko.Common;
using Miko.Core.DomElements;
using Miko.Events;
using Miko.Styling;

namespace Miko.Core;

/// <summary>Query on the engine thread. Native hosts use the controller's synchronized snapshot.</summary>
public interface IAccessibilityManager
{
    AccessibilityTree GetTree();
    /// <summary>Raised once per dirty interval. Schedule a refresh after mutations and layout finish.</summary>
    event Action? Invalidated;
}

public sealed record AccessibilityNode(int Id, int ParentId, string Role, string Name, RectF Bounds,
    IReadOnlyList<AccessibilityNode> Children)
{
    public string? Description { get; init; }
    public string? Value { get; init; }
    public bool Disabled { get; init; }
    public bool Focused { get; init; }
    public bool Focusable { get; init; }
    public bool Clickable { get; init; }
    public bool Password { get; init; }
    public bool ReadOnly { get; init; }
    public bool? Checked { get; init; }
    public bool Mixed { get; init; }
    public bool? Expanded { get; init; }
    public bool? Selected { get; init; }
    public bool Required { get; init; }
    public string? Live { get; init; }
}

public sealed class AccessibilityTree
{
    private readonly Dictionary<int, AccessibilityNode> _nodes = [];
    public AccessibilityNode? Root { get; }
    public AccessibilityNode? Find(int id) => _nodes.GetValueOrDefault(id);

    public AccessibilityTree(AccessibilityNode? root)
    {
        Root = root;
        if (root != null) Index(root);
    }

    private void Index(AccessibilityNode node)
    {
        _nodes.Add(node.Id, node);
        foreach (var child in node.Children) Index(child);
    }

    public AccessibilityNode? HitTest(float x, float y)
    {
        AccessibilityNode? Hit(AccessibilityNode node)
        {
            for (int i = node.Children.Count - 1; i >= 0; --i)
                if (Hit(node.Children[i]) is { } hit) return hit;
            var r = node.Bounds;
            return x >= r.Left && y >= r.Top && x < r.Right && y < r.Bottom ? node : null;
        }
        return Root == null ? null : Hit(Root);
    }
}

public partial class MikoEngine
{
    private AccessibilityManager? _accessibility;
    public IAccessibilityManager Accessibility => AccessibilityManager;
    internal AccessibilityManager AccessibilityManager => _accessibility ??= new(this);
}

internal sealed class AccessibilityManager(MikoEngine engine) : IAccessibilityManager
{
    // Neither stable IDs nor old native snapshots keep discarded DOM subtrees alive.
    private sealed record Identity(int Id);
    private ConditionalWeakTable<Element, Identity>? _ids;
    private int _nextId;
    private AccessibilityTree? _tree;
    private Dictionary<int, Element>? _targets;
    public event Action? Invalidated;

    public AccessibilityTree GetTree()
    {
        if (_tree != null) return _tree;
        if (_ids == null)
        {
            _ids = new();
            engine.Mutations.AccessibilityChanged = Invalidate;
        }
        _targets = [];
        var root = engine.GetRoot();
        if (root == null) return _tree = new(null);
        var builder = new AccessibilityTreeBuilder(e =>
        {
            int id = _ids.GetValue(e, _ => new(++_nextId)).Id;
            _targets.Add(id, e);
            return id;
        });
        return _tree = new(builder.Build(root));
    }

    internal Element? Resolve(int id)
    {
        GetTree();
        return _targets?.GetValueOrDefault(id);
    }

    private void Invalidate()
    {
        if (_tree == null) return;
        _tree = null;
        _targets = null;
        Invalidated?.Invoke();
    }
}

internal sealed class AccessibilityTreeBuilder(Func<Element, int> identify)
{
    private readonly Dictionary<string, Element> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Element>> _labels = new(StringComparer.Ordinal);

    public AccessibilityNode? Build(Element root)
    {
        Index(root);
        List<AccessibilityNode> result = [];
        Visit(root, 0, result, 0, 0, false);
        return result.SingleOrDefault();
    }

    private void Index(Element e)
    {
        if (!string.IsNullOrEmpty(e.Id)) _byId.TryAdd(e.Id, e);
        if (e is LabelElement { For: { Length: > 0 } target })
        {
            if (!_labels.TryGetValue(target, out var labels)) _labels[target] = labels = [];
            labels.Add(e);
        }
        foreach (var child in e.Children) Index(child);
    }

    private static bool Hidden(Element e)
    {
        var style = e.LayoutBox?.ComputedStyle;
        return e.AriaHidden == true ||
            e.GetAccessibilityAttribute("hidden") is { } hidden && !hidden.Equals("false", StringComparison.OrdinalIgnoreCase) ||
            (style?.Display ?? e.Style?.Display.ValueOrNull()) == Display.None ||
            (style?.Visibility ?? e.Style?.Visibility.ValueOrNull()) is Visibility.Hidden or Visibility.Collapse;
    }

    private static string Normalize(string text) =>
        string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Text(Element e, bool includeHidden = false)
    {
        if (!includeHidden && Hidden(e)) return "";
        if (e is TextNode t) return Normalize(t.Text);
        if (!string.IsNullOrWhiteSpace(e.AriaLabel)) return Normalize(e.AriaLabel);
        if (e is ImageElement) return e.GetAccessibilityAttribute("alt") ?? "";
        return Normalize(string.Join(" ", e.Children.Select(c => Text(c, includeHidden))));
    }

    // IDREF traversal is deliberately one hop: self references and cycles terminate.
    private string? References(string? ids)
    {
        if (string.IsNullOrWhiteSpace(ids)) return null;
        var result = new List<string>();
        foreach (var id in ids.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct())
            if (_byId.TryGetValue(id, out var target) && Text(target, true) is { Length: > 0 } text)
                result.Add(text);
        return result.Count == 0 ? null : string.Join(" ", result);
    }

    private string? Label(Element e)
    {
        if (e is not (InputElement or SelectElement or TextAreaElement)) return null;
        if (e.Id != null && _labels.TryGetValue(e.Id, out var labels))
            return string.Join(" ", labels.Select(l => Text(l)));
        for (var p = e.Parent; p != null; p = p.Parent)
            if (p is LabelElement { For: null }) return Text(p);
        return null;
    }

    private static string? ImplicitRole(Element e) => e switch
    {
        InputElement input => input.Type switch
        {
            InputType.Radio => "radio", InputType.Checkbox => "checkbox", InputType.Range => "slider",
            InputType.Search => "searchbox", InputType.Number => "spinbutton", _ => "textbox"
        },
        AnchorElement { Href: not null } => "link",
        SelectElement select => select.Multiple || select.Size > 1 ? "listbox" : "combobox",
        _ => e.TagName switch
        {
            "#text" => "text", "button" => "button", "textarea" => "textbox",
            "h1" or "h2" or "h3" or "h4" or "h5" or "h6" => "heading",
            "img" => "img", "ul" or "ol" => "list", "li" => "listitem",
            "table" => "table", "tr" => "row", "td" => "cell", "th" => "columnheader",
            "thead" or "tbody" or "tfoot" => "rowgroup", "option" => "option",
            "nav" => "navigation", "main" or "form" or "article" => e.TagName,
            _ => null
        }
    };

    // Delegated click handlers (e.g. Ionic page shells) must not swallow nested controls.
    private static bool HasInteractiveDescendant(Element e)
    {
        foreach (var child in e.Children)
            if (child is InputElement or ButtonElement or TextAreaElement or SelectElement or AnchorElement ||
                child.Role is not (null or "presentation" or "none") || child.HasListenerFor(EventTypes.Click) ||
                HasInteractiveDescendant(child)) return true;
        return false;
    }

    private void Visit(Element e, int parent, List<AccessibilityNode> output, float x, float y, bool disabled)
    {
        if (Hidden(e)) return;
        string? Attr(string key) => e.GetAccessibilityAttribute(key);
        bool? Flag(string key) => bool.TryParse(Attr(key), out var value) ? value : null;

        var box = e.LayoutBox;
        var bounds = box?.BoxModel.BorderBox ?? default;
        if (e is TextNode && (bounds.Width <= 0 || bounds.Height <= 0))
            bounds = e.Parent?.LayoutBox?.BoxModel.BorderBox ?? bounds;
        bounds.X -= x;
        bounds.Y -= y;
        x += (box?.ScrollLeft ?? 0) + (box?.ElasticOffsetX ?? 0);
        y += (box?.ScrollTop ?? 0) + (box?.ElasticOffsetY ?? 0);
        disabled |= e.HasState(ElementState.Disabled) || Flag("aria-disabled") == true;

        var role = e.Role?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant();
        bool click = e.HasListenerFor(EventTypes.Click);
        bool focus = Attr("tabindex") != null || e.HasState(ElementState.Focus);
        if (role is "presentation" or "none")
            role = click || focus || e is ButtonElement or InputElement or TextAreaElement or SelectElement ? null : "none";
        role ??= ImplicitRole(e);
        if (role == null && click)
        {
            if (HasInteractiveDescendant(e)) click = false;
            else role = "button";
        }
        var title = Attr("title");
        var explicitName = References(Attr("aria-labelledby")) ?? e.AriaLabel;
        if (role == "img" && Attr("alt") == "" && explicitName == null && !click && !focus) return;
        if (role == "none") role = null;
        if (parent == 0) role ??= "document";
        else if (role == null && (explicitName != null || title != null || focus || Attr("aria-live") != null)) role = "group";
        if (role == null)
        {
            foreach (var child in e.Children) Visit(child, parent, output, x, y, disabled);
            return;
        }

        var input = e as InputElement;
        bool password = input?.Type == InputType.Password;
        bool atomic = role is "text" or "button" or "checkbox" or "radio" or "switch" or "link"
            or "heading" or "img" or "tab" or "option" or "menuitem" or "slider" or "progressbar";
        var name = explicitName ?? Label(e) ?? Attr("alt");
        if (string.IsNullOrWhiteSpace(name) && atomic) name = Text(e);
        if (string.IsNullOrWhiteSpace(name)) name = title ?? input?.Placeholder ?? (e as TextAreaElement)?.Placeholder ?? "";
        if (role == "text" && name.Length == 0) return;
        var value = Attr("aria-valuetext") ?? Attr("aria-valuenow") ?? (e switch
        {
            InputElement { Type: InputType.Range } range => range.NumericValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
            InputElement { Type: InputType.Checkbox or InputType.Radio } => null,
            InputElement field => field.Value,
            TextAreaElement area => area.Value,
            SelectElement select => select.GetDisplayText(),
            _ => null
        });
        int id = identify(e);
        List<AccessibilityNode> children = [];
        if (!atomic && e is not (InputElement or TextAreaElement or SelectElement { IsOpen: false, Multiple: false }))
            foreach (var child in e.Children) Visit(child, id, children, x, y, disabled);
        click |= role is "button" or "link" or "checkbox" or "radio" or "switch" or "tab" or "menuitem"
            or "textbox" or "searchbox" or "spinbutton" or "combobox";
        output.Add(new(id, parent, role, Normalize(name), bounds, children.AsReadOnly())
        {
            Description = References(Attr("aria-describedby")) ?? Attr("aria-description") ?? (title == name ? null : title),
            Disabled = disabled, Focused = e.HasState(ElementState.Focus),
            Clickable = click && !disabled, Focusable = (focus || click || role == "slider") && !disabled,
            Password = password, Value = password ? null : value,
            ReadOnly = Flag("aria-readonly") == true || input?.ReadOnly == true || e is TextAreaElement { ReadOnly: true },
            Checked = Flag("aria-checked") ?? Flag("aria-pressed") ??
                (input?.Type is InputType.Checkbox or InputType.Radio ? input.Checked : null),
            Mixed = Attr("aria-checked") == "mixed" || Attr("aria-pressed") == "mixed",
            Selected = Flag("aria-selected") ?? (e as OptionElement)?.Selected,
            Expanded = Flag("aria-expanded") ?? (e as SelectElement)?.IsOpen,
            Required = Flag("aria-required") == true, Live = Attr("aria-live")
        });
    }
}

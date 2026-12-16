using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Miko.Core;
using Miko.Platform;
using Silk.NET.Windowing;
using static Miko.Windowing.MacOS.ObjC;

namespace Miko.Windowing;

[SupportedOSPlatform("macos")]
internal sealed unsafe class MacAccessibility(IWindow window, MikoInteractionController controller,
    ILogger logger, nint nsWindow) : DesktopAccessibility(window, controller, logger)
{
    private const string Runtime = "/usr/lib/libobjc.dylib";
    [DllImport(Runtime)] private static extern nint object_getClass(nint obj);
    [DllImport(Runtime)] private static extern nint object_setClass(nint obj, nint cls);
    [DllImport(Runtime)] private static extern nint objc_allocateClassPair(nint parent, string name, nuint extra);
    [DllImport(Runtime)] private static extern void objc_registerClassPair(nint cls);
    [DllImport(Runtime)] private static extern byte class_addMethod(nint cls, nint selector, nint method, string encoding);
    private readonly record struct Point(double X, double Y);
    private readonly record struct Frame(double X, double Y, double Width, double Height);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")]
    private static extern Point ConvertPoint(nint obj, nint sel, Point point);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")]
    private static extern void SetFrame(nint obj, nint sel, Frame frame);
    [DllImport("/System/Library/Frameworks/AppKit.framework/AppKit")]
    private static extern void NSAccessibilityPostNotification(nint obj, nint notification);

    // AppKit invokes these callbacks on the main thread. Change only this view's class,
    // preserving GLFW's input and drawing implementation and the original class on detach.
    private static readonly Dictionary<nint, MacAccessibility> Views = [];
    private static readonly Dictionary<nint, (MacAccessibility Host, int Id)> Targets = [];
    private readonly Dictionary<int, nint> _elements = [];
    private nint _view, _original, _elementClass, _pressClass, _children, _focused;
    private AccessibilityTree? _tree;

    protected override void Connect()
    {
        _view = SendPtr(nsWindow, GetSelector("contentView"));
        _original = object_getClass(_view);
        string name = "MikoAXView_" + _original;
        var cls = GetClass(name);
        if (cls == 0)
        {
            cls = objc_allocateClassPair(_original, name, 0);
            Add(cls, "accessibilityChildren", (nint)(delegate* unmanaged<nint, nint, nint>)&Children, "@@:");
            Add(cls, "accessibilityFocusedUIElement", (nint)(delegate* unmanaged<nint, nint, nint>)&Focused, "@@:");
            Add(cls, "accessibilityHitTest:", (nint)(delegate* unmanaged<nint, nint, Point, nint>)&HitTest, "@@:{CGPoint=dd}");
            objc_registerClassPair(cls);
        }
        _elementClass = GetClass("MikoAXElement");
        if (_elementClass == 0)
        {
            _elementClass = objc_allocateClassPair(GetClass("NSAccessibilityElement"), "MikoAXElement", 0);
            Add(_elementClass, "setAccessibilityFocused:", (nint)(delegate* unmanaged<nint, nint, byte, void>)&FocusNode, "v@:B");
            objc_registerClassPair(_elementClass);
        }
        // AppKit uses the presence of accessibilityPerformPress to advertise AXPress.
        _pressClass = GetClass("MikoAXPressElement");
        if (_pressClass == 0)
        {
            _pressClass = objc_allocateClassPair(_elementClass, "MikoAXPressElement", 0);
            Add(_pressClass, "accessibilityPerformPress", (nint)(delegate* unmanaged<nint, nint, byte>)&Press, "B@:");
            objc_registerClassPair(_pressClass);
        }
        Views.Add(_view, this);
        object_setClass(_view, cls);
        SendVoid(_view, GetSelector("setAccessibilityElement:"), true);
        Set(_view, "Role", CreateNSString("AXGroup"));
    }

    private static void Add(nint cls, string method, nint callback, string types)
    {
        if (cls == 0 || class_addMethod(cls, GetSelector(method), callback, types) == 0)
            throw new InvalidOperationException($"Cannot install AppKit method {method}");
    }

    [UnmanagedCallersOnly]
    private static nint Children(nint view, nint sel) => Query(view, false, null);
    [UnmanagedCallersOnly]
    private static nint Focused(nint view, nint sel) => Query(view, true, null);
    [UnmanagedCallersOnly]
    private static nint HitTest(nint view, nint sel, Point point) => Query(view, false, point);

    private static nint Query(nint view, bool focus, Point? screen)
    {
        if (!Views.TryGetValue(view, out var host)) return 0;
        try
        {
            host.Refresh();
            if (focus) return host._focused != 0 ? host._focused : view;
            if (screen is not { } point) return host._children;
            var origin = host.Origin;
            var hit = host._tree?.HitTest((float)(point.X - origin.X), (float)(origin.Y - point.Y));
            return hit == null ? view : host._elements.GetValueOrDefault(hit.Id, view);
        }
        catch (Exception e) { host.Log.LogWarning(e, "AppKit query failed"); return 0; }
    }

    [UnmanagedCallersOnly]
    private static byte Press(nint element, nint sel) => Activate(element, false);
    [UnmanagedCallersOnly]
    private static void FocusNode(nint element, nint sel, byte value)
    {
        if (value != 0) Activate(element, true);
    }

    private static byte Activate(nint element, bool focus)
    {
        if (!Targets.TryGetValue(element, out var target)) return 0;
        try { return target.Host.Post(target.Host.Tree.Find(target.Id), focus) ? (byte)1 : (byte)0; }
        catch (Exception e) { target.Host.Log.LogWarning(e, "AppKit action failed"); return 0; }
    }

    private Point Origin => ConvertPoint(nsWindow, GetSelector("convertPointToScreen:"), new(0, Position.Height / Position.Scale));
    private static void Set(nint obj, string property, nint value) =>
        SendVoid(obj, GetSelector("setAccessibility" + property + ":"), value);

    private void Refresh()
    {
        var tree = Tree;
        if (ReferenceEquals(_tree, tree)) return;
        var origin = Origin;
        _focused = 0;
        var children = SendPtr(GetClass("NSMutableArray"), GetSelector("new"));
        if (tree.Root != null) SendVoid(children, GetSelector("addObject:"), Build(tree.Root, _view, origin));
        if (_children != 0) CFRelease(_children);
        _children = children;
        _tree = tree;
        foreach (var id in _elements.Keys.Where(id => tree.Find(id) == null).ToArray()) Remove(id);
    }

    private nint Build(AccessibilityNode node, nint parent, Point origin)
    {
        var cls = node.Clickable && !node.Disabled ? _pressClass : _elementClass;
        if (!_elements.TryGetValue(node.Id, out var element))
        {
            element = SendPtr(cls, GetSelector("new"));
            _elements.Add(node.Id, element);
            Targets.Add(element, (this, node.Id));
        }
        else if (object_getClass(element) != cls) object_setClass(element, cls);
        Set(element, "Parent", parent);
        Set(element, "Role", CreateNSString(Role(node.Role)));
        Set(element, "Subrole", node.Password ? CreateNSString("AXSecureTextField") : 0);
        Set(element, "Title", node.Role == "text" ? 0 : CreateNSString(node.Name));
        Set(element, "Help", node.Description == null ? 0 : CreateNSString(node.Description));
        nint value = node.Mixed || node.Checked.HasValue
            ? SendPtr(GetClass("NSNumber"), GetSelector("numberWithInt:"), (nint)(node.Mixed ? 2 : node.Checked == true ? 1 : 0))
            : node.Role == "text" ? CreateNSString(node.Name)
            : node.Value != null && !node.Password ? CreateNSString(node.Value) : 0;
        Set(element, "Value", value);
        SendVoid(element, GetSelector("setAccessibilityEnabled:"), !node.Disabled);
        SendVoid(element, GetSelector("setAccessibilitySelected:"), node.Selected == true);
        if (node.Expanded.HasValue) SendVoid(element, GetSelector("setAccessibilityExpanded:"), node.Expanded.Value);
        if (node.Focused && HasFocus) _focused = element;
        var b = node.Bounds;
        SetFrame(element, GetSelector("setAccessibilityFrame:"), new(origin.X + b.X, origin.Y - b.Bottom, b.Width, b.Height));
        var children = SendPtr(GetClass("NSMutableArray"), GetSelector("array"));
        foreach (var child in node.Children) SendVoid(children, GetSelector("addObject:"), Build(child, element, origin));
        Set(element, "Children", children);
        return element;
    }

    internal static string Role(string role) => role switch
    {
        "button" => "AXButton", "checkbox" or "switch" => "AXCheckBox", "radio" => "AXRadioButton",
        "textbox" or "searchbox" => "AXTextField", "text" or "paragraph" => "AXStaticText", "heading" => "AXHeading",
        "link" => "AXLink", "img" => "AXImage", "combobox" => "AXComboBox", "slider" => "AXSlider",
        "spinbutton" => "AXIncrementor", "progressbar" => "AXProgressIndicator", "list" or "listbox" => "AXList",
        "table" => "AXTable", "row" or "listitem" => "AXRow", "cell" => "AXCell", "tablist" => "AXTabGroup",
        "menu" => "AXMenu", "menuitem" => "AXMenuItem", _ => "AXGroup"
    };

    protected override void Changed()
    {
        var old = _focused;
        _tree = null;
        Refresh();
        NSAccessibilityPostNotification(_view, CreateNSString("AXLayoutChanged"));
        if (_focused != old) NSAccessibilityPostNotification(_view, CreateNSString("AXFocusedUIElementChanged"));
    }

    private void Remove(int id)
    {
        var element = _elements[id];
        Targets.Remove(element);
        _elements.Remove(id);
        Set(element, "Parent", 0);
        CFRelease(element);
    }

    protected override void Disconnect()
    {
        if (!Views.Remove(_view)) return;
        object_setClass(_view, _original);
        if (_children != 0) CFRelease(_children);
        foreach (var id in _elements.Keys.ToArray()) Remove(id);
    }
}

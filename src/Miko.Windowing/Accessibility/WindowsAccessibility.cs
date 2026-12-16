using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Miko.Core;
using Miko.Platform;
using Silk.NET.Windowing;

namespace Miko.Windowing;

// The source-generated COM stubs supply HRESULTs and IUnknown even in NativeAOT.
// Keep methods in UIAutomationCore.h vtable order. The caller owns returned COM
// references, BSTRs, VARIANTs and SAFEARRAYs.
[GeneratedComInterface, Guid("d6dd68d1-86fd-4332-8666-9abedea2d24c")]
internal partial interface IRawElementProviderSimple
{
    int ProviderOptions();
    nint GetPatternProvider(int pattern);
    UiaVariant GetPropertyValue(int property);
    nint HostRawElementProvider();
}

[GeneratedComInterface, Guid("f7063da8-8359-439c-9297-bbc5299a7d87")]
internal partial interface IRawElementProviderFragment
{
    nint Navigate(int direction);
    nint GetRuntimeId();
    UiaRect BoundingRectangle();
    nint GetEmbeddedFragmentRoots();
    void SetFocus();
    nint FragmentRoot();
}

[GeneratedComInterface, Guid("620ce2a5-ab8f-40a9-86cb-de3c75599b58")]
internal partial interface IRawElementProviderFragmentRoot
{
    nint ElementProviderFromPoint(double x, double y);
    nint GetFocus();
}

[GeneratedComInterface, Guid("54fcb24b-e18e-47a2-b4d3-eccbe77599a2")]
internal partial interface IInvokeProvider { void Invoke(); }

[GeneratedComInterface, Guid("56d00bd0-c4f4-433c-a836-1a52a57e0892")]
internal partial interface IToggleProvider { void Toggle(); int ToggleState(); }

[GeneratedComInterface, Guid("c7935180-6fb3-4201-b174-7df73adbf64a")]
internal partial interface IValueProvider { void SetValue(nint text); nint Value(); int IsReadOnly(); }

internal readonly record struct UiaRect(double Left, double Top, double Width, double Height);

[StructLayout(LayoutKind.Explicit)]
internal struct UiaVariant
{
    [FieldOffset(0)] private ushort _type;
    [FieldOffset(8)] private nint _data;
    // The VARIANT union can contain two pointers (BRECORD) on both 32- and 64-bit hosts.
    [FieldOffset(8)] private RecordData _record;
    private readonly record struct RecordData(nint Value, nint Info);
    public static implicit operator UiaVariant(int value) => new() { _type = 3, _data = value };
    public static implicit operator UiaVariant(bool value) => new() { _type = 11, _data = value ? -1 : 0 };
    public static implicit operator UiaVariant(string value) => new() { _type = 8, _data = Marshal.StringToBSTR(value) };
}

[SupportedOSPlatform("windows")]
internal sealed unsafe partial class WindowsAccessibility(IWindow window, MikoInteractionController controller,
    ILogger logger, nint hwnd) : DesktopAccessibility(window, controller, logger)
{
    private static readonly ConcurrentDictionary<nint, WindowsAccessibility> Hosts = new();
    private Root _root = null!;
    private static nint Proc => (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nuint, nuint, nint>)&WindowProc;
    private const int UiaRootObjectId = -25;

    [DllImport("comctl32")] private static extern int SetWindowSubclass(nint window, nint proc, nuint id, nuint data);
    [DllImport("comctl32")] private static extern int RemoveWindowSubclass(nint window, nint proc, nuint id);
    [DllImport("comctl32")] private static extern nint DefSubclassProc(nint window, uint message, nint w, nint l);
    [DllImport("UIAutomationCore")] private static extern nint UiaReturnRawElementProvider(nint hwnd, nint w, nint l, nint provider);
    [DllImport("UIAutomationCore")] private static extern int UiaHostProviderFromHwnd(nint hwnd, out nint result);
    [DllImport("UIAutomationCore")] private static extern int UiaRaiseAutomationEvent(nint provider, int eventId);
    [DllImport("oleaut32")] private static extern nint SafeArrayCreateVector(ushort type, int lower, uint length);
    [DllImport("oleaut32")] private static extern int SafeArrayPutElement(nint array, ref int index, ref int value);

    protected override void Connect()
    {
        _root = new Root(this);
        Hosts[hwnd] = this;
        if (SetWindowSubclass(hwnd, Proc, 1, 0) == 0) throw new InvalidOperationException("Cannot subclass the UIA window");
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static nint WindowProc(nint window, uint message, nint w, nint l, nuint id, nuint data)
    {
        const uint WM_GETOBJECT = 0x003D;
        if (message == WM_GETOBJECT && (int)l == UiaRootObjectId && Hosts.TryGetValue(window, out var host))
        {
            try
            {
                var pointer = ComInterfaceMarshaller<IRawElementProviderSimple>.ConvertToUnmanaged(host._root);
                try { return UiaReturnRawElementProvider(window, w, l, (nint)pointer); }
                finally { ComInterfaceMarshaller<IRawElementProviderSimple>.Free(pointer); }
            }
            catch (Exception e) { host.Log.LogWarning(e, "Could not return UIA root"); }
        }
        return DefSubclassProc(window, message, w, l);
    }

    protected override void Disconnect()
    {
        if (!Hosts.TryRemove(hwnd, out _)) return;
        RemoveWindowSubclass(hwnd, Proc, 1);
        UiaReturnRawElementProvider(hwnd, 0, 0, 0);
    }

    private int _lastFocus;
    protected override void Changed()
    {
        Raise(_root, 20008); // LayoutInvalidated
        int id = HasFocus ? Focused(Tree.Root)?.Id ?? 0 : 0;
        if (id != _lastFocus)
        {
            _lastFocus = id;
            Raise(id == 0 ? _root : new Provider(this, id), 20005); // AutomationFocusChanged
        }
    }

    private static void Raise(Provider provider, int eventId)
    {
        var p = ComInterfaceMarshaller<IRawElementProviderSimple>.ConvertToUnmanaged(provider);
        try { UiaRaiseAutomationEvent((nint)p, eventId); }
        finally { ComInterfaceMarshaller<IRawElementProviderSimple>.Free(p); }
    }

    private static AccessibilityNode? Focused(AccessibilityNode? node)
    {
        if (node == null || node.Focused) return node;
        foreach (var child in node.Children) if (Focused(child) is { } match) return match;
        return null;
    }

    private nint HostProvider()
    {
        Marshal.ThrowExceptionForHR(UiaHostProviderFromHwnd(hwnd, out var host));
        return host;
    }

    private nint Fragment(AccessibilityNode? node) => node == null ? 0 :
        (nint)ComInterfaceMarshaller<IRawElementProviderFragment>.ConvertToUnmanaged(new Provider(this, node.Id));

    [GeneratedComClass]
    private sealed partial class Root(WindowsAccessibility owner) : Provider(owner, 0), IRawElementProviderFragmentRoot
    {
        public nint ElementProviderFromPoint(double x, double y)
        {
            var p = Host.Position;
            return Host.Fragment(Host.Tree.HitTest((float)(x - p.X) / p.Scale, (float)(y - p.Y) / p.Scale));
        }

        public nint GetFocus() => Host.HasFocus ? Host.Fragment(Focused(Host.Tree.Root)) : 0;
    }

    [GeneratedComClass]
    private partial class Provider(WindowsAccessibility host, int id) : IRawElementProviderSimple,
        IRawElementProviderFragment, IInvokeProvider, IToggleProvider, IValueProvider
    {
        protected WindowsAccessibility Host => host;
        private AccessibilityNode Node => host.Tree.Find(id) ??
            throw new COMException("Element unavailable", unchecked((int)0x80040201));

        public int ProviderOptions() => 2; // ServerSideProvider
        public nint HostRawElementProvider() => id == 0 ? host.HostProvider() : 0;
        public nint GetPatternProvider(int pattern)
        {
            if (id == 0) return 0;
            var n = Node;
            return pattern switch
            {
                10000 when n.Clickable => (nint)ComInterfaceMarshaller<IInvokeProvider>.ConvertToUnmanaged(this),
                10015 when n.Checked.HasValue || n.Mixed => (nint)ComInterfaceMarshaller<IToggleProvider>.ConvertToUnmanaged(this),
                10002 when n.Value != null && !n.Password => (nint)ComInterfaceMarshaller<IValueProvider>.ConvertToUnmanaged(this),
                _ => 0
            };
        }

        public UiaVariant GetPropertyValue(int property)
        {
            if (id == 0) return default; // The HWND host supplies the window properties.
            var n = Node;
            return property switch
            {
                30003 => ControlType(n.Role),
                30005 => n.Name,
                30008 => host.HasFocus && n.Focused,
                30009 => n.Focusable,
                30010 => !n.Disabled,
                30013 => n.Description ?? "",
                30016 or 30017 => true, // control and content views
                30019 => n.Password,
                30022 => false,
                30024 => "Miko",
                30025 => n.Required,
                30045 when !n.Password && n.Value != null => n.Value,
                30046 when n.Value != null && !n.Password => true, // ValuePattern exposes reads only.
                30070 when n.Expanded.HasValue => n.Expanded.Value ? 1 : 0,
                30079 when n.Selected.HasValue => n.Selected.Value,
                30086 when n.Checked.HasValue || n.Mixed => ToggleState(),
                30135 => n.Live switch { "polite" => 1, "assertive" => 2, _ => 0 },
                _ => default
            };
        }

        public nint Navigate(int direction)
        {
            var tree = host.Tree;
            if (id == 0) return direction is 3 or 4 ? host.Fragment(tree.Root) : 0;
            if (tree.Find(id) is not { } n) return 0;
            if (direction == 0 && n.ParentId == 0)
                return (nint)ComInterfaceMarshaller<IRawElementProviderFragment>.ConvertToUnmanaged(host._root);
            return host.Fragment(Relative(tree, n, direction));
        }

        public nint GetRuntimeId()
        {
            if (id == 0) return 0;
            var array = SafeArrayCreateVector(3, 0, 2); // VT_I4
            int index = 0, value = 3; // UiaAppendRuntimeId
            SafeArrayPutElement(array, ref index, ref value);
            index = 1;
            value = id;
            SafeArrayPutElement(array, ref index, ref value);
            return array;
        }

        public UiaRect BoundingRectangle()
        {
            var p = host.Position;
            if (id == 0) return new(p.X, p.Y, p.Width, p.Height);
            var b = Node.Bounds;
            return new(p.X + b.X * p.Scale, p.Y + b.Y * p.Scale, b.Width * p.Scale, b.Height * p.Scale);
        }
        public nint GetEmbeddedFragmentRoots() => 0;
        public nint FragmentRoot() => (nint)ComInterfaceMarshaller<IRawElementProviderFragmentRoot>.ConvertToUnmanaged(host._root);
        public void SetFocus() { if (id != 0) host.Post(Node, true); }
        public void Invoke()
        {
            if (!host.Post(Node)) throw new COMException("Element disabled", unchecked((int)0x80040200));
        }
        public void Toggle() => Invoke();
        public int ToggleState() => Node.Mixed ? 2 : Node.Checked == true ? 1 : 0;
        public void SetValue(nint text) => throw new NotSupportedException();
        public nint Value() => Marshal.StringToBSTR(Node.Password ? "" : Node.Value ?? "");
        public int IsReadOnly() => 1;
    }

    internal static AccessibilityNode? Relative(AccessibilityTree tree, AccessibilityNode node, int direction)
    {
        if (direction == 3) return node.Children.FirstOrDefault();
        if (direction == 4) return node.Children.LastOrDefault();
        if (tree.Find(node.ParentId) is not { } parent) return null;
        if (direction == 0) return parent;
        if (direction is not (1 or 2)) return null;
        var children = parent.Children;
        for (int i = 0; i < children.Count; i++)
            if (children[i].Id == node.Id) return children.ElementAtOrDefault(i + (direction == 1 ? 1 : -1));
        return null;
    }

    internal static int ControlType(string role) => role switch
    {
        "button" => 50000, "checkbox" or "switch" => 50002, "combobox" => 50003, "textbox" or "searchbox" => 50004,
        "link" => 50005, "img" => 50006, "listitem" or "option" => 50007, "listbox" or "list" => 50008,
        "menu" => 50009, "menuitem" => 50011, "progressbar" => 50012, "radio" => 50013, "slider" => 50015,
        "spinbutton" => 50016, "status" => 50017, "tablist" => 50018, "tab" => 50019,
        "heading" or "text" or "paragraph" => 50020, "document" => 50030, "table" => 50036,
        "row" or "cell" => 50029, "columnheader" => 50035, _ => 50026
    };
}

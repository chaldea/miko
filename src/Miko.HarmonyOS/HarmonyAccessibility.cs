#if OPENHARMONY_SURFACE_ACCESSIBILITY
using Miko.Core;
using Miko.Platform;
using OpenHarmony.Accessibility;

namespace Miko.HarmonyOS;

internal sealed class HarmonyAccessibility : AccessibilityNodeProvider, IDisposable
{
    private readonly MikoInteractionController _controller;
    private volatile float _density = 1;

    internal HarmonyAccessibility(MikoInteractionController controller)
    {
        _controller = controller;
        controller.Engine.Accessibility.Invalidated += NotifyContentChanged;
    }

    internal float Density
    {
        set
        {
            if (_density == value || !float.IsFinite(value) || value <= 0) return;
            _density = value;
            NotifyContentChanged();
        }
    }

    public void Dispose() => _controller.Engine.Accessibility.Invalidated -= NotifyContentChanged;

    public override AccessibilityNodeInfo? CreateRootNode() =>
        _controller.GetAccessibilityTree().Root is { } root ? Map(root, _density) : null;

    public override void OnClick(int nodeId) => _controller.PerformAccessibilityAction(nodeId);

    internal static AccessibilityNodeInfo Map(AccessibilityNode n, float density)
    {
        var role = n.Role switch
        {
            "button" => "Button", "checkbox" => "Checkbox", "radio" => "Radio", "switch" => "Toggle",
            "textbox" or "searchbox" or "spinbutton" => "TextInput", "img" => "Image", "link" => "Hyperlink",
            "slider" => "Slider", "list" => "List", "listitem" => "ListItem", "text" or "heading" => "Text",
            _ => "Column"
        };
        var b = n.Bounds;
        return new(n.Id, role, n.Name, new((int)(b.Left * density), (int)(b.Top * density),
            (int)(b.Right * density), (int)(b.Bottom * density)))
        {
            Description = n.Description,
            Value = n.Password ? null : n.Value,
            Enabled = !n.Disabled,
            Clickable = n.Clickable && !n.Disabled,
            Focusable = n.Focusable,
            Focused = n.Focused,
            Checkable = n.Checked.HasValue || n.Mixed,
            Checked = n.Checked == true,
            Selected = n.Selected == true,
            Password = n.Password,
            Children = n.Children.Select(child => Map(child, density)).ToArray()
        };
    }
}
#endif

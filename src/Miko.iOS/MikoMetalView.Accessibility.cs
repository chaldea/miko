using CoreGraphics;
using Foundation;
using Miko.Core;
using UIKit;

namespace Miko.iOS;

public partial class MikoMetalView
{
    private NSObject[]? _elements;

    private void AccessibilityInvalidated() => BeginInvokeOnMainThread(() =>
    {
        _elements = null;
        if (Handle != IntPtr.Zero && Window != null)
            UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, null);
    });

    // UIKit containers expose a linear traversal order. Skip unlabeled structural wrappers.
    [Export("accessibilityElements")]
    public NSObject[] GetMikoAccessibilityElements()
    {
        if (_elements != null) return _elements;
        var elements = new List<NSObject>();
        void Add(AccessibilityNode node)
        {
            if (node.Focusable || node.Name.Length != 0 || node.Value != null)
                elements.Add(new MikoAccessibilityElement(this, node));
            foreach (var child in node.Children) Add(child);
        }
        if (_controller.GetAccessibilityTree().Root is { } root) Add(root);
        return _elements = elements.ToArray();
    }

    private sealed class MikoAccessibilityElement : UIAccessibilityElement
    {
        private readonly WeakReference<MikoMetalView> _owner;
        private readonly int _id;

        public MikoAccessibilityElement(MikoMetalView owner, AccessibilityNode node) : base(owner.Superview ?? owner)
        {
            IsAccessibilityElement = true;
            _owner = new(owner);
            _id = node.Id;
            var b = node.Bounds;
            AccessibilityFrameInContainerSpace = new CGRect(b.X, b.Y, b.Width, b.Height);
            AccessibilityLabel = node.Name;
            AccessibilityHint = node.Description;
            AccessibilityValue = node.Mixed ? "mixed" : node.Checked is bool check ? check ? "1" : "0" :
                node.Expanded is bool open ? open ? "expanded" : "collapsed" : node.Value;
            var traits = node.Role switch
            {
                "button" or "switch" or "checkbox" or "radio" or "tab" => UIAccessibilityTrait.Button,
                "heading" => UIAccessibilityTrait.Header,
                "link" => UIAccessibilityTrait.Link,
                "searchbox" => UIAccessibilityTrait.SearchField,
                "img" => UIAccessibilityTrait.Image,
                "text" => UIAccessibilityTrait.StaticText,
                _ => UIAccessibilityTrait.None
            };
            if (node.Disabled) traits |= UIAccessibilityTrait.NotEnabled;
            if (node.Selected == true || node.Checked == true) traits |= UIAccessibilityTrait.Selected;
            AccessibilityTraits = (ulong)traits;
        }

        [Export("accessibilityActivate")]
        public bool ActivateNode() => _owner.TryGetTarget(out var owner) &&
            owner._controller.PerformAccessibilityAction(_id);
    }
}

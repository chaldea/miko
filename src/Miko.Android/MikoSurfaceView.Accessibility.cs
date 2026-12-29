using AccessibilityManager = Android.Views.Accessibility.AccessibilityManager;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Views.Accessibility;
using Miko.Core;
using NodeAction = Android.Views.Accessibility.Action;
using Event = Android.Views.Accessibility.EventTypes;

namespace Miko.Android;

public partial class MikoSurfaceView
{
    private VirtualNodes? _nodes;
    public override AccessibilityNodeProvider AccessibilityNodeProvider => _nodes ??= new(this);

    private void AccessibilityInvalidated() => Post(() =>
    {
        if (IsAttachedToWindow) SendAccessibilityEvent(Event.WindowContentChanged);
    });

    protected override bool DispatchHoverEvent(MotionEvent? e)
    {
        if (e != null && Context?.GetSystemService("accessibility") is AccessibilityManager { IsTouchExplorationEnabled: true })
            return (_nodes ??= new(this)).Hover(e);
        return base.DispatchHoverEvent(e);
    }

    // API 26 still needs obtain(), setBoundsInParent and the boolean Checked property.
#pragma warning disable CS0618, CA1422
    private sealed class VirtualNodes(MikoSurfaceView view) : AccessibilityNodeProvider
    {
        private int _focused, _hover;
        private AccessibilityTree Tree => view._controller.GetAccessibilityTree();

        public override AccessibilityNodeInfo? CreateAccessibilityNodeInfo(int virtualViewId)
        {
            var tree = Tree;
            if (virtualViewId == -1)
            {
                var host = AccessibilityNodeInfo.Obtain(view)!;
                view.OnInitializeAccessibilityNodeInfo(host);
                if (tree.Root != null) host.AddChild(view, tree.Root.Id);
                return host;
            }
            if (tree.Find(virtualViewId) is not { } n) return null;
            var info = AccessibilityNodeInfo.Obtain()!;
            info.SetSource(view, n.Id);
            info.PackageName = view.Context?.PackageName;
            info.ClassName = "android.widget." + (n.Role switch
            {
                "button" => "Button", "checkbox" => "CheckBox", "radio" => "RadioButton",
                "switch" => "Switch", "slider" => "SeekBar", "img" => "ImageView",
                "textbox" or "searchbox" or "spinbutton" => "EditText", "list" => "ListView",
                "combobox" => "Spinner", "progressbar" => "ProgressBar",
                "text" or "heading" or "link" => "TextView", _ => "FrameLayout"
            });
            if (n.ParentId == 0) info.SetParent(view);
            else info.SetParent(view, n.ParentId);
            foreach (var child in n.Children) info.AddChild(view, child.Id);
            var b = n.Bounds;
            float d = view._density;
            var p = tree.Find(n.ParentId)?.Bounds ?? default;
            using var rect = new Rect((int)(b.Left * d), (int)(b.Top * d),
                (int)Math.Ceiling(b.Right * d), (int)Math.Ceiling(b.Bottom * d));
            info.VisibleToUser = view.IsShown && rect.Right > 0 && rect.Bottom > 0 &&
                rect.Left < view.Width && rect.Top < view.Height;
            int[] origin = new int[2];
            view.GetLocationOnScreen(origin);
            rect.Offset(origin[0], origin[1]);
            info.SetBoundsInScreen(rect);
            rect.Offset(-origin[0] - (int)(p.X * d), -origin[1] - (int)(p.Y * d));
            info.SetBoundsInParent(rect);
            if (n.Name.Length > 0) info.ContentDescription = n.Name;
            if (n.Value != null) info.Text = n.Value;
            if (n.Description != null) info.HintText = n.Description;
            info.Enabled = !n.Disabled;
            info.Focusable = n.Focusable;
            info.Focused = n.Focused;
            info.Password = n.Password;
            info.Selected = n.Selected == true;
            info.Checkable = n.Checked.HasValue || n.Mixed;
            info.Checked = n.Checked == true;
            info.Clickable = n.Clickable;
            info.AccessibilityFocused = _focused == n.Id;
            if (OperatingSystem.IsAndroidVersionAtLeast(28)) info.Heading = n.Role == "heading";
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
                info.StateDescription = n.Mixed ? "mixed" : n.Expanded is bool open ? open ? "expanded" : "collapsed" : null;
            if (n.Clickable) info.AddAction(NodeAction.Click);
            if (n.Focusable) info.AddAction(NodeAction.Focus);
            info.AddAction(_focused == n.Id ? NodeAction.ClearAccessibilityFocus : NodeAction.AccessibilityFocus);
            return info;
        }

        public override IList<AccessibilityNodeInfo> FindAccessibilityNodeInfosByText(string? text, int virtualViewId)
        {
            var results = new List<AccessibilityNodeInfo>();
            if (string.IsNullOrEmpty(text)) return results;
            var tree = Tree;
            void Visit(AccessibilityNode node)
            {
                if ((node.Name.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                     node.Value?.Contains(text, StringComparison.OrdinalIgnoreCase) == true) &&
                    CreateAccessibilityNodeInfo(node.Id) is { } info)
                    results.Add(info);
                foreach (var child in node.Children) Visit(child);
            }
            if ((virtualViewId == -1 ? tree.Root : tree.Find(virtualViewId)) is { } root) Visit(root);
            return results;
        }

        public override AccessibilityNodeInfo? FindFocus(NodeFocus focus)
        {
            static int Find(AccessibilityNode node)
            {
                if (node.Focused) return node.Id;
                foreach (var child in node.Children)
                    if (Find(child) is > 0 and var id) return id;
                return 0;
            }
            var id = focus == NodeFocus.Accessibility ? _focused : Tree.Root is { } root ? Find(root) : 0;
            return id == 0 ? null : CreateAccessibilityNodeInfo(id);
        }

        public override bool PerformAction(int virtualViewId, NodeAction action, Bundle? arguments)
        {
            if (virtualViewId == -1) return view.PerformAccessibilityAction(action, arguments);
            if (Tree.Find(virtualViewId) is not { } node) return false;
            switch (action)
            {
                case NodeAction.AccessibilityFocus when _focused != node.Id:
                    Send(_focused, Event.ViewAccessibilityFocusCleared);
                    _focused = node.Id;
                    Send(_focused, Event.ViewAccessibilityFocused);
                    return true;
                case NodeAction.ClearAccessibilityFocus when _focused == node.Id:
                    Send(_focused, Event.ViewAccessibilityFocusCleared);
                    _focused = 0;
                    return true;
                case NodeAction.Click when node.Clickable:
                case NodeAction.Focus when node.Focusable:
                    view._controller.PostAccessibilityAction(node.Id, action == NodeAction.Focus);
                    Send(node.Id, action == NodeAction.Focus ? Event.ViewFocused : Event.ViewClicked);
                    return true;
                default: return false;
            }
        }

        internal bool Hover(MotionEvent e)
        {
            int id = e.ActionMasked == MotionEventActions.HoverExit ? 0 :
                Tree.HitTest(e.GetX() / view._density, e.GetY() / view._density)?.Id ?? 0;
            if (id != _hover)
            {
                Send(_hover, Event.ViewHoverExit);
                _hover = id;
                Send(id, Event.ViewHoverEnter);
            }
            return id != 0;
        }

        private void Send(int id, Event type)
        {
            if (id == 0 || view.Parent == null) return;
            using var ev = AccessibilityEvent.Obtain(type)!;
            ev.SetSource(view, id);
            ev.PackageName = view.Context?.PackageName;
            ev.ContentDescription = Tree.Find(id)?.Name;
            view.Parent.RequestSendAccessibilityEvent(view, ev);
        }
    }
#pragma warning restore CS0618, CA1422
}

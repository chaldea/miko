using System.Text;
using Miko.Core;
using Tmds.DBus.Protocol;

namespace Miko.Windowing;

internal sealed partial class LinuxAccessibility
{
    private static string[] Keys(string iface) => iface switch
    {
        Accessible => ["Name", "Description", "Parent", "ChildCount", "Locale", "AccessibleId"],
        Application => ["ToolkitName", "Version", "AtspiVersion", "Id"],
        Action => ["NActions"], Text => ["CharacterCount", "CaretOffset"], _ => []
    };

    private bool Property(ref MessageWriter w, Snapshot snapshot, AccessibilityNode n, string name, string iface, string key)
    {
        switch (iface, key)
        {
            case (_, "version"): w.WriteVariantUInt32(1); break;
            case (Application, "ToolkitName"): w.WriteVariantString("Miko"); break;
            case (Application, "ToolkitVersion" or "Version"): w.WriteVariantString("1.0"); break;
            case (Application, "AtspiVersion"): w.WriteVariantString("2.1"); break;
            case (Application, "Id"): w.WriteVariantInt32(_appId); break;
            case (Accessible, "Name"): w.WriteVariantString(n.Name); break;
            case (Accessible, "Description"): w.WriteVariantString(n.Description ?? ""); break;
            case (Accessible, "AccessibleId"): w.WriteVariantString(n.Id.ToString()); break;
            case (Accessible, "ChildCount"): w.WriteVariantInt32(n.Children.Count); break;
            case (Accessible, "Locale"): w.WriteVariantString(System.Globalization.CultureInfo.CurrentCulture.Name); break;
            case (Accessible, "Parent"):
                w.WriteSignature("(so)");
                if (n.Id == ApplicationId)
                {
                    w.WriteStructureStart();
                    w.WriteString(_desktop);
                    w.WriteObjectPath(Root);
                }
                else Reference(ref w, name, snapshot.Find(n.ParentId));
                break;
            case (Action, "NActions"): w.WriteVariantInt32(n.Clickable && !n.Disabled ? 1 : 0); break;
            case (Text, "CharacterCount"): w.WriteVariantInt32(Content(n).EnumerateRunes().Count()); break;
            case (Text, "CaretOffset"): w.WriteVariantInt32(-1); break;
            default: return false;
        }
        return true;
    }

    private static string[] Interfaces(AccessibilityNode n)
    {
        if (n.Id == ApplicationId) return [Accessible, Application];
        List<string> interfaces = [Accessible, Component];
        if (n.Clickable && !n.Disabled) interfaces.Add(Action);
        if (n.Value != null || n.Role is "text" or "textbox" or "heading" or "searchbox") interfaces.Add(Text);
        return interfaces.ToArray();
    }

    internal static string Content(AccessibilityNode n) => n.Password ? "" : n.Value ?? n.Name;

    // AT-SPI offsets count Unicode code points, not UTF-16 code units.
    internal static string Slice(string text, int start, int end)
    {
        int index = 0;
        var result = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            if (end >= 0 && index >= end) break;
            if (index++ >= start) result.Append(rune.ToString());
        }
        return result.ToString();
    }

    private (int X, int Y, int Width, int Height) Bounds(Snapshot snapshot, AccessibilityNode n, uint coordinates)
    {
        var p = Position;
        var b = n.Bounds;
        var origin = coordinates == 2 ? snapshot.Find(n.ParentId)?.Bounds ?? default : default;
        return ((int)((b.X - origin.X) * p.Scale) + (coordinates == 0 ? p.X : 0),
            (int)((b.Y - origin.Y) * p.Scale) + (coordinates == 0 ? p.Y : 0),
            (int)(b.Width * p.Scale), (int)(b.Height * p.Scale));
    }

    // AtspiRole and AtspiStateType from atspi-constants.h.
    internal static (uint Id, string Name) Role(AccessibilityNode n) => n.Role switch
    {
        "application" => (75, "application"), "frame" => (23, "frame"), "document" => (82, "document frame"),
        "button" => (43, "button"), "checkbox" => (7, "check box"), "radio" => (44, "radio button"),
        "switch" => (62, "toggle button"), "textbox" when n.Password => (40, "password text"),
        "textbox" or "searchbox" => (79, "entry"), "text" => (116, "static"), "heading" => (83, "heading"),
        "paragraph" => (73, "paragraph"), "link" => (88, "link"), "img" => (27, "image"),
        "list" => (31, "list"), "listitem" or "option" => (32, "list item"), "listbox" => (98, "list box"),
        "slider" => (51, "slider"), "spinbutton" => (52, "spin button"), "progressbar" => (42, "progress bar"),
        "table" => (55, "table"), "cell" => (56, "table cell"), "row" => (90, "table row"),
        "columnheader" => (57, "table column header"), "combobox" => (11, "combo box"),
        "menu" => (33, "menu"), "menuitem" => (35, "menu item"), "dialog" => (16, "dialog"),
        "alert" => (2, "alert"), "status" => (54, "status bar"), "article" => (109, "article"),
        "form" => (87, "form"), "tab" => (37, "page tab"), "tablist" => (38, "page tab list"),
        "main" or "navigation" => (110, "landmark"), _ => (99, "grouping")
    };

    internal static uint[] States(AccessibilityNode n)
    {
        ulong bits = StateBits(n);
        return [(uint)bits, (uint)(bits >> 32)];
    }

    private static ulong StateBits(AccessibilityNode n)
    {
        ulong bits = (1UL << 25) | (1UL << 30); // showing, visible
        if (!n.Disabled) bits |= (1UL << 8) | (1UL << 24); // enabled, sensitive
        if (n.Focusable && !n.Disabled) bits |= 1UL << 11;
        if (n.Focused) bits |= 1UL << 12;
        if (n.Focused && n.Id == FrameId) bits |= 1UL << 1;
        if (n.Checked.HasValue || n.Mixed) bits |= 1UL << 41;
        if (n.Checked == true) bits |= 1UL << 4;
        if (n.Mixed) bits |= 1UL << 32;
        if (n.Selected.HasValue) bits |= 1UL << 22;
        if (n.Selected == true) bits |= 1UL << 23;
        if (n.Expanded is bool expanded) bits |= (1UL << 9) | (1UL << (expanded ? 10 : 5));
        if (n.Required) bits |= 1UL << 33;
        if (n.ReadOnly) bits |= 1UL << 43;
        else if (!n.Disabled && n.Role is "textbox" or "searchbox") bits |= 1UL << 7;
        return bits;
    }
}

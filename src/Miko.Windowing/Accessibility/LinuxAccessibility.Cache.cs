using Miko.Core;
using Tmds.DBus.Protocol;

namespace Miko.Windowing;

internal sealed partial class LinuxAccessibility
{
    private const string CachePath = "/org/a11y/atspi/cache";
    private const string Item = "((so)(so)(so)iiassusau)";
    private volatile Snapshot? _last;

    // Carry the sibling index through the traversal so a wide list takes linear time.
    private static IEnumerable<(AccessibilityNode Node, int Index)> Subtree(AccessibilityNode n, int index = -1)
    {
        yield return (n, index);
        for (int i = 0; i < n.Children.Count; i++)
            foreach (var item in Subtree(n.Children[i], i)) yield return item;
    }

    private void GetItems(MethodContext context, string name)
    {
        var snapshot = ReadTree();
        _last = snapshot;
        var w = context.CreateReplyWriter("a" + Item);
        try
        {
            var items = w.WriteArrayStart(DBusType.Struct);
            foreach (var (n, index) in Subtree(snapshot.App)) WriteItem(ref w, snapshot, name, n, index);
            w.WriteArrayEnd(items);
            context.Reply(w.CreateMessage());
        }
        finally { w.Dispose(); }
    }

    private void WriteItem(ref MessageWriter w, Snapshot snapshot, string name, AccessibilityNode n, int index)
    {
        w.WriteStructureStart();
        Reference(ref w, name, n);
        Reference(ref w, name, snapshot.App);
        if (n.Id == ApplicationId)
        {
            w.WriteStructureStart();
            w.WriteString(_desktop);
            w.WriteObjectPath(Root);
        }
        else Reference(ref w, name, snapshot.Find(n.ParentId));
        w.WriteInt32(index);
        w.WriteInt32(n.Children.Count);
        w.WriteArray(Interfaces(n));
        w.WriteString(n.Name);
        w.WriteUInt32(Role(n).Id);
        w.WriteString(n.Description ?? "");
        w.WriteArray(States(n));
    }

    protected override void Changed()
    {
        if (_bus is not { UniqueName: { } name } bus) return;
        if (_last is { } previous)
        {
            var next = ReadTree();
            _last = next;
            foreach (var (old, _) in Subtree(previous.App))
            {
                if (next.Find(old.Id) != null) continue;
                var w = bus.GetMessageWriter();
                try
                {
                    w.WriteSignalHeader(null, CachePath, Prefix + "Cache", "RemoveAccessible", "(so)");
                    Reference(ref w, name, old);
                    bus.TrySendMessage(w.CreateMessage());
                }
                finally { w.Dispose(); }
            }
            foreach (var (n, index) in Subtree(next.App))
            {
                var old = previous.Find(n.Id);
                if (old != null && old.Name == n.Name && old.Description == n.Description &&
                    old.Role == n.Role && old.Value == n.Value && old.ParentId == n.ParentId &&
                    (index < 0 || previous.Find(n.ParentId)?.Children.ElementAtOrDefault(index)?.Id == n.Id) &&
                    old.Children.Count == n.Children.Count && old.Password == n.Password &&
                    old.Clickable == n.Clickable && StateBits(n) == StateBits(old)) continue;
                var w = bus.GetMessageWriter();
                try
                {
                    w.WriteSignalHeader(null, CachePath, Prefix + "Cache", "AddAccessible", Item);
                    WriteItem(ref w, next, name, n, index);
                    bus.TrySendMessage(w.CreateMessage());
                }
                finally { w.Dispose(); }
                if ((old?.Focused ?? false) != n.Focused) Notify(bus, n.Id, "StateChanged", "focused", n.Focused ? 1 : 0);
                if (old != null && old.Checked != n.Checked && n.Checked.HasValue) Notify(bus, n.Id, "StateChanged", "checked", n.Checked.Value ? 1 : 0);
            }
        }
        Notify(bus, FrameId, "VisibleDataChanged", "", 0);
    }

    private static void Notify(DBusConnection bus, int id, string signal, string detail, int value)
    {
        using var w = bus.GetMessageWriter();
        w.WriteSignalHeader(null, ObjectPath(id), Prefix + "Event.Object", signal, "siiva{sv}");
        w.WriteString(detail);
        w.WriteInt32(value);
        w.WriteInt32(0);
        w.WriteVariantString("");
        w.WriteDictionaryEnd(w.WriteDictionaryStart());
        bus.TrySendMessage(w.CreateMessage());
    }
}

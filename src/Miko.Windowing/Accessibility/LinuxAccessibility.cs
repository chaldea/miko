using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Miko.Core;
using Miko.Platform;
using Silk.NET.Windowing;
using Tmds.DBus.Protocol;

namespace Miko.Windowing;

/// <summary>GNOME AT-SPI over the session's accessibility bus. No GTK main loop is required.</summary>
internal sealed partial class LinuxAccessibility(IWindow window, MikoInteractionController controller, ILogger logger)
    : DesktopAccessibility(window, controller, logger), IPathMethodHandler
{
    private const string Bus = "org.a11y.Bus", BusPath = "/org/a11y/bus", Status = "org.a11y.Status";
    private const string Properties = "org.freedesktop.DBus.Properties";
    private const string Prefix = "org.a11y.atspi.", Accessible = Prefix + "Accessible", Component = Prefix + "Component",
        Application = Prefix + "Application", Action = Prefix + "Action", Text = Prefix + "Text";
    private const string Root = "/org/a11y/atspi/accessible/root", Frame = "/org/a11y/atspi/accessible/frame";
    private const string Nodes = "/org/a11y/atspi/accessible/", Null = "/org/a11y/atspi/null";
    private const int ApplicationId = -1, FrameId = 0;
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<bool> _status = Channel.CreateBounded<bool>(1);
    private volatile DBusConnection? _bus;
    private string _desktop = "";
    private int _appId;
    public string Path => "/org/a11y/atspi";
    public bool HandlesChildPaths => true;

    protected override void Connect()
    {
        if (DBusAddress.Session is { Length: > 0 } address)
            _ = Task.Run(() => Listen(address, _stop.Token));
    }

    protected override void Disconnect() => _stop.Cancel();

    private async Task Listen(string address, CancellationToken token)
    {
        try
        {
            using var session = new DBusConnection(address);
            await session.ConnectAsync().AsTask().WaitAsync(token);
            using var watch = await session.WatchPropertiesChangedAsync(Bus, BusPath, Status,
                static (message, state) => true, new System.Action<Notification<bool>>(change =>
                {
                    if (change.HasValue) _status.Writer.TryWrite(true);
                }), ObserverFlags.None, false);
            _status.Writer.TryWrite(true);
            await foreach (var _ in _status.Reader.ReadAllAsync(token))
            {
                var enabled = await session.CallMethodAsync(StatusQuery(session), static (message, _) =>
                    message.GetBodyReader().ReadVariantValue().GetBool()).WaitAsync(token);
                if (enabled && _bus == null)
                {
                    var atspi = await session.CallMethodAsync(AddressQuery(session), static (message, _) =>
                        message.GetBodyReader().ReadString()).WaitAsync(token);
                    var bus = new DBusConnection(atspi);
                    try
                    {
                        await bus.ConnectAsync().AsTask().WaitAsync(token);
                        bus.AddMethodHandler(this);
                    }
                    catch
                    {
                        bus.Dispose();
                        throw;
                    }
                    _bus = bus;
                    _desktop = await bus.CallMethodAsync(Embed(bus), static (message, _) =>
                    {
                        var reader = message.GetBodyReader();
                        reader.AlignStruct();
                        return reader.ReadString();
                    }).WaitAsync(token);
                }
                else if (!enabled) CloseBus();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e) { Log.LogWarning(e, "Linux accessibility bus unavailable"); }
        finally { CloseBus(); }
    }

    private void CloseBus()
    {
        var bus = _bus;
        _bus = null;
        _last = null;
        bus?.Dispose();
    }

    private static MessageBuffer StatusQuery(DBusConnection session)
    {
        using var w = session.GetMessageWriter();
        w.WriteMethodCallHeader(Bus, BusPath, Properties, "Get", "ss");
        w.WriteString(Status);
        w.WriteString("IsEnabled");
        return w.CreateMessage();
    }

    private static MessageBuffer AddressQuery(DBusConnection session)
    {
        using var w = session.GetMessageWriter();
        w.WriteMethodCallHeader(Bus, BusPath, Bus, "GetAddress");
        return w.CreateMessage();
    }

    private static MessageBuffer Embed(DBusConnection bus)
    {
        using var w = bus.GetMessageWriter();
        w.WriteMethodCallHeader(Prefix + "Registry", Root, Prefix + "Socket", "Embed", "(so)");
        w.WriteStructureStart();
        w.WriteString(bus.UniqueName!);
        w.WriteObjectPath(Root);
        return w.CreateMessage();
    }

    private static string ObjectPath(int id) => id switch
    {
        ApplicationId => Root, FrameId => Frame, _ => Nodes + id
    };

    private static void Reference(ref MessageWriter w, string name, AccessibilityNode? node)
    {
        w.WriteStructureStart();
        w.WriteString(node == null ? "" : name);
        w.WriteObjectPath(node == null ? Null : ObjectPath(node.Id));
    }

    private sealed record Snapshot(AccessibilityTree Tree, AccessibilityNode App, AccessibilityNode Window)
    {
        internal AccessibilityNode? Find(int id) => id switch
        {
            ApplicationId => App, FrameId => Window, _ => Tree.Find(id)
        };

        internal AccessibilityNode? FromPath(string? path) => path switch
        {
            Root => App, Frame => Window,
            _ when path?.StartsWith(Nodes, StringComparison.Ordinal) == true &&
                int.TryParse(path.AsSpan(Nodes.Length), out int id) && id > 0 => Tree.Find(id),
            _ => null
        };

        internal int Index(AccessibilityNode n)
        {
            if (n.Id == ApplicationId) return -1;
            if (Find(n.ParentId) is { } parent)
                for (int i = 0; i < parent.Children.Count; i++)
                    if (parent.Children[i].Id == n.Id) return i;
            return -1;
        }
    }

    private Snapshot ReadTree()
    {
        var tree = Tree;
        var p = Position;
        var frame = new AccessibilityNode(FrameId, ApplicationId, "frame", Title,
            new(0, 0, p.Width / p.Scale, p.Height / p.Scale), tree.Root == null ? [] : [tree.Root])
            { Focused = HasFocus, Focusable = true };
        var app = new AccessibilityNode(ApplicationId, -2, "application", Title, frame.Bounds, [frame]);
        return new(tree, app, frame);
    }

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        try { Handle(context); }
        catch (Exception e)
        {
            Log.LogWarning(e, "Invalid AT-SPI query {Member}", context.Request.MemberAsString);
            if (!context.ReplySent) context.ReplyError("org.freedesktop.DBus.Error.InvalidArgs", "Invalid AT-SPI request");
        }
        return default;
    }

    private void Handle(MethodContext context)
    {
        var message = context.Request;
        var reader = message.GetBodyReader();
        var name = context.Connection.UniqueName!;
        if (message is { InterfaceAsString: Prefix + "Cache", MemberAsString: "GetItems", PathAsString: CachePath })
        {
            GetItems(context, name);
            return;
        }
        var snapshot = ReadTree();
        if (snapshot.FromPath(message.PathAsString) is not { } n)
        {
            context.ReplyError("org.freedesktop.DBus.Error.UnknownObject", "Element unavailable");
            return;
        }
        var method = (message.InterfaceAsString, message.MemberAsString);
        var signature = method switch
        {
            (Application, "GetApplicationBusAddress") => "s",
            (Properties, "Get") => "v", (Properties, "GetAll") => "a{sv}", (Properties, "Set") => "",
            (Accessible, "GetChildren") => "a(so)",
            (Accessible, "GetChildAtIndex" or "GetApplication") or (Component, "GetAccessibleAtPoint") => "(so)",
            (Accessible, "GetIndexInParent") or (Text, "GetNSelections") => "i",
            (Accessible, "GetRole") or (Component, "GetLayer") => "u",
            (Accessible, "GetRoleName" or "GetLocalizedRoleName") or
            (Action, "GetName" or "GetLocalizedName" or "GetDescription" or "GetKeyBinding") or (Text, "GetText") => "s",
            (Accessible, "GetInterfaces") => "as", (Accessible, "GetState") => "au",
            (Accessible, "GetAttributes") => "a{ss}", (Accessible, "GetRelationSet") => "a(ua(so))",
            (Action, "GetActions") => "a(sss)", (Action, "DoAction") or (Component, "GrabFocus" or "Contains") => "b",
            (Component, "GetExtents") => "(iiii)", (Component, "GetPosition" or "GetSize") => "ii",
            _ => null
        };
        if (signature == null) { context.ReplyUnknownMethodError(); return; }
        var w = context.CreateReplyWriter(signature);
        try
        {
            switch (method)
            {
                case (Application, "GetApplicationBusAddress"): w.WriteString(""); break;
                case (Properties, "Get"):
                    if (!Property(ref w, snapshot, n, name, reader.ReadString(), reader.ReadString()))
                    {
                        context.ReplyError("org.freedesktop.DBus.Error.UnknownProperty", "Unknown property");
                        return;
                    }
                    break;
                case (Properties, "GetAll"):
                    var iface = reader.ReadString();
                    var dict = w.WriteDictionaryStart();
                    foreach (string key in Keys(iface))
                    {
                        w.WriteDictionaryEntryStart();
                        w.WriteString(key);
                        Property(ref w, snapshot, n, name, iface, key);
                    }
                    w.WriteDictionaryEnd(dict);
                    break;
                case (Properties, "Set"):
                    if (n.Id != ApplicationId || reader.ReadString() != Application || reader.ReadString() != "Id")
                    { context.ReplyUnknownMethodError(); return; }
                    _appId = reader.ReadVariantValue().GetInt32();
                    break;
                case (Accessible, "GetChildren"):
                    var children = w.WriteArrayStart(DBusType.Struct);
                    foreach (var child in n.Children) Reference(ref w, name, child);
                    w.WriteArrayEnd(children);
                    break;
                case (Accessible, "GetChildAtIndex"): Reference(ref w, name, n.Children.ElementAtOrDefault(reader.ReadInt32())); break;
                case (Accessible, "GetApplication"): Reference(ref w, name, snapshot.App); break;
                case (Accessible, "GetIndexInParent"): w.WriteInt32(snapshot.Index(n)); break;
                case (Accessible, "GetRole"): w.WriteUInt32(Role(n).Id); break;
                case (Accessible, "GetRoleName" or "GetLocalizedRoleName"): w.WriteString(Role(n).Name); break;
                case (Accessible, "GetInterfaces"): w.WriteArray(Interfaces(n)); break;
                case (Accessible, "GetState"): w.WriteArray(States(n)); break;
                case (Accessible, "GetAttributes"): w.WriteDictionaryEnd(w.WriteDictionaryStart()); break;
                case (Accessible, "GetRelationSet"): w.WriteArrayEnd(w.WriteArrayStart(DBusType.Struct)); break;
                case (Action, "GetActions"):
                    var actions = w.WriteArrayStart(DBusType.Struct);
                    if (n.Clickable && !n.Disabled)
                    {
                        w.WriteStructureStart();
                        w.WriteString("click"); w.WriteString(""); w.WriteString("");
                    }
                    w.WriteArrayEnd(actions);
                    break;
                case (Action, "DoAction"): w.WriteBool(reader.ReadInt32() == 0 && Post(n)); break;
                case (Action, "GetName" or "GetLocalizedName"): w.WriteString("click"); break;
                case (Action, _): w.WriteString(""); break;
                case (Component, "GrabFocus"): w.WriteBool(Post(n, true)); break;
                case (Component, "GetLayer"): w.WriteUInt32(3); break;
                case (Component, "Contains" or "GetAccessibleAtPoint"):
                    int x = reader.ReadInt32(), y = reader.ReadInt32();
                    var area = Bounds(snapshot, n, reader.ReadUInt32());
                    if (method.Item2 == "Contains")
                        w.WriteBool(x >= area.X && y >= area.Y && x < area.X + area.Width && y < area.Y + area.Height);
                    else
                    {
                        var scale = Position.Scale;
                        Reference(ref w, name, snapshot.Tree.HitTest(n.Bounds.X + (x - area.X) / scale, n.Bounds.Y + (y - area.Y) / scale));
                    }
                    break;
                case (Component, _):
                    var b = Bounds(snapshot, n, method.Item2 == "GetSize" ? 1 : reader.ReadUInt32());
                    if (method.Item2 == "GetExtents") w.WriteStructureStart();
                    if (method.Item2 != "GetSize") { w.WriteInt32(b.X); w.WriteInt32(b.Y); }
                    if (method.Item2 != "GetPosition") { w.WriteInt32(b.Width); w.WriteInt32(b.Height); }
                    break;
                case (Text, "GetText"): w.WriteString(Slice(Content(n), reader.ReadInt32(), reader.ReadInt32())); break;
                case (Text, "GetNSelections"): w.WriteInt32(0); break;
            }
            context.Reply(w.CreateMessage());
        }
        finally { w.Dispose(); }
    }
}

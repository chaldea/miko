using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Miko.Common;
using Miko.Events;
using Miko.Platform;
using static Miko.Windowing.MacOS.ObjC;

namespace Miko.Windowing.MacOS;

[SupportedOSPlatform("macos")]
internal sealed unsafe class AppKitWindow(WindowOptions options) : DesktopWindow(options)
{
    private const string Runtime = "/usr/lib/libobjc.dylib";
    private const string AppKit = "/System/Library/Frameworks/AppKit.framework/AppKit";
    private static readonly Dictionary<nint, AppKitWindow> Windows = [];
    private static nint _app, _mode, _viewClass;
    private nint _view, _cursor;
    private bool _dragging;
    private System.Runtime.ExceptionServices.ExceptionDispatchInfo? _failure;

    private void Fail(Exception error)
    {
        _failure ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error);
        Close();
    }

    protected override void CreateWindow()
    {
        var pool = AutoreleasePoolPush();
        try
        {
            if (_app == 0)
            {
                NativeLibrary.Load(AppKit);
                _app = SendPtr(GetClass("NSApplication"), GetSelector("sharedApplication"));
                _mode = ReadExportedConstant(AppKit, "NSDefaultRunLoopMode");
                SendVoid(_app, GetSelector("setActivationPolicy:"), (nuint)0);
                SendVoid(_app, GetSelector("finishLaunching"));
                RegisterView();
            }
            var rect = new Rect(0, 0, Size.X, Size.Y);
            Handle = InitWindow(Alloc("NSWindow"), GetSelector("initWithContentRect:styleMask:backing:defer:"),
                rect, 15, 2, 0);
            if (Handle == 0) throw new InvalidOperationException("NSWindow creation failed.");
            Windows.Add(Handle, this);
            SendVoid(Handle, GetSelector("setReleasedWhenClosed:"), false);
            SendVoid(Handle, GetSelector("setTitle:"), CreateNSString(Title));
            SendVoid(Handle, GetSelector("setAcceptsMouseMovedEvents:"), true);
            _view = InitView(SendPtr(_viewClass, GetSelector("alloc")), GetSelector("initWithFrame:"), rect);
            SendVoid(Handle, GetSelector("setContentView:"), _view);
            SendVoid(Handle, GetSelector("setDelegate:"), _view);
            SendVoid(Handle, GetSelector("makeFirstResponder:"), _view);
            SendVoid(Handle, GetSelector("center"));
            if (UseGL) GLContext = new MacGlContext(_view);
            Geometry();
        }
        finally { AutoreleasePoolPop(pool); }
    }

    private static nint Alloc(string name) => SendPtr(GetClass(name), GetSelector("alloc"));

    private static void RegisterView()
    {
        _viewClass = objc_allocateClassPair(GetClass("NSView"), "MikoDesktopView", 0);
        void Add(string name, nint method, string types) => class_addMethod(_viewClass, GetSelector(name), method, types);
        Add("acceptsFirstResponder", (nint)(delegate* unmanaged<nint, nint, byte>)&Accept, "B@:");
        Add("windowShouldClose:", (nint)(delegate* unmanaged<nint, nint, nint, byte>)&ShouldClose, "B@:@");
        foreach (string name in new[] { "windowDidResize:", "windowDidMove:", "windowDidChangeBackingProperties:",
                     "windowDidMiniaturize:", "windowDidDeminiaturize:", "windowDidBecomeKey:", "windowDidResignKey:" })
            Add(name, (nint)(delegate* unmanaged<nint, nint, nint, void>)&Changed, "v@:@");
        Add("keyDown:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&KeyDown, "v@:@");
        Add("insertText:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&Insert, "v@:@");
        Add("doCommandBySelector:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&IgnoreCommand, "v@::");
        objc_registerClassPair(_viewClass);
    }

    [UnmanagedCallersOnly]
    private static byte Accept(nint self, nint cmd) => 1;

    [UnmanagedCallersOnly]
    private static byte ShouldClose(nint self, nint cmd, nint window)
    {
        if (Windows.TryGetValue(window, out var owner)) owner.Close();
        return 0; // Keep the drawable alive until the render thread stops.
    }

    [UnmanagedCallersOnly]
    private static void Changed(nint self, nint cmd, nint notification)
    {
        if (!Windows.TryGetValue(SendPtr(self, GetSelector("window")), out var owner)) return;
        try
        {
            bool focused = SendBool(owner.Handle, GetSelector("isKeyWindow"));
            if (!focused) owner._dragging = false;
            owner.Focus(focused);
            owner.Geometry();
        }
        catch (Exception ex) { owner.Fail(ex); }
    }

    [UnmanagedCallersOnly]
    private static void KeyDown(nint self, nint cmd, nint e)
    {
        var events = SendPtr(GetClass("NSArray"), GetSelector("arrayWithObject:"), e);
        SendVoid(self, GetSelector("interpretKeyEvents:"), events);
    }

    [UnmanagedCallersOnly]
    private static void IgnoreCommand(nint self, nint cmd, nint selector) { }

    [UnmanagedCallersOnly]
    private static void Insert(nint self, nint cmd, nint text)
    {
        if (!Windows.TryGetValue(SendPtr(self, GetSelector("window")), out var owner)) return;
        if (SendPtr(text, GetSelector("isKindOfClass:"), GetClass("NSAttributedString")) != 0)
            text = SendPtr(text, GetSelector("string"));
        try { owner.Text(ReadNSString(text)); }
        catch (Exception ex) { owner.Fail(ex); }
    }

    private void Geometry()
    {
        var bounds = Frame(_view, "bounds");
        var origin = ConvertPoint(Handle, GetSelector("convertPointToScreen:"), default);
        var screen = Frame(SendPtr(SendPtr(GetClass("NSScreen"), GetSelector("screens")), GetSelector("firstObject")), "frame");
        UpdatePosition(new((int)origin.X, (int)(screen.Height - origin.Y - bounds.Height)));
        var size = SendBool(Handle, GetSelector("isMiniaturized")) ? default :
            new WindowPoint((int)bounds.Width, (int)bounds.Height);
        (GLContext as MacGlContext)?.Update();
        UpdateSize(size, SendDouble(Handle, GetSelector("backingScaleFactor")));
    }

    protected override void Show()
    {
        SendVoid(Handle, GetSelector("makeKeyAndOrderFront:"), (nint)0);
        SendVoid(_app, GetSelector("activateIgnoringOtherApps:"), true);
    }

    protected override void ResizeWindow(WindowPoint size)
        => SendVoid(Handle, GetSelector("setContentSize:"), new CGSize(size.X, size.Y));

    public override void DoEvents()
    {
        // NSApplication has one event queue for all windows, including attached DevTools.
        var pool = AutoreleasePoolPush();
        try
        {
            nint e;
            while (!IsClosing && (e = Next(_app, GetSelector("nextEventMatchingMask:untilDate:inMode:dequeue:"),
                       nuint.MaxValue, 0, _mode, 1)) != 0)
            {
                if (Windows.TryGetValue(SendPtr(e, GetSelector("window")), out var owner))
                    owner.Dispatch(e);
                SendVoid(_app, GetSelector("sendEvent:"), e);
            }
            SendVoid(_app, GetSelector("updateWindows"));
            _failure?.Throw();
        }
        finally { AutoreleasePoolPop(pool); }
    }

    private void Dispatch(nint e)
    {
        int type = (int)SendNUInt(e, GetSelector("type"));
        if (type is 10 or 11 or 12)
        {
            var key = KeyMap.Mac((ushort)SendNUInt(e, GetSelector("keyCode")));
            if (type == 10 && (SendNUInt(e, GetSelector("modifierFlags")) & (1 << 20)) != 0)
            {
                if (key == MikoKey.W) Close();
                if (key == MikoKey.Q)
                    foreach (var window in Windows.Values) window.Close();
            }
            if (type == 12)
            {
                var flags = SendNUInt(e, GetSelector("modifierFlags"));
                int bit = key switch
                {
                    MikoKey.CapsLock => 16, MikoKey.ShiftLeft or MikoKey.ShiftRight => 17,
                    MikoKey.ControlLeft or MikoKey.ControlRight => 18,
                    MikoKey.AltLeft or MikoKey.AltRight => 19, _ => 20
                };
                Key(key, (flags & (1u << bit)) != 0 && !Pressed(key));
            }
            else Key(key, type == 10);
            return;
        }
        if (type is not (>= 1 and <= 7 or 22 or 25 or 26 or 27)) return;
        var p = Location(e, GetSelector("locationInWindow"));
        int x = (int)Math.Floor(p.X), y = Size.Y - 1 - (int)Math.Floor(p.Y);
        if (!_dragging && (x < 0 || y < 0 || x >= Size.X || y >= Size.Y)) return;
        if (type == 22)
        {
            float scale = SendBool(e, GetSelector("hasPreciseScrollingDeltas")) ? -1 : -40;
            Scroll(x, y, scale * (float)SendDouble(e, GetSelector("scrollingDeltaX")),
                scale * (float)SendDouble(e, GetSelector("scrollingDeltaY")));
        }
        else if (type is 5 or 6 or 7 or 27)
        {
            Motion(x, y);
            if (_cursor != 0) SendVoid(_cursor, GetSelector("set"));
        }
        else
        {
            _dragging = type is 1 or 3 or 25;
            Button(type <= 2 ? MouseButton.Left : type <= 4 ? MouseButton.Right : MouseButton.Middle, _dragging, x, y);
        }
    }

    public override void SetCursor(Cursor cursor, CursorImage? image = null)
    {
        var pool = AutoreleasePoolPush();
        try
        {
            if (_cursor != 0) SendVoid(_cursor, GetSelector("release"));
            if (cursor == Cursor.None) image = new(1, 1, new byte[4], 0, 0);
            if (image == null)
            {
                var selector = cursor switch
                {
                    Cursor.Text => "IBeamCursor", Cursor.Pointer => "pointingHandCursor",
                    Cursor.NotAllowed => "operationNotAllowedCursor", Cursor.Move => "openHandCursor",
                    _ => "arrowCursor"
                };
                _cursor = SendPtr(SendPtr(GetClass("NSCursor"), GetSelector(selector)), GetSelector("retain"));
            }
            else
            {
                var bitmap = InitBitmap(Alloc("NSBitmapImageRep"),
                    GetSelector("initWithBitmapDataPlanes:pixelsWide:pixelsHigh:bitsPerSample:samplesPerPixel:hasAlpha:isPlanar:colorSpaceName:bitmapFormat:bytesPerRow:bitsPerPixel:"),
                    0, image.Width, image.Height, 8, 4, 1, 0, ReadExportedConstant(AppKit, "NSDeviceRGBColorSpace"),
                    2, image.Width * 4, 32);
                if (bitmap == 0) throw new InvalidOperationException("Cannot allocate cursor bitmap.");
                Marshal.Copy(image.Rgba, 0, SendPtr(bitmap, GetSelector("bitmapData")), image.Width * image.Height * 4);
                var icon = InitImage(Alloc("NSImage"), GetSelector("initWithSize:"), new CGSize(image.Width, image.Height));
                SendVoid(icon, GetSelector("addRepresentation:"), bitmap);
                _cursor = InitCursor(Alloc("NSCursor"), GetSelector("initWithImage:hotSpot:"), icon, new(image.HotspotX, image.HotspotY));
                SendVoid(icon, GetSelector("release"));
                SendVoid(bitmap, GetSelector("release"));
            }
            SendVoid(_cursor, GetSelector("set"));
        }
        finally { AutoreleasePoolPop(pool); }
    }

    protected override void Destroy()
    {
        var pool = AutoreleasePoolPush();
        Windows.Remove(Handle);
        SendVoid(Handle, GetSelector("setDelegate:"), (nint)0);
        SendVoid(Handle, GetSelector("close"));
        SendVoid(_cursor, GetSelector("release"));
        SendVoid(_view, GetSelector("release"));
        SendVoid(Handle, GetSelector("release"));
        AutoreleasePoolPop(pool);
    }

    private sealed class MacGlContext : GlContext
    {
        private static readonly nint Library = NativeLibrary.Load("/System/Library/Frameworks/OpenGL.framework/OpenGL");
        private nint _context;
        internal MacGlContext(nint view)
        {
            // 4.1 core, accelerated, double buffered, 24-bit RGB, alpha8 and stencil8.
            int* attrs = stackalloc int[] { 99, 0x4100, 73, 5, 8, 24, 11, 8, 13, 8, 0 };
            var format = SendPtr(Alloc("NSOpenGLPixelFormat"), GetSelector("initWithAttributes:"), (nint)attrs);
            _context = SendPtr(Alloc("NSOpenGLContext"), GetSelector("initWithFormat:shareContext:"), format, 0);
            SendVoid(format, GetSelector("release"));
            if (_context == 0) throw new InvalidOperationException("NSOpenGLContext creation failed.");
            SendVoid(_context, GetSelector("setView:"), view);
            int vsync = 1;
            SendVoid(_context, GetSelector("setValues:forParameter:"), (nint)(&vsync), (nint)222);
        }
        internal void Update() => SendVoid(_context, GetSelector("update"));
        protected override void Bind() => SendVoid(_context, GetSelector("makeCurrentContext"));
        public override void Clear() => SendVoid(GetClass("NSOpenGLContext"), GetSelector("clearCurrentContext"));
        public override void SwapBuffers() => SendVoid(_context, GetSelector("flushBuffer"));
        public override nint GetProcAddress(string name) => NativeLibrary.TryGetExport(Library, name, out var p) ? p : 0;
        public override void Dispose()
        {
            Clear();
            SendVoid(_context, GetSelector("clearDrawable"));
            SendVoid(_context, GetSelector("release"));
            _context = 0;
        }
    }

    private readonly record struct Rect(double X, double Y, double Width, double Height);
    private readonly record struct Point(double X, double Y);
    private static Rect Frame(nint obj, string selector)
    {
        var sel = GetSelector(selector);
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return GetRect(obj, sel);
        GetRectIntel(out var result, obj, sel);
        return result;
    }
    [DllImport(Runtime)] private static extern nint objc_allocateClassPair(nint parent, string name, nuint extra);
    [DllImport(Runtime)] private static extern void objc_registerClassPair(nint cls);
    [DllImport(Runtime)] private static extern byte class_addMethod(nint cls, nint selector, nint method, string encoding);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] private static extern nint InitWindow(nint obj, nint sel, Rect rect, nuint style, nuint backing, byte defer);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] private static extern nint InitView(nint obj, nint sel, Rect rect);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] private static extern Rect GetRect(nint obj, nint sel);
    [DllImport(Runtime, EntryPoint = "objc_msgSend_stret")] private static extern void GetRectIntel(out Rect rect, nint obj, nint sel);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] private static extern Point Location(nint obj, nint sel);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] private static extern Point ConvertPoint(nint obj, nint sel, Point p);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] private static extern nint Next(nint obj, nint sel, nuint mask, nint until, nint mode, byte dequeue);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] private static extern nint InitBitmap(nint obj, nint sel, nint planes, nint width, nint height, nint bits, nint samples, byte alpha, byte planar, nint space, nuint format, nint stride, nint pixelBits);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] private static extern nint InitImage(nint obj, nint sel, CGSize size);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] private static extern nint InitCursor(nint obj, nint sel, nint image, Point point);
}

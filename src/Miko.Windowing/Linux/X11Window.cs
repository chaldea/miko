using System.Runtime.InteropServices;
using System.Text;
using Miko.Common;
using Miko.Events;
using Miko.Platform;

namespace Miko.Windowing;

// Xlib uses C long for resource IDs, serials, event masks and client-message data.
internal sealed unsafe class X11Window(WindowOptions options) : DesktopWindow(options)
{
    private const string X = "libX11.so.6", GL = "libGL.so.1";
    private nint _display, _root, _map, _delete, _protocols, _im, _ic, _cursor;
    private static readonly Lazy<int> ThreadSupport = new(XInitThreads);
    private readonly Color? _firstFrameBackground = options.X11FirstFrameBackground;

    protected override void CreateWindow()
    {
        if (IntPtr.Size != 8) throw new PlatformNotSupportedException("X11 requires a 64-bit process.");
        if (ThreadSupport.Value == 0) throw new InvalidOperationException("XInitThreads failed.");
        _display = XOpenDisplay(0);
        if (_display == 0)
            throw new InvalidOperationException("Cannot open X11. Check DISPLAY and XAUTHORITY in the desktop session. Wayland requires XWayland.");
        int screen = XDefaultScreen(_display);
        _root = XRootWindow(_display, screen);
        // GLX_RGBA, DOUBLEBUFFER, RGB8, alpha8, stencil8
        int* attributes = stackalloc int[] { 4, 5, 8, 8, 9, 8, 10, 8, 11, 8, 13, 8, 0 };
        var visual = glXChooseVisual(_display, screen, attributes);
        if (visual == null) throw new InvalidOperationException("No double-buffered GLX RGBA visual with stencil. Check glxinfo -B.");
        try
        {
            _map = XCreateColormap(_display, _root, visual->Visual, 0);
            var settings = new Attributes
            {
                Colormap = _map,
                // Key, button, pointer motion, exposure, structure and focus changes.
                EventMask = 0x0f | (1 << 6) | (1 << 15) | (1 << 17) | (1 << 21)
            };
            int mask = (1 << 3) | (1 << 11) | (1 << 13);
            // X11 can expose the background between mapping and the first GLX swap.
            if (UseGL && _firstFrameBackground is { } bg)
            {
                settings.BackgroundPixel = (bg.R << 16) | (bg.G << 8) | bg.B;
                mask |= 1 << 1; // CWBackPixel
            }
            Handle = XCreateWindow(_display, _root, 0, 0, Size.X, Size.Y, 0, visual->Depth, 1,
                visual->Visual, mask, ref settings);
            if (Handle == 0) throw new InvalidOperationException("XCreateWindow failed.");
            if (UseGL)
                GLContext = new GlxContext(_display, Handle, glXCreateContext(_display, visual, 0, 1),
                    _firstFrameBackground.HasValue);
        }
        finally { XFree((nint)visual); }

        _delete = Atom("WM_DELETE_WINDOW");
        _protocols = Atom("WM_PROTOCOLS");
        XSetWMProtocols(_display, Handle, ref _delete, 1);
        XStoreName(_display, Handle, Title);
        var name = Encoding.UTF8.GetBytes(Title);
        XChangeProperty(_display, Handle, Atom("_NET_WM_NAME"), Atom("UTF8_STRING"), 8, 0, name, name.Length);
        XkbSetDetectableAutoRepeat(_display, 1, out _);
        XSetLocaleModifiers("");
        _im = XOpenIM(_display, 0, 0, 0);
        if (_im != 0)
            _ic = XCreateIC(_im, "inputStyle", 0x408, "clientWindow", Handle, "focusWindow", Handle, 0);
    }

    private nint Atom(string name) => XInternAtom(_display, name, 0);

    protected override void ApplyIcon(int width, int height, byte[] rgba)
    {
        var data = IconProperty(width, height, rgba);
        XChangeProperty(_display, Handle, Atom("_NET_WM_ICON"), Atom("CARDINAL"), 32, 0, data, data.Length);
    }

    internal static nuint[] IconProperty(int width, int height, ReadOnlySpan<byte> rgba)
    {
        // Xlib takes one native long per CARDINAL. Keep even a 1024px app icon
        // below the 65535-word X11 request limit without requiring BIG-REQUESTS.
        double scale = Math.Min(1, 192.0 / Math.Max(width, height));
        int w = Math.Max(1, (int)Math.Round(width * scale)), h = Math.Max(1, (int)Math.Round(height * scale));
        var data = new nuint[2 + w * h];
        data[0] = (nuint)w;
        data[1] = (nuint)h;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = 4 * ((int)((y + .5) * height / h) * width + (int)((x + .5) * width / w));
            data[2 + y * w + x] = (uint)(rgba[i + 3] << 24 | rgba[i] << 16 | rgba[i + 1] << 8 | rgba[i + 2]);
        }
        return data;
    }

    protected override void Show()
    {
        if (!UseGL || !_firstFrameBackground.HasValue) MapWindow(_display, Handle);
    }

    private static void MapWindow(nint display, nint window)
    {
        XMapWindow(display, window);
        XFlush(display);
    }

    protected override void ResizeWindow(WindowPoint size) => XResizeWindow(_display, Handle, size.X, size.Y);

    public override void DoEvents()
    {
        while (!IsClosing && XPending(_display) > 0)
        {
            XNextEvent(_display, out var e);
            if (XFilterEvent(ref e, 0) != 0) continue;
            switch (e.Type)
            {
                case 2: case 3: // KeyPress / KeyRelease
                    Key(KeyMap.X11((int)XLookupKeysym(ref e, 0)), e.Type == 2);
                    if (e.Type == 2) ReadText(ref e);
                    break;
                case 4: case 5:
                    int button = e.Detail;
                    if (button is >= 1 and <= 3)
                        Button((MouseButton)(button - 1), e.Type == 4, e.X, e.Y);
                    else if (e.Type == 4 && button is >= 4 and <= 7)
                        Scroll(e.X, e.Y, button == 6 ? -40 : button == 7 ? 40 : 0,
                            button == 4 ? -40 : button == 5 ? 40 : 0);
                    break;
                case 6: Motion(e.X, e.Y); break;
                case 9:
                    if (_ic != 0) XSetICFocus(_ic);
                    Focus(true);
                    break;
                case 10:
                    if (_ic != 0) XUnsetICFocus(_ic);
                    Focus(false);
                    break;
                case 12: Expose(); break;
                case 17: // An external client destroyed the window without WM_DELETE_WINDOW.
                    Handle = 0;
                    Close();
                    break;
                case 22: // ConfigureNotify
                    XTranslateCoordinates(_display, Handle, _root, 0, 0, out int x, out int y, out _);
                    UpdatePosition(new(x, y));
                    UpdateSize(new(e.Width, e.Height));
                    break;
                case 33 when e.MessageType == _protocols && e.Data0 == _delete:
                    Close();
                    break;
            }
        }
    }

    private void ReadText(ref XEvent e)
    {
        byte* bytes = stackalloc byte[128];
        if (_ic == 0)
        {
            int length = XLookupString(ref e, bytes, 128, 0, 0);
            if (length > 0) Text(Encoding.Latin1.GetString(bytes, length));
            return;
        }
        int count = Xutf8LookupString(_ic, ref e, bytes, 128, 0, out int status);
        if (status == -1) // XBufferOverflow
        {
            var buffer = new byte[count];
            fixed (byte* data = buffer)
                count = Xutf8LookupString(_ic, ref e, data, buffer.Length, 0, out status);
            if (status is 2 or 4) Text(Encoding.UTF8.GetString(buffer, 0, count));
        }
        else if (status is 2 or 4) Text(Encoding.UTF8.GetString(bytes, count));
    }

    public override void SetCursor(Cursor cursor, CursorImage? image = null)
    {
        nint next = 0;
        if (cursor == Cursor.None || image != null)
        {
            int w = image?.Width ?? 1, h = image?.Height ?? 1;
            XcursorImage* bitmap;
            try { bitmap = XcursorImageCreate(w, h); }
            catch (DllNotFoundException) { return; } // Minimal X11 installations may lack libXcursor.
            if (bitmap == null) return;
            bitmap->HotX = image?.HotspotX ?? 0;
            bitmap->HotY = image?.HotspotY ?? 0;
            if (image == null) bitmap->Pixels[0] = 0;
            else image.CopyPremultiplied(new Span<uint>(bitmap->Pixels, w * h));
            next = XcursorImageLoadCursor(_display, bitmap);
            XcursorImageDestroy(bitmap);
        }
        else if (cursor != Cursor.Default)
            next = XCreateFontCursor(_display, cursor switch
            {
                Cursor.Pointer => 60, Cursor.Text => 152, Cursor.Wait => 150, Cursor.Move => 52,
                Cursor.Help => 92, Cursor.NotAllowed => 88, _ => 68
            });
        XDefineCursor(_display, Handle, next);
        if (_cursor != 0) XFreeCursor(_display, _cursor);
        _cursor = next;
    }

    protected override void Destroy()
    {
        if (_display == 0) return;
        if (_cursor != 0) XFreeCursor(_display, _cursor);
        if (_ic != 0) XDestroyIC(_ic);
        if (_im != 0) XCloseIM(_im);
        if (Handle != 0) XDestroyWindow(_display, Handle);
        if (_map != 0) XFreeColormap(_display, _map);
        XCloseDisplay(_display);
    }

    internal static bool IsGlEntryPoint(string name) => name.StartsWith("gl", StringComparison.Ordinal);

    private sealed class GlxContext(nint display, nint window, nint context, bool mapOnFirstSwap) : GlContext
    {
        // Mesa can return a non-null dispatch stub for arbitrary names. In particular a
        // GLX context cannot answer EGL extension queries made by an optional GL provider.
        public override nint GetProcAddress(string name)
            => IsGlEntryPoint(name) ? glXGetProcAddressARB(name) : 0;
        protected override void Bind()
        {
            if (context == 0 || glXMakeCurrent(display, window, context) == 0)
                throw new InvalidOperationException("Cannot bind GLX context. Check glxinfo -B.");
        }
        public override void Clear() => glXMakeCurrent(display, 0, 0);
        public override void SwapBuffers()
        {
            if (mapOnFirstSwap)
            {
                MapWindow(display, window);
                mapOnFirstSwap = false;
            }
            glXSwapBuffers(display, window);
        }
        public override void Dispose()
        {
            Clear();
            if (context != 0) glXDestroyContext(display, context);
            context = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VisualInfo { public nint Visual, VisualId; public int Screen, Depth; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Attributes
    {
        public nint BackgroundPixmap, BackgroundPixel, BorderPixmap, BorderPixel;
        public int BitGravity, WinGravity, BackingStore;
        public nint BackingPlanes, BackingPixel;
        public int SaveUnder;
        public nint EventMask, DoNotPropagateMask;
        public int OverrideRedirect;
        public nint Colormap, Cursor;
    }
    // XEvent is 24 longs. The offsets below are the LP64 XKey/Button, XConfigure and XClientMessage unions.
    [StructLayout(LayoutKind.Explicit, Size = 192)]
    private struct XEvent
    {
        [FieldOffset(0)] public int Type;
        [FieldOffset(64)] public int X;
        [FieldOffset(68)] public int Y;
        [FieldOffset(84)] public int Detail;
        [FieldOffset(56)] public int Width;
        [FieldOffset(60)] public int Height;
        [FieldOffset(40)] public nint MessageType;
        [FieldOffset(56)] public nint Data0;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct XcursorImage
    {
        public int Version, Size, Width, Height, HotX, HotY, Delay;
        public uint* Pixels;
    }

    [DllImport(X)] private static extern int XInitThreads();
    [DllImport(X)] private static extern nint XOpenDisplay(nint name);
    [DllImport(X)] private static extern int XDefaultScreen(nint d);
    [DllImport(X)] private static extern nint XRootWindow(nint d, int screen);
    [DllImport(X)] private static extern nint XCreateColormap(nint d, nint root, nint visual, int alloc);
    [DllImport(X)] private static extern nint XCreateWindow(nint d, nint parent, int x, int y, int w, int h,
        int border, int depth, int type, nint visual, nint mask, ref Attributes attributes);
    [DllImport(X)] private static extern int XMapWindow(nint d, nint w);
    [DllImport(X)] private static extern int XFlush(nint d);
    [DllImport(X)] private static extern int XResizeWindow(nint d, nint w, int width, int height);
    [DllImport(X)] private static extern int XTranslateCoordinates(nint d, nint from, nint to, int x, int y, out int dx, out int dy, out nint child);
    [DllImport(X)] private static extern nint XInternAtom(nint d, string name, int onlyExisting);
    [DllImport(X)] private static extern int XSetWMProtocols(nint d, nint w, ref nint protocols, int count);
    [DllImport(X)] private static extern int XStoreName(nint d, nint w, string name);
    [DllImport(X)] private static extern int XChangeProperty(nint d, nint w, nint property, nint type, int format, int mode, byte[] data, int count);
    [DllImport(X)] private static extern int XChangeProperty(nint d, nint w, nint property, nint type, int format, int mode, nuint[] data, int count);
    [DllImport(X)] private static extern int XPending(nint d);
    [DllImport(X)] private static extern int XNextEvent(nint d, out XEvent e);
    [DllImport(X)] private static extern int XFilterEvent(ref XEvent e, nint w);
    [DllImport(X)] private static extern int XkbSetDetectableAutoRepeat(nint d, int enabled, out int supported);
    [DllImport(X)] private static extern nint XLookupKeysym(ref XEvent e, int index);
    [DllImport(X)] private static extern int XLookupString(ref XEvent e, byte* text, int size, nint symbol, nint state);
    [DllImport(X)] private static extern nint XSetLocaleModifiers(string modifiers);
    [DllImport(X)] private static extern nint XOpenIM(nint d, nint db, nint name, nint type);
    [DllImport(X)] private static extern nint XCreateIC(nint im, string style, nint flags, string client, nint w, string focus, nint target, nint end);
    [DllImport(X)] private static extern void XSetICFocus(nint ic);
    [DllImport(X)] private static extern void XUnsetICFocus(nint ic);
    [DllImport(X)] private static extern int Xutf8LookupString(nint ic, ref XEvent e, byte* bytes, int size, nint symbol, out int status);
    [DllImport(X)] private static extern void XDestroyIC(nint ic);
    [DllImport(X)] private static extern int XCloseIM(nint im);
    [DllImport(X)] private static extern nint XCreateFontCursor(nint d, int shape);
    [DllImport(X)] private static extern int XDefineCursor(nint d, nint w, nint cursor);
    [DllImport(X)] private static extern int XFreeCursor(nint d, nint cursor);
    [DllImport("libXcursor.so.1")] private static extern XcursorImage* XcursorImageCreate(int width, int height);
    [DllImport("libXcursor.so.1")] private static extern nint XcursorImageLoadCursor(nint d, XcursorImage* image);
    [DllImport("libXcursor.so.1")] private static extern void XcursorImageDestroy(XcursorImage* image);
    [DllImport(X)] private static extern int XDestroyWindow(nint d, nint w);
    [DllImport(X)] private static extern int XFreeColormap(nint d, nint map);
    [DllImport(X)] private static extern int XFree(nint data);
    [DllImport(X)] private static extern int XCloseDisplay(nint d);
    [DllImport(GL)] private static extern VisualInfo* glXChooseVisual(nint d, int screen, int* attributes);
    [DllImport(GL)] private static extern nint glXCreateContext(nint d, VisualInfo* visual, nint share, int direct);
    [DllImport(GL)] private static extern int glXMakeCurrent(nint d, nint w, nint context);
    [DllImport(GL)] private static extern nint glXGetProcAddressARB(string name);
    [DllImport(GL)] private static extern void glXSwapBuffers(nint d, nint w);
    [DllImport(GL)] private static extern void glXDestroyContext(nint d, nint context);
}

using System.ComponentModel;
using System.Runtime.InteropServices;
using Miko.Common;
using Miko.Events;
using Miko.Platform;

namespace Miko.Windowing;

internal sealed unsafe class Win32Window(WindowOptions options) : DesktopWindow(options)
{
    private const string User = "user32.dll", Gdi = "gdi32.dll", GL = "opengl32.dll";
    private const string ClassName = "MikoDesktopWindow";
    private const uint Style = 0x00CF0000; // WS_OVERLAPPEDWINDOW
    [ThreadStatic] private static Dictionary<nint, Win32Window>? _windows;
    private nint _dc, _cursor, _custom, _icon;
    private char _highSurrogate;
    private CursorImage? _customImage;
    private bool _timerActive;
    private System.Runtime.ExceptionServices.ExceptionDispatchInfo? _failure;

    protected override void CreateWindow()
    {
        var instance = GetModuleHandleW(0);
        fixed (char* name = ClassName)
        {
            var wc = new WindowClass
            {
                Style = 0x20, // CS_OWNDC, the GL context keeps its DC for the lifetime of the window
                Procedure = &WindowProc, Instance = instance, Name = name
            };
            if (RegisterClassW(ref wc) == 0 && Marshal.GetLastWin32Error() != 1410)
                throw new Win32Exception();
        }
        var bounds = OuterSize(Size);
        Handle = CreateWindowExW(0, ClassName, Title, Style, int.MinValue, int.MinValue,
            bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, 0, 0, instance, 0);
        if (Handle == 0) throw new Win32Exception();
        (_windows ??= []).Add(Handle, this);
        _cursor = LoadCursorW(0, 32512);
        if (!UseGL) return;
        _dc = GetDC(Handle);
        var format = new PixelFormat
        {
            Size = (ushort)sizeof(PixelFormat), Version = 1,
            Flags = 0x25, // PFD_DRAW_TO_WINDOW | PFD_SUPPORT_OPENGL | PFD_DOUBLEBUFFER
            ColorBits = 32, AlphaBits = 8, DepthBits = 24, StencilBits = 8
        };
        int index = ChoosePixelFormat(_dc, ref format);
        if (index == 0 || !SetPixelFormat(_dc, index, ref format))
            throw new Win32Exception();
        GLContext = new WglContext(_dc, wglCreateContext(_dc));
    }

    private static Rect OuterSize(WindowPoint size)
    {
        var rect = new Rect { Right = size.X, Bottom = size.Y };
        if (!AdjustWindowRect(ref rect, Style, false)) throw new Win32Exception();
        return rect;
    }

    protected override void Show()
    {
        ShowWindow(Handle, 5);
        SetTimerResolution(true);
    }
    protected override void ResizeWindow(WindowPoint size)
    {
        var bounds = OuterSize(size);
        SetWindowPos(Handle, 0, 0, 0, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, 0x16);
    }

    public override void DoEvents()
    {
        while (!IsClosing && PeekMessageW(out var msg, 0, 0, 0, 1))
        {
            if (msg.Id == 0x12) { Close(); break; }
            if (msg.Id is 0x100 or 0x104) TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }
        _failure?.Throw();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static nint WindowProc(nint hwnd, uint msg, nint w, nint l)
    {
        if (_windows != null && _windows.TryGetValue(hwnd, out var window))
        {
            try { return window.Process(msg, w, l); }
            catch (Exception error)
            {
                // Never unwind managed exceptions through user32's native callback.
                window._failure ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error);
                window.Close();
                return 0;
            }
        }
        return DefWindowProcW(hwnd, msg, w, l);
    }

    private nint Process(uint msg, nint w, nint l)
    {
        int x = (short)l, y = (short)(l >> 16);
        switch (msg)
        {
            case 0x03: UpdatePosition(new(x, y)); break;
            case 0x05: // WM_SIZE, wParam == SIZE_MINIMIZED
                SetTimerResolution(w != 1);
                UpdateSize(new((ushort)x, (ushort)y));
                break;
            case 0x07: Focus(true); break;
            case 0x08: Focus(false); _highSurrogate = default; break;
            case 0x0F: Expose(); break; // DefWindowProc validates the paint region.
            case 0x10: Close(); return 0;
            case 0x14: return 1; // WM_ERASEBKGND
            case 0x20 when x == 1: SetCursor(_cursor); return 1;
            case 0x100: case 0x101: case 0x104: case 0x105:
                Key(KeyMap.Windows((int)w, (int)(l >> 16) & 0x1ff), (msg & 1) == 0);
                break;
            case 0x102: // WM_CHAR is UTF-16
                char ch = (char)w;
                if (char.IsHighSurrogate(ch)) _highSurrogate = ch;
                else
                {
                    if (!char.IsLowSurrogate(ch)) Text(ch.ToString());
                    else if (_highSurrogate != 0) Text(new string([_highSurrogate, ch]));
                    _highSurrogate = default;
                }
                return 0;
            case 0x200: Motion(x, y); break;
            case 0x201: case 0x202: case 0x204: case 0x205: case 0x207: case 0x208:
                bool down = msg is 0x201 or 0x204 or 0x207;
                if (down) SetCapture(Handle);
                Button(msg <= 0x202 ? MouseButton.Left : msg <= 0x205 ? MouseButton.Right : MouseButton.Middle, down, x, y);
                if (!down && (w & 0x13) == 0) ReleaseCapture();
                return 0;
            case 0x215: ReleaseButtons(); break;
            case 0x20A: case 0x20E:
                var p = new Point { X = x, Y = y };
                ScreenToClient(Handle, ref p);
                float delta = (short)(w >> 16) / 3f;
                Scroll(p.X, p.Y, msg == 0x20E ? delta : 0, msg == 0x20A ? -delta : 0);
                return 0;
        }
        return DefWindowProcW(Handle, msg, w, l);
    }

    // The 1 ms render-loop idle wait otherwise rounds to a full system tick (~15.6 ms).
    // A visible window can keep animating without keyboard focus. Release the request
    // while minimized and balance it on destruction even after a render-thread failure.
    private void SetTimerResolution(bool active)
    {
        if (_timerActive == active) return;
        if (active) _timerActive = timeBeginPeriod(1) == 0;
        else { timeEndPeriod(1); _timerActive = false; }
    }

    public override void SetCursor(Cursor cursor, CursorImage? image = null)
    {
        if (image != null && image != _customImage)
        {
            if (_custom != 0) DestroyCursor(_custom);
            _custom = CreateIconOrCursor(image, false);
            _customImage = image;
        }
        _cursor = image != null && _custom != 0 ? _custom : cursor == Cursor.None ? 0 :
            LoadCursorW(0, cursor switch
            {
                Cursor.Pointer => 32649, Cursor.Text => 32513, Cursor.Wait => 32514,
                Cursor.Move => 32646, Cursor.NotAllowed => 32648, Cursor.Help => 32651, _ => 32512
            });
        SetCursor(_cursor);
    }

    protected override void ApplyIcon(int width, int height, byte[] rgba)
    {
        var icon = CreateIconOrCursor(new CursorImage(width, height, rgba, 0, 0), true);
        if (icon == 0) return;
        SendMessageW(Handle, 0x80, 0, icon); // WM_SETICON, ICON_SMALL
        SendMessageW(Handle, 0x80, 1, icon); // ICON_BIG
        if (_icon != 0) DestroyIcon(_icon);
        _icon = icon;
    }

    private nint CreateIconOrCursor(CursorImage image, bool icon)
    {
        var header = new BitmapHeader { Size = 40, Width = image.Width, Height = -image.Height, Planes = 1, Bits = 32 };
        var color = CreateDIBSection(_dc, ref header, 0, out var pixels, 0, 0);
        if (color == 0) return 0;
        var mask = CreateBitmap(image.Width, image.Height, 1, 1, 0);
        try
        {
            image.CopyPremultiplied(new Span<uint>((void*)pixels, image.Width * image.Height));
            var info = new IconInfo { Icon = icon ? 1 : 0, X = image.HotspotX, Y = image.HotspotY, Mask = mask, Color = color };
            return CreateIconIndirect(ref info);
        }
        finally { DeleteObject(color); DeleteObject(mask); }
    }

    protected override void Destroy()
    {
        SetTimerResolution(false);
        if (_dc != 0) ReleaseDC(Handle, _dc);
        _windows?.Remove(Handle);
        if (Handle != 0) DestroyWindow(Handle);
        if (_icon != 0) DestroyIcon(_icon);
        if (_custom != 0) DestroyCursor(_custom);
    }

    private sealed class WglContext(nint dc, nint context) : GlContext
    {
        private static readonly nint Library = NativeLibrary.Load(GL, typeof(WglContext).Assembly, DllImportSearchPath.System32);
        public override nint GetProcAddress(string name)
        {
            var address = wglGetProcAddress(name);
            if (address is not (0 or 1 or 2 or 3 or -1)) return address;
            return NativeLibrary.TryGetExport(Library, name, out address) ? address : 0;
        }
        protected override void Bind()
        {
            if (context == 0 || !wglMakeCurrent(dc, context)) throw new Win32Exception();
        }
        public override void Clear() => wglMakeCurrent(0, 0);
        public override void SwapBuffers() => Win32Window.SwapBuffers(dc);
        public override void Dispose()
        {
            Clear();
            if (context != 0) wglDeleteContext(context);
            context = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowClass
    {
        public uint Style;
        public delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint> Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Brush, Menu;
        public char* Name;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public Point Point; public uint Private; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo { public int Icon, X, Y; public nint Mask, Color; }
    [StructLayout(LayoutKind.Sequential, Size = 40)]
    private struct BitmapHeader { public int Size, Width, Height; public ushort Planes, Bits; }
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct PixelFormat
    {
        [FieldOffset(0)] public ushort Size;
        [FieldOffset(2)] public ushort Version;
        [FieldOffset(4)] public uint Flags;
        [FieldOffset(9)] public byte ColorBits;
        [FieldOffset(16)] public byte AlphaBits;
        [FieldOffset(23)] public byte DepthBits;
        [FieldOffset(24)] public byte StencilBits;
    }

    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint milliseconds);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint milliseconds);
    [DllImport("kernel32.dll")] private static extern nint GetModuleHandleW(nint name);
    [DllImport(User, SetLastError = true)] private static extern ushort RegisterClassW(ref WindowClass wc);
    [DllImport(User, CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint CreateWindowExW(
        uint ex, string name, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport(User)] private static extern bool ShowWindow(nint window, int cmd);
    [DllImport(User)] private static extern bool DestroyWindow(nint window);
    [DllImport(User, SetLastError = true)] private static extern bool AdjustWindowRect(ref Rect rect, uint style, bool menu);
    [DllImport(User)] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);
    [DllImport(User)] private static extern nint GetDC(nint window);
    [DllImport(User)] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport(User)] private static extern bool PeekMessageW(out Message msg, nint hwnd, uint min, uint max, uint remove);
    [DllImport(User)] private static extern bool TranslateMessage(ref Message msg);
    [DllImport(User)] private static extern nint DispatchMessageW(ref Message msg);
    [DllImport(User)] private static extern nint DefWindowProcW(nint window, uint msg, nint w, nint l);
    [DllImport(User)] private static extern nint SetCapture(nint window);
    [DllImport(User)] private static extern bool ReleaseCapture();
    [DllImport(User)] private static extern bool ScreenToClient(nint window, ref Point point);
    [DllImport(User)] private static extern nint LoadCursorW(nint instance, nint id);
    [DllImport(User)] private static extern nint SetCursor(nint cursor);
    [DllImport(User)] private static extern bool DestroyCursor(nint cursor);
    [DllImport(User)] private static extern nint CreateIconIndirect(ref IconInfo info);
    [DllImport(User)] private static extern nint SendMessageW(nint window, uint message, nint w, nint l);
    [DllImport(User)] private static extern bool DestroyIcon(nint icon);
    [DllImport(Gdi)] private static extern nint CreateBitmap(int w, int h, uint planes, uint bits, nint data);
    [DllImport(Gdi)] private static extern nint CreateDIBSection(nint dc, ref BitmapHeader header, uint usage, out nint data, nint section, uint offset);
    [DllImport(Gdi)] private static extern bool DeleteObject(nint obj);
    [DllImport(Gdi, SetLastError = true)] private static extern int ChoosePixelFormat(nint dc, ref PixelFormat format);
    [DllImport(Gdi, SetLastError = true)] private static extern bool SetPixelFormat(nint dc, int index, ref PixelFormat format);
    [DllImport(Gdi)] private static extern bool SwapBuffers(nint dc);
    [DllImport(GL, SetLastError = true)] private static extern nint wglCreateContext(nint dc);
    [DllImport(GL, SetLastError = true)] private static extern bool wglMakeCurrent(nint dc, nint context);
    [DllImport(GL)] private static extern bool wglDeleteContext(nint context);
    [DllImport(GL)] private static extern nint wglGetProcAddress(string name);
}

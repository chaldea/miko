using Miko.Common;
using Miko.Events;
using Miko.Graphics;
using Miko.Platform;
using Miko.Windowing.Common;

namespace Miko.Windowing;

public readonly record struct WindowPoint(int X, int Y);
public enum GraphicsAPI { Default, None }
public sealed record WindowOptions
{
    public required string Title { get; init; }
    public required WindowPoint Size { get; init; }
    public GraphicsAPI API { get; init; }

    /// <summary>
    /// On X11, defer showing the GL window until its first buffer swap and use this
    /// opaque color while the window manager exposes it. Unset for immediate display.
    /// </summary>
    public Color? X11FirstFrameBackground { get; init; }
}

/// <summary>Unassociated RGBA8 pixels. Native cursor creation must never read beyond this buffer.</summary>
public sealed class CursorImage
{
    internal int Width { get; }
    internal int Height { get; }
    internal byte[] Rgba { get; }
    internal int HotspotX { get; }
    internal int HotspotY { get; }

    public CursorImage(int width, int height, byte[] rgba, int hotspotX, int hotspotY)
    {
        ArgumentNullException.ThrowIfNull(rgba);
        if (width <= 0 || height <= 0 || (long)width * height != rgba.Length / 4 || rgba.Length % 4 != 0)
            throw new ArgumentException("Expected exactly four bytes per cursor pixel.", nameof(rgba));
        if ((uint)hotspotX >= width || (uint)hotspotY >= height)
            throw new ArgumentOutOfRangeException(nameof(hotspotX), "Hotspot must be inside the cursor.");
        (Width, Height, Rgba, HotspotX, HotspotY) = (width, height, rgba, hotspotX, hotspotY);
    }

    internal void CopyPremultiplied(Span<uint> target)
    {
        for (int i = 0; i < target.Length; i++)
        {
            int offset = i * 4;
            uint alpha = Rgba[offset + 3];
            uint r = Rgba[offset] * alpha / 255, g = Rgba[offset + 1] * alpha / 255, b = Rgba[offset + 2] * alpha / 255;
            target[i] = alpha << 24 | r << 16 | g << 8 | b;
        }
    }
}

/// <summary>
/// The calling thread owns the window and dispatches input. Close only requests shutdown:
/// the render thread must release the current context before the native window is destroyed.
/// </summary>
public abstract class DesktopWindow : IDisposable
{
    private readonly HashSet<MikoKey> _keys = [];
    private readonly HashSet<MouseButton> _buttons = [];
    private int _x, _y;
    private volatile bool _closing;
    private bool _disposed;
    private bool _focused;

    internal DesktopWindow(WindowOptions options)
    {
        Title = options.Title;
        Size = FramebufferSize = options.Size;
        UseGL = options.API != GraphicsAPI.None;
    }

    public static DesktopWindow Create(WindowOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Size.X <= 0 || options.Size.Y <= 0)
            throw new ArgumentOutOfRangeException(nameof(options));
        if (OperatingSystem.IsMacOS()) return new MacOS.AppKitWindow(options);
        if (OperatingSystem.IsWindows()) return new Win32Window(options);
        if (OperatingSystem.IsLinux()) return new X11Window(options);
        throw new PlatformNotSupportedException();
    }

    public string Title { get; }
    public nint Handle { get; protected set; }
    public WindowPoint Position { get; private set; }
    public WindowPoint Size { get; private set; }
    public WindowPoint FramebufferSize { get; private set; }
    public bool IsClosing => _closing;
    protected bool UseGL { get; }
    public GlContext? GLContext { get; protected set; }

    public event Action? Load;
    public event Action<WindowPoint>? Resize, Move, FramebufferResize;
    public event Action<bool>? FocusChanged;
    public event Action<SilkInputMessage>? Input;
    public event Action? Exposed;

    public void Initialize()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Handle != 0) throw new InvalidOperationException("Window already initialized.");
        CreateWindow();
        GLContext?.MakeCurrent();
        Load?.Invoke();
        Show();
    }

    public void Close() => _closing = true;
    protected abstract void CreateWindow();
    protected abstract void Show();
    protected abstract void Destroy();
    public abstract void DoEvents();
    public void SetSize(WindowPoint size)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Handle == 0) throw new InvalidOperationException("Window not initialized.");
        if (size.X <= 0 || size.Y <= 0) throw new ArgumentOutOfRangeException(nameof(size));
        ResizeWindow(size);
    }

    protected abstract void ResizeWindow(WindowPoint size);
    public abstract void SetCursor(Cursor cursor, CursorImage? image = null);

    /// <summary>Set the running window's icon on Win32 and X11. macOS uses the app bundle icon.</summary>
    public void SetWindowIcon(Image image)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Handle == 0) throw new InvalidOperationException("Window not initialized.");
        ArgumentNullException.ThrowIfNull(image);
        if (OperatingSystem.IsMacOS()) return;
        int width = image.Width, height = image.Height;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        var rgba = new byte[checked(width * height * 4)];
        if (!image.ReadPixels(rgba, ImagePixelFormat.Rgba8888))
            throw new ArgumentException("Unable to read icon pixels.", nameof(image));
        ApplyIcon(width, height, rgba);
    }

    protected virtual void ApplyIcon(int width, int height, byte[] rgba) { }

    protected void Expose() => Exposed?.Invoke();

    protected void UpdatePosition(WindowPoint position)
    {
        if (Position == position) return;
        Position = position;
        Move?.Invoke(position);
    }

    protected void UpdateSize(WindowPoint size, double scale = 1)
    {
        var pixels = new WindowPoint((int)Math.Round(size.X * scale), (int)Math.Round(size.Y * scale));
        bool resized = Size != size, changed = FramebufferSize != pixels;
        Size = size;
        FramebufferSize = pixels;
        if (resized) Resize?.Invoke(size);
        if (changed) FramebufferResize?.Invoke(pixels);
        if (changed && !resized) Expose();
    }

    protected void Focus(bool active)
    {
        if (!active)
        {
            // A system shortcut, modal dialog or mouse capture loss can swallow key/button up.
            foreach (var key in _keys.ToArray()) Key(key, false);
            ReleaseButtons();
        }
        if (_focused == active) return;
        _focused = active;
        FocusChanged?.Invoke(active);
    }

    protected void ReleaseButtons()
    {
        foreach (var button in _buttons.ToArray()) Button(button, false, _x, _y);
    }

    protected void Motion(int x, int y)
    {
        (_x, _y) = (x, y);
        Input?.Invoke(SilkInputMessage.Pointer(SilkInputMessageKind.PointerMove, x, y));
    }

    protected void Button(MouseButton button, bool down, int x, int y)
    {
        (_x, _y) = (x, y);
        if (!(down ? _buttons.Add(button) : _buttons.Remove(button))) return;
        Input?.Invoke(SilkInputMessage.Pointer(down ? SilkInputMessageKind.PointerDown :
            SilkInputMessageKind.PointerUp, x, y, button));
    }

    protected void Scroll(int x, int y, float dx, float dy)
        => Input?.Invoke(SilkInputMessage.Scroll(x, y, dx, dy));

    protected bool Pressed(MikoKey key) => _keys.Contains(key);

    protected void Key(MikoKey key, bool down)
    {
        // Hosts implement repeat for editing keys. Repeated OS text remains independent.
        if (key == MikoKey.Unknown || !(down ? _keys.Add(key) : _keys.Remove(key))) return;
        var mods = MikoKeyModifiers.None;
        if (Pressed(MikoKey.ControlLeft) || Pressed(MikoKey.ControlRight)) mods |= MikoKeyModifiers.Control;
        if (Pressed(MikoKey.ShiftLeft) || Pressed(MikoKey.ShiftRight)) mods |= MikoKeyModifiers.Shift;
        if (Pressed(MikoKey.AltLeft) || Pressed(MikoKey.AltRight)) mods |= MikoKeyModifiers.Alt;
        if (Pressed(MikoKey.MetaLeft) || Pressed(MikoKey.MetaRight)) mods |= MikoKeyModifiers.Meta;
        Input?.Invoke(SilkInputMessage.Keyboard(down ? SilkInputMessageKind.KeyDown :
            SilkInputMessageKind.KeyUp, key, mods));
    }

    protected void Text(string? value)
    {
        if (!string.IsNullOrEmpty(value) && !char.IsControl(value[0]))
            Input?.Invoke(SilkInputMessage.TextInput(value));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Close();
        try { GLContext?.Dispose(); }
        finally { Destroy(); }
        Handle = 0;
    }
}

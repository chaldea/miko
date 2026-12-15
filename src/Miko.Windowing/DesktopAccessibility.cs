using Microsoft.Extensions.Logging;
using Miko.Core;
using Miko.Platform;
using Silk.NET.Windowing;

namespace Miko.Windowing;

/// <summary>The event thread owns the window. System queries may arrive on other threads.
/// Keep geometry and actions separate from the controller's synchronized, lazy DOM snapshot.</summary>
internal abstract class DesktopAccessibility(IWindow window, MikoInteractionController controller, ILogger logger) : IDisposable
{
    private int _dirty;
    private volatile bool _disposed;
    private volatile Geometry _geometry = new(0, 0, 1, 1, 1);
    protected sealed record Geometry(int X, int Y, int Width, int Height, float Scale);
    protected Geometry Position => _geometry;
    protected string Title { get; } = window.Title;
    protected ILogger Log => logger;
    protected bool Active => !_disposed && _queried;
    private volatile bool _queried;
    protected volatile bool HasFocus = true;

    internal static DesktopAccessibility? Attach(IWindow window, MikoInteractionController controller, ILogger logger)
    {
        DesktopAccessibility? host = null;
        try
        {
            if (OperatingSystem.IsMacOS() && window.Native?.Cocoa is { } ns)
                host = new MacAccessibility(window, controller, logger, ns);
            else if (OperatingSystem.IsWindows() && window.Native?.Win32 is { } win)
                host = new WindowsAccessibility(window, controller, logger, win.Hwnd);
            else if (OperatingSystem.IsLinux())
                host = new LinuxAccessibility(window, controller, logger);
            if (host == null) return null;
            host.UpdateGeometry();
            window.FocusChanged += host.Focus;
            window.Move += host.Move;
            window.FramebufferResize += host.Move;
            controller.Engine.Accessibility.Invalidated += host.Invalidate;
            host.Connect();
            return host;
        }
        catch (Exception e)
        {
            host?.Dispose();
            logger.LogWarning(e, "Could not register desktop accessibility");
            return null;
        }
    }

    private void UpdateGeometry()
    {
        var p = OperatingSystem.IsLinux() && window.Native?.Wayland != null ? default : window.Position;
        var size = window.FramebufferSize;
        float scale = window.Size.X > 0 && size.X > 0 ? (float)size.X / window.Size.X : 1;
        _geometry = new(p.X, p.Y, size.X, size.Y, scale);
    }

    private void Move(Silk.NET.Maths.Vector2D<int> _) { UpdateGeometry(); Invalidate(); }
    private void Focus(bool focused) { HasFocus = focused; Invalidate(); }
    private void Invalidate() => Interlocked.Exchange(ref _dirty, 1);

    internal void Flush()
    {
        if (Interlocked.Exchange(ref _dirty, 0) == 0 || !Active) return;
        try { Changed(); }
        catch (Exception e) { logger.LogWarning(e, "Could not send accessibility update"); }
    }

    protected AccessibilityTree Tree
    {
        get
        {
            if (_disposed) return new(null);
            _queried = true;
            return controller.GetAccessibilityTree();
        }
    }

    protected bool Post(AccessibilityNode? node, bool focus = false)
    {
        if (_disposed || node == null || node.Disabled || !(focus ? node.Focusable : node.Clickable)) return false;
        controller.PostAccessibilityAction(node.Id, focus);
        return true;
    }

    protected abstract void Connect();
    protected abstract void Changed();
    protected abstract void Disconnect();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        window.FocusChanged -= Focus;
        window.Move -= Move;
        window.FramebufferResize -= Move;
        controller.Engine.Accessibility.Invalidated -= Invalidate;
        Disconnect();
    }
}

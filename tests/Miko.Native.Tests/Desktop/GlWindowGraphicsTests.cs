using Miko.Common;
using Miko.Hosting;
using Miko.Windowing;
using Miko.Windowing.Common;

namespace Miko.Native.Tests.Desktop;

public class GlWindowGraphicsTests
{
    private sealed class DesktopGlFactAttribute : FactAttribute
    {
        public DesktopGlFactAttribute()
        {
            if (!(OperatingSystem.IsWindows() && Environment.UserInteractive)
                && !(OperatingSystem.IsLinux() && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))))
                Skip = "Requires a Windows or X11 desktop with OpenGL 3.3.";
        }
    }

    [DesktopGlFact]
    public void CachedSvgAtlasPreservesColorsAndRoundedClippingAfterScrolling()
    {
        using var window = DesktopWindow.Create(new WindowOptions { Title = "Miko SVG test", Size = new(64, 64) });
        window.Initialize();
        using var graphics = new GlWindowGraphics(window, new MikoEngineBuilder().Build().Graphics);
        graphics.Initialize();
        using var surface = graphics.Device.CreateSurface(64, 64)!;
        var context = surface.Context;
        using var icon = context.Graphics.DecodeImage(
            "<svg viewBox='0 0 16 16'><rect width='8' height='16' fill='#ff0000'/><rect x='8' width='8' height='16' fill='#0000ff'/></svg>"u8)!;
        context.Clear(Color.White);
        context.Save();
        context.ClipRect(new(0, 0, 4, 16));
        context.DrawImage(icon, new(0, 0, 16, 16));
        context.Restore();
        surface.Flush();

        context.ClipRoundRect(new(8, 24, 16, 16), 6);
        context.DrawImage(icon, new(8, 24, 16, 16));
        surface.Flush();
        Assert.Equal(Color.White, surface.GetPixel(8, 24));
        Assert.Equal(new Color(255, 0, 0), surface.GetPixel(11, 32));
        Assert.Equal(new Color(0, 0, 255), surface.GetPixel(19, 32));
    }

    [DesktopGlFact]
    public void PresentTargetsWindowEvenWhenSimulatorSurfaceIsBoundBeforeBeginFrame()
    {
        using var window = DesktopWindow.Create(new WindowOptions
        {
            Title = "Miko GL test",
            Size = new(128, 128),
            X11FirstFrameBackground = Color.White,
        });
        bool exposed = false;
        window.Exposed += () => exposed = true;
        window.Initialize();
        using var graphics = new GlWindowGraphics(window, new MikoEngineBuilder().Build().Graphics);
        graphics.Initialize();

        // Simulator initialization and device changes can leave the app FBO bound.
        using var app = graphics.Device.CreateSurface(128, 128)!;
        app.Context.FillRect(new(32, 32, 96, 96), Color.White);
        app.Flush();
        Assert.Equal(Color.White, app.GetPixel(64, 64));
        Assert.NotEqual(0, window.GLContext!.Framebuffer);

        var frame = graphics.BeginFrame(128, 128)!;
        frame.Context.Clear(Color.Black);
        frame.Flush();
        window.DoEvents();
        if (OperatingSystem.IsLinux()) Assert.False(exposed);
        graphics.Present();

        Assert.Equal(0, window.GLContext.Framebuffer);
        Assert.Equal(Color.White, app.GetPixel(64, 64));
        if (OperatingSystem.IsLinux())
            Assert.True(SpinWait.SpinUntil(() =>
            {
                window.DoEvents();
                return exposed;
            }, TimeSpan.FromSeconds(3)), "The first swap should map the X11 window.");
    }
}

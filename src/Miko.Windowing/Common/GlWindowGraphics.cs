using Miko.Graphics;

namespace Miko.Windowing.Common;

/// <summary>
/// OpenGL 呈现后端（Windows/Linux）。窗口的 GL 上下文由 <see cref="SilkWindowThreadRunner"/>
/// 转交给渲染线程；窗口帧缓冲的包装表面按尺寸/FBO 复用（见 <see cref="WindowRenderTarget"/>）。
/// </summary>
internal sealed class GlWindowGraphics(DesktopWindow window, IGraphicsFactory graphics) : SilkWindowGraphics
{
    private GlContext? _gl;
    private WindowRenderTarget? _renderTarget;

    public override string Description => $"OpenGL ({_gl?.Renderer})";

    public override void Initialize()
    {
        _gl = window.GLContext ?? throw new InvalidOperationException("Missing desktop OpenGL context.");

        try
        {
            Device = GlPresentation.Create(graphics, _gl.GetProcAddress);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException(
                $"{ex.Message} ({DescribeGl()}). Miko needs OpenGL 3.3 or later.", ex);
        }
        Device.ResourceCacheLimit = GraphicsDevice.DefaultResourceCacheLimit;
        _renderTarget = Device.CreateWindowRenderTarget();
    }

    private string DescribeGl()
    {
        string gl;
        try
        {
            gl = $"GL_VERSION={_gl?.Version}, GL_RENDERER={_gl?.Renderer}";
        }
        catch (Exception ex)
        {
            gl = $"GL strings unavailable: {ex.Message}";
        }
        return gl;
    }

    public override RenderSurface? BeginFrame(int width, int height)
    {
        if (_gl == null || _renderTarget == null) return null;

        // 窗口默认帧缓冲的绑定必须在任何离屏渲染之前读取：渲染离屏表面时后端会绑定离屏 FBO
        // 并保持绑定，之后再读就会把窗口内容画进用户看不到的离屏画布，窗口保持黑屏（ISSUE-067）。
        int fboId = _gl.Framebuffer;
        return _renderTarget.Acquire(width, height, (uint)fboId);
    }

    public override void Present()
    {
        Device.Flush();
        window.GLContext?.SwapBuffers();
    }

    public override void Resize(int width, int height)
        => _gl?.Viewport(new WindowPoint(width, height));

    public override void Dispose()
    {
        // 表面引用 GPU 设备，必须先于它释放。
        _renderTarget?.Dispose();
        _renderTarget = null;
        DisposeDevice();
        _gl = null;
    }
}

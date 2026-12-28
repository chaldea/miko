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

        // 桌面原生 GL 窗口的默认帧缓冲是 0。当前绑定可能是模拟器在初始化或切换设备时
        // 创建的离屏 FBO，不能把它当作窗口的呈现目标（ISSUE-067）。
        return _renderTarget.Acquire(width, height, framebuffer: 0);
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

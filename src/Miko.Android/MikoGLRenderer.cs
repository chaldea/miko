using Android.Opengl;
using System.Diagnostics;
using Miko.Diagnostics;
using Javax.Microedition.Khronos.Opengles;
using Miko.Graphics;
using EGLConfig = Javax.Microedition.Khronos.Egl.EGLConfig;

namespace Miko.Android;

/// <summary>
/// <see cref="MikoSurfaceView"/> 的 GL 渲染器：在 GL 线程上持有 <see cref="GraphicsDevice"/>，
/// 把窗口帧缓冲包装成 <see cref="RenderSurface"/> 交给视图绘制（ISSUE-162）。
///
/// <para>设备在首帧惰性创建。Skia 清屏后查询当前帧缓冲配置，托管后端直接覆盖完整的窗口颜色缓冲。
/// EGL 上下文丢失后（<see cref="OnSurfaceCreated"/> 再次被调用）放弃旧设备，在新上下文上重建。</para>
/// </summary>
internal sealed class MikoGLRenderer : Java.Lang.Object, GLSurfaceView.IRenderer
{
    private readonly Action<RenderSurface, GraphicsDevice> _paint;
    private readonly Action<GraphicsDevice?> _deviceChanged;
    private readonly int[] _queryBuffer = new int[3];
    private GraphicsDevice? _device;
    private WindowRenderTarget? _target;
    private int _width;
    private int _height;
    private bool _surfaceCreatedOnce;
    private int _probedFrames;

    /// <param name="paint">GL 线程：绘制一帧（表面归渲染器所有）。</param>
    /// <param name="deviceChanged">GL 线程：设备创建或因上下文丢失而作废时通知（作废时为 <c>null</c>）。</param>
    private readonly IGraphicsFactory _graphics;

    public MikoGLRenderer(IGraphicsFactory graphics, Action<RenderSurface, GraphicsDevice> paint, Action<GraphicsDevice?> deviceChanged)
    {
        _graphics = graphics;
        _paint = paint;
        _deviceChanged = deviceChanged;
    }

    public void OnSurfaceCreated(IGL10? gl, EGLConfig? config)
    {
        // 首次调用是 GL 线程启动；之后再被调用说明 EGL 上下文丢失后已重建，旧设备里的 GL 对象全部失效。
        if (_surfaceCreatedOnce && _device != null)
        {
            _target = null;
            _device.Abandon();
            _device = null;
            _deviceChanged(null);
        }
        _surfaceCreatedOnce = true;
    }

    public void OnSurfaceChanged(IGL10? gl, int width, int height)
    {
        GLES20.GlViewport(0, 0, width, height);
        _width = width;
        _height = height;
    }

    public void OnDrawFrame(IGL10? gl)
    {
        bool probe = FrameProfiler.IsEnabled;
        long start = probe ? Stopwatch.GetTimestamp() : 0;
        long cpu = probe ? global::Android.OS.Debug.ThreadCpuTimeNanos() : 0;
        var jit = probe ? System.Runtime.JitInfo.GetCompilationTime(currentThread: true) : default;
        var paused = probe ? GC.GetTotalPauseDuration() : default;
        if (_graphics is IGraphicsDeviceFactory) GLES20.GlClear(GLES20.GlColorBufferBit | GLES20.GlDepthBufferBit | GLES20.GlStencilBufferBit);

        if (_device == null)
        {
            _device = GlPresentation.Create(_graphics);
            _target = _device.CreateWindowRenderTarget();
            _deviceChanged(_device);
        }

        RenderSurface? surface;
        if (_device is GlPresentation)
            surface = _target!.Acquire(_width, _height, 0);
        else
        {
            GLES20.GlGetIntegerv(GLES20.GlFramebufferBinding, _queryBuffer, 0);
            GLES20.GlGetIntegerv(GLES20.GlStencilBits, _queryBuffer, 1);
            GLES20.GlGetIntegerv(GLES20.GlSamples, _queryBuffer, 2);
            surface = _target!.Acquire(_width, _height, (uint)_queryBuffer[0], _queryBuffer[2], _queryBuffer[1]);
        }
        if (surface == null) return;

        long acquired = probe ? Stopwatch.GetTimestamp() : 0;
        int save = surface.Context.Save();
        try
        {
            _paint(surface, _device);
        }
        finally
        {
            surface.Context.RestoreToCount(save);
        }

        long painted = probe ? Stopwatch.GetTimestamp() : 0;
        _device.Flush();
        if (probe)
        {
            // Includes initialization on the first draw. GLSurfaceView swaps after this callback.
            long end = Stopwatch.GetTimestamp();
            double cpuMs = (global::Android.OS.Debug.ThreadCpuTimeNanos() - cpu) / 1e6;
            double pauseMs = (GC.GetTotalPauseDuration() - paused).TotalMilliseconds;
            global::Android.Util.Log.Info("MikoFrameHost", FormattableString.Invariant(
                $"#{_probedFrames++} total={Stopwatch.GetElapsedTime(start, end).TotalMilliseconds:F3} acquire={Stopwatch.GetElapsedTime(start, acquired).TotalMilliseconds:F3} paint={Stopwatch.GetElapsedTime(acquired, painted).TotalMilliseconds:F3} flush={Stopwatch.GetElapsedTime(painted, end).TotalMilliseconds:F3} cpu={cpuMs:F3} gc={pauseMs:F3} jit={(System.Runtime.JitInfo.GetCompilationTime(currentThread: true) - jit).TotalMilliseconds:F3}"));
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _target?.Dispose();
            _target = null;
            _device?.Dispose();
            _device = null;
        }
        base.Dispose(disposing);
    }
}

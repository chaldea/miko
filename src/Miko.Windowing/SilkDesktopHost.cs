using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Miko.Common;
using Miko.Graphics;
using Miko.Hosting;
using Miko.Native;
using Miko.Platform;
using Miko.Windowing.Common;

namespace Miko.Windowing;

/// <summary>
/// 基于系统窗口 API 的桌面（Windows/Linux/macOS）宿主。
/// <para>
/// 线程模型：主线程只泵原生消息（<see cref="DesktopWindow.DoEvents"/>），把输入/缩放事件**入队**；
/// 一个专用**渲染线程**持有 GPU 上下文，每帧排空队列、转发输入给
/// <see cref="MikoInteractionController"/>，再渲染并呈现。
/// </para>
/// <para>
/// 呈现后端见 <see cref="SilkWindowGraphics"/>：Windows/Linux 为 OpenGL，macOS 为 Metal（ISSUE-147）。
/// 窗口尺寸与输入坐标都是窗口坐标；Retina 屏上表面是物理像素，绘制前按后端的缩放系数缩放画布。
/// </para>
/// <para>
/// 这样做的原因（见 ISSUE-059）：Windows 上拖动标题栏/缩放边框会进入模态 move/size 消息循环，
/// 阻塞主线程的 <c>DoEvents</c> 直到松手。若渲染也在主线程，
/// 拖动期间画面会冻结、动画与视频卡住。把渲染移到独立线程后，主线程被模态循环卡住时渲染照常进行。
/// </para>
/// <para>
/// 同步采用**消息队列**而非锁：DOM 与引擎只被渲染线程这一个线程触碰（输入经队列在渲染线程消费），
/// 从根上避免跨线程 DOM 竞争。
/// </para>
/// </summary>
public sealed class SilkDesktopHost
{
    private readonly MikoAppContext _context;
    private readonly MikoInteractionController _controller;
    private readonly ILogger _logger;

    private DesktopWindow? _window;
    private SilkWindowGraphics? _graphics;
    private GraphicsDevice? _device;
    private DesktopAccessibility? _accessibility;

    // 本帧画布缩放系数（窗口坐标 → 表面像素），由渲染线程在帧开始时从后端读取。
    private float _scale = 1f;
    private readonly Action<IDrawingContext> _paint;

    // 仅渲染线程读写（队列消费时更新），无需同步。
    private int _width;
    private int _height;

    // 主线程 → 渲染线程的输入/缩放消息队列。
    private readonly ConcurrentQueue<SilkInputMessage> _messages = new();

    // 渲染线程 → 主线程的“最新光标”反向通道（只关心最新值，故用单字段而非队列）。
    private volatile Cursor _pendingCursor;
    private Cursor _appliedCursor;

    // 首帧（以及初始化/图形重建后的帧）必须呈现一次，即使引擎报告无待办工作——
    // 否则窗口在后端缓冲尚未绘制过时一直保持空白（ISSUE-096 空闲跳过逻辑的兜底）。
    private volatile bool _needsPresent = true;

    // 渲染线程帧计时。
    private readonly Stopwatch _frameTimer = new();
    private float _lastFrameTime;

    // 按键重复（主线程按节拍入队 RepeatKey 消息；判定逻辑保持在窗口层）。
    private MikoKey? _heldKey;
    private bool _keyRepeatStarted;
    private readonly Stopwatch _keyHoldTimer = new();
    private const long KeyRepeatDelayMs = 500;
    private const long KeyRepeatIntervalMs = 33;

    private readonly SilkInputMethod _inputMethod;

    public SilkDesktopHost(MikoAppContext context, ILogger<SilkDesktopHost>? logger = null)
    {
        _context = context;
        _controller = context.Controller;
        _logger = logger ?? NullLogger<SilkDesktopHost>.Instance;
        _width = context.Options.Width;
        _height = context.Options.Height;
        _inputMethod = new SilkInputMethod();
        _inputMethod.SetLogicalViewport(_width, _height);
        _controller.AttachInputMethod(_inputMethod);

        _controller.CursorChanged += OnCursorChanged;
        _paint = PaintFrame;
    }

    public void Run()
    {
        var options = new WindowOptions
        {
            Title = _context.Options.Title,
            Size = new WindowPoint(_context.Options.Width, _context.Options.Height),
            X11FirstFrameBackground = Color.White,
            // macOS 的 Metal 后端需要不带 GL 上下文的窗口。
            API = SilkWindowGraphics.WindowApi,
        };

        _window = DesktopWindow.Create(options);
        _window.Load += OnLoad;
        _window.Resize += OnResize;
        _window.Exposed += () => _needsPresent = true;

        // 把窗口交给 Native 能力层。服务容器早在 MikoAppBuilder.Build() 时就构建好了，
        // 那时窗口还不存在，因此桌面 Native 服务只能在这里拿到宿主（延迟注入）。
        _context.Services.GetService<INativeHostContext>()?.Attach(_window);

        _logger.LogInformation("Starting Miko application: {Title}", _context.Options.Title);

        // 主线程 Initialize + 泵消息，渲染在独立线程。
        var runner = new SilkWindowThreadRunner(
            _window,
            InitGraphics,
            RenderIteration,
            ShutdownGraphics)
        {
            ThreadName = "miko-desktop-render",
            BeforeEvents = _inputMethod.ApplyPendingState,
            AfterEvents = _inputMethod.ApplyPendingState,
            MainThreadIteration = () =>
            {
                _accessibility?.Flush();
                PumpKeyRepeat();
                ApplyPendingCursor();
            },
        };
        try { runner.Run(); }
        finally
        {
            _accessibility?.Dispose();
            _window.Dispose();
        }
    }

    /// <summary>
    /// 主线程：创建呈现后端并订阅原生输入。GPU 上下文与引擎初始化不在这里——它们需要在
    /// 渲染线程进行（见 <see cref="InitGraphics"/>）。
    /// </summary>
    private void OnLoad()
    {
        // Metal 后端要在主线程把图层挂到窗口视图上，因此后端在这里创建。
        _graphics = SilkWindowGraphics.Create(_window!, _controller.Engine.Graphics);

        _inputMethod.SetWindowHandle(OperatingSystem.IsWindows() ? _window!.Handle : 0);
        _accessibility = DesktopAccessibility.Attach(_window!, _controller, _logger);
        _window!.Input += OnInput;
    }

    // ---------------------------------------------------------------------
    // 渲染线程
    // ---------------------------------------------------------------------

    private bool RenderIteration()
    {
        DrainMessages();
        // 帧转储未完成前强制出帧：ISSUE-096 的空闲跳过会让画面稳定后不再调用 RenderFrame，
        // 转储的帧计数就永远等不到（实测停在第 2 帧）。
        if (_dumpPath != null && !_dumpDone)
            _needsPresent = true;
        if (!_needsPresent && !_controller.HasPendingWork)
            return false;

        // 保留渲染或交换缓冲期间到达的 Expose 请求（例如 X11 首次映射窗口）。
        _needsPresent = false;
        if (RenderFrame())
            _graphics!.Present();
        return true;
    }

    private void ShutdownGraphics()
    {
        // 视频帧源持有本上下文上的 GPU 图像，须先于上下文释放。
        _controller.Engine.DisposeMediaSessions();
        _graphics?.Dispose();
        _device = null;
    }

    private void InitGraphics()
    {
        var graphics = _graphics!;
        graphics.Initialize();
        _device = graphics.Device;
        _logger.LogInformation("{Graphics} context initialized on render thread", graphics.Description);

        // 把 GPU 设备交给引擎，供视频帧源把解码 GPU 资源零拷贝包装为图像。
        _controller.Engine.GraphicsDevice = _device;

        _context.RegisterFonts();

        using var tempSurface = _controller.Engine.Graphics.CreateSurface(Math.Max(1, _width), Math.Max(1, _height));
        _controller.Initialize(tempSurface.Context, _width, _height);
        _controller.RunPostInitHooks();
        _frameTimer.Start();
    }

    /// <summary>渲染一帧到窗口表面。返回 false 表示本帧没有表面可画（未初始化/最小化），无需呈现。</summary>
    private bool RenderFrame()
    {
        if (_graphics == null || _device == null) return false;

        float currentTime = (float)_frameTimer.Elapsed.TotalSeconds;
        float deltaTime = currentTime - _lastFrameTime;
        _lastFrameTime = currentTime;

        // OpenGL 后端的窗口表面按 (尺寸, FBO) 复用，不每帧重建（ISSUE-143，见 WindowRenderTarget）；
        // Metal 后端每帧包装图层轮换出的可绘制纹理。
        var surface = _graphics.BeginFrame(_width, _height);
        // 最小化时窗口为 0×0，返回 null：跳过本帧，恢复后尺寸正常渲染随之恢复。
        if (surface == null) return false;

        _scale = _graphics.Scale;

        // RenderFrame 内部仍走 _sync（对桌面已不竞争，因为输入也在本线程消费），
        // 与移动端保持一致。
        _controller.RenderFrame(surface.Context, _width, _height, deltaTime, _paint);
        surface.Flush();

        MaybeDumpFrame(surface);
        return true;
    }

    private void PaintFrame(IDrawingContext canvas)
    {
        canvas.Clear(Color.White);
        // 引擎按窗口坐标绘制；Retina 屏上表面是物理像素。
        canvas.Save();
        canvas.Scale(_scale, _scale);
        _controller.Engine.Render(canvas);
        canvas.Restore();
    }

    /// <summary>
    /// 诊断用：把真实窗口帧缓冲的内容转储为 PNG，由环境变量
    /// <c>MIKO_DUMP_FRAME=&lt;路径&gt;</c> 门控（未设置时只是一次字段判断）。
    ///
    /// <para>存在的意义是排除外部截图工具的干扰：截图软件可能缩放、重编码或丢弃 alpha，
    /// 拿它判断渲染质量会把工具的产物误认为引擎缺陷。这里抓的是呈现到窗口的<b>同一张</b>
    /// 表面（按像素读回，复用的 GL 窗口表面也是最新一帧），因此能直接回答"引擎/宿主到底输出了什么"。</para>
    ///
    /// <para>只转储一帧（首帧之后自行关闭）：渲染循环每秒数十帧，逐帧写盘会拖垮它。
    /// 同时跳过前若干帧，等布局、字体与图片异步加载稳定后再抓。</para>
    /// </summary>
    private void MaybeDumpFrame(RenderSurface surface)
    {
        if (_dumpPath == null || _dumpDone) return;

        // 前几帧图片可能还没解码完成（异步加载），等画面稳定。
        if (++_dumpFrameCounter < DumpAfterFrames) return;

        _dumpDone = true;
        try
        {
            File.WriteAllBytes(_dumpPath, surface.EncodePng());
            _logger.LogInformation("Dumped frame to {Path} ({Width}x{Height})",
                _dumpPath, surface.Width, surface.Height);
        }
        catch (Exception ex)
        {
            // 诊断功能失败不应影响渲染。
            _logger.LogWarning(ex, "Failed to dump frame to {Path}", _dumpPath);
        }
    }

    private readonly string? _dumpPath = Environment.GetEnvironmentVariable("MIKO_DUMP_FRAME");
    private bool _dumpDone;
    private int _dumpFrameCounter;
    private const int DumpAfterFrames = 10;

    /// <summary>渲染线程：排空主线程投递的输入/缩放消息并转发给控制器。</summary>
    private void DrainMessages()
    {
        while (_messages.TryDequeue(out var msg))
        {
            switch (msg.Kind)
            {
                case SilkInputMessageKind.PointerDown:
                    _controller.OnPointerDown(msg.X, msg.Y, msg.Button);
                    break;
                case SilkInputMessageKind.PointerUp:
                    _controller.OnPointerUp(msg.X, msg.Y, msg.Button);
                    break;
                case SilkInputMessageKind.PointerMove:
                    _controller.OnPointerMove(msg.X, msg.Y);
                    break;
                case SilkInputMessageKind.Scroll:
                    _controller.OnScroll(msg.X, msg.Y, msg.DeltaX, msg.DeltaY);
                    break;
                case SilkInputMessageKind.KeyDown:
                    _controller.OnKeyDown(msg.Key, msg.Modifiers);
                    break;
                case SilkInputMessageKind.KeyUp:
                    _controller.OnKeyUp(msg.Key, msg.Modifiers);
                    break;
                case SilkInputMessageKind.RepeatKey:
                    _controller.RepeatKey(msg.Key);
                    break;
                case SilkInputMessageKind.TextInput:
                    _inputMethod.Commit(msg.Text!);
                    break;
                case SilkInputMessageKind.Resize:
                    ApplyResize((int)msg.X, (int)msg.Y);
                    break;
            }
        }
    }

    private void ApplyResize(int width, int height)
    {
        _width = width;
        _height = height;
        // 尺寸变化后帧缓冲内容失效，必须强制呈现一帧（ISSUE-096 空闲跳过逻辑的兜底）。
        _needsPresent = true;
        _graphics?.Resize(width, height);
        _controller.SetViewportSize(width, height);
        _logger.LogDebug("Viewport resized to {Width}x{Height}", width, height);
        ReportResizeMemory(width, height);
    }

    /// <summary>
    /// 诊断用：由 <c>MIKO_RESIZE_LOG=&lt;路径&gt;</c> 门控，记录每次缩放后 GPU 资源缓存
    /// 与进程内存的对应关系（ISSUE-143）。未设置时只是一次字段判断。
    ///
    /// <para>存在的意义：进程私有内存是个汇总数字，单看它无法区分「渲染后端按新尺寸缓存了资源」
    /// 与「某处每帧泄漏」。把渲染后端自己报告的缓存字节数与同一时刻的私有内存并排记录，
    /// 才能把增长归因到具体持有方。</para>
    /// </summary>
    private void ReportResizeMemory(int width, int height)
    {
        if (_resizeLogPath == null || _device == null) return;

        var usage = _device.ResourceUsage;
        var shared = GraphicsDevice.GetSharedCacheUsage();
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        try
        {
            File.AppendAllText(_resizeLogPath,
                $"{width}x{height},{usage.ResourceCount},{usage.ResourceBytes}," +
                $"{process.PrivateMemorySize64},{GC.GetTotalMemory(false)}," +
                $"{shared.RasterCacheBytes},{shared.FontCacheBytes}," +
                $"{shared.FontCacheCount}\n");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to append resize diagnostics to {Path}", _resizeLogPath);
        }
    }

    private readonly string? _resizeLogPath = Environment.GetEnvironmentVariable("MIKO_RESIZE_LOG");

    // ---------------------------------------------------------------------
    // 主线程：原生输入回调 → 入队
    // ---------------------------------------------------------------------

    private void OnResize(WindowPoint size)
    {
        _inputMethod.SetLogicalViewport(size.X, size.Y);
        _messages.Enqueue(SilkInputMessage.Resize(size.X, size.Y));
    }

    private void OnInput(SilkInputMessage message)
    {
        _messages.Enqueue(message);
        if (message.Kind == SilkInputMessageKind.KeyDown && MikoInteractionController.IsRepeatableKey(message.Key))
        {
            _heldKey = message.Key;
            _keyRepeatStarted = false;
            _keyHoldTimer.Restart();
        }
        else if (message.Kind == SilkInputMessageKind.KeyUp && message.Key == _heldKey)
        {
            _heldKey = null;
            _keyHoldTimer.Stop();
        }
    }

    /// <summary>主线程按节拍把 RepeatKey 入队（判定逻辑保持在窗口层）。</summary>
    private void PumpKeyRepeat()
    {
        if (_heldKey == null) return;

        var elapsed = _keyHoldTimer.ElapsedMilliseconds;
        if (!_keyRepeatStarted)
        {
            if (elapsed >= KeyRepeatDelayMs)
            {
                _keyRepeatStarted = true;
                _keyHoldTimer.Restart();
                _messages.Enqueue(SilkInputMessage.Keyboard(SilkInputMessageKind.RepeatKey, _heldKey.Value));
            }
        }
        else if (elapsed >= KeyRepeatIntervalMs)
        {
            _keyHoldTimer.Restart();
            _messages.Enqueue(SilkInputMessage.Keyboard(SilkInputMessageKind.RepeatKey, _heldKey.Value));
        }
    }

    // ---------------------------------------------------------------------
    // 光标（引擎→窗口，反向通道）
    // ---------------------------------------------------------------------

    /// <summary>渲染线程触发（命中测试在渲染帧内）：只记录最新光标，由主线程应用。</summary>
    private void OnCursorChanged(Cursor cursor) => _pendingCursor = cursor;

    private void ApplyPendingCursor()
    {
        var desired = _pendingCursor;
        if (desired == _appliedCursor) return;
        _window!.SetCursor(desired);
        _appliedCursor = desired;
    }
}

using System.Diagnostics;
using CoreGraphics;
using Foundation;
using Metal;
using MetalKit;
using Miko.Events;
using Miko.Graphics;
using Miko.Hosting;
using Miko.Platform;
using UIKit;

namespace Miko.iOS;

/// <summary>
/// 承载 Miko 渲染引擎的 iOS Metal 视图。负责：
/// 引擎初始化、按屏幕缩放系数缩放的渲染、动画/热重载帧推进，以及触摸输入转发。
/// </summary>
/// <remarks>
/// <para>基于 Metal（<see cref="MTKView"/> + 引擎的 Metal 后端，<see cref="GraphicsDevice.CreateMetal"/>）。此前的 OpenGL ES 宿主在 iOS
/// 模拟器里只能跑在软件渲染器（<c>Apple Software Renderer</c>）上，帧率只有 1–6 FPS；Metal 在模拟器里
/// 直接使用宿主 Mac 的 GPU，在真机上也是 Apple 唯一仍在维护的图形 API（ISSUE-147）。</para>
///
/// <para>没有继承 SkiaSharp 的 <c>SKMetalView</c>：它在模拟器上强制 4× MSAA、为渲染器用不到的深度/模板
/// 缓冲分配整屏纹理，而且不暴露命令队列——视频帧的原生纹理必须等本帧命令缓冲执行完才能释放
/// （见 <see cref="MetalFrameResources"/>）。因此 Metal 设备、命令队列与 <see cref="GraphicsDevice"/> 都由本类持有。</para>
///
/// <para>按需出帧：视图保持暂停，只在 <see cref="UIView.SetNeedsDisplay"/> 之后的显示周期绘制一次
/// （由 <see cref="MikoViewController"/> 的 CADisplayLink 与触摸事件请求），静止页面不占用 GPU。</para>
/// </remarks>
public partial class MikoMetalView : MTKView, IMTKViewDelegate, IUIKeyInput
{
    private readonly MikoAppContext _context;
    private readonly MikoInteractionController _controller;
    private readonly IMTLCommandQueue _queue;
    private readonly GraphicsDevice _gpu;
    private RenderSurface? _rasterSurface;
    private IMTLBuffer? _uploadBuffer;
    private volatile bool _uploadPending;
    private readonly Action<IDrawingContext> _paint;
    private readonly Stopwatch _frameTimer = new();
    private float _scale;
    private float _lastFrameTime;
    private bool _initialized;
    private readonly IosInputMethod _inputMethod;

    public MikoMetalView(MikoAppContext appContext, CGRect frame)
        : base(frame, MTLDevice.SystemDefault
            ?? throw new PlatformNotSupportedException("Metal is not available on this device."))
    {
        _context = appContext;
        _controller = appContext.Controller;
        IsAccessibilityElement = false;
        _controller.Engine.Accessibility.Invalidated += AccessibilityInvalidated;
        _inputMethod = new IosInputMethod(this, _controller);
        _controller.AttachInputMethod(_inputMethod);
        // Touch scrolling needs inertia; the default friction already matches UIScrollView's
        // normal deceleration rate. Only fill in the engine default so an app that registered
        // its own IScrollBehavior wins.
        // 惯性外再裹一层橡皮筋（ISSUE-135）：样式默认 overscroll-effect:none 时它是纯透传，
        // 作者写一行 Elastic 即可在真机拿到边界拉伸回弹。
        if (_controller.ScrollBehavior is DefaultScrollBehavior)
            _controller.SetScrollBehavior(new ElasticScrollBehavior(new InertialScrollBehavior()));

        var device = Device!;
        _queue = device.CreateCommandQueue()
            ?? throw new InvalidOperationException("Failed to create a Metal command queue.");
        _gpu = _controller.Engine.Graphics is IGraphicsDeviceFactory gpu
            ? gpu.CreateMetal(device.Handle, _queue.Handle)
            : _controller.Engine.Graphics is Miko.Graphics.Default.DefaultGraphicsFactory
                ? new MetalDevice(device.Handle, _queue.Handle)
                : GraphicsDevice.Software;
        _gpu.ResourceCacheLimit = GraphicsDevice.DefaultResourceCacheLimit;
        // 设备随视图存活、不会重建，交给引擎一次即可（供视频帧源零拷贝包装解码纹理）。
        _controller.Engine.GraphicsDevice = _gpu;

        // 渲染器直接画进可绘制纹理：单采样（抗锯齿由渲染器完成，模拟器与真机一致），不要深度/模板缓冲
        // （渲染器需要时自行分配）。FramebufferOnly=false 让它在需要读回目标的混合模式下仍可采样。
        ColorPixelFormat = MTLPixelFormat.BGRA8Unorm;
        DepthStencilPixelFormat = MTLPixelFormat.Invalid;
        SampleCount = 1;
        FramebufferOnly = false;
        // 可绘制纹理按 Bounds × ContentScaleFactor 分配，显式对齐屏幕物理像素。
        ContentScaleFactor = UIScreen.MainScreen.Scale;
        Paused = true;
        EnableSetNeedsDisplay = true;
        Delegate = this;
        MultipleTouchEnabled = false;
        _paint = PaintFrame;

        AttachEdgeBackGesture();
    }

    /// <summary>
    /// 安全区变化（刘海、Home 指示条、旋转）时回调。<see cref="UIView.SafeAreaInsets"/>
    /// 已是逻辑点，与渲染坐标一致，直接推给引擎作为安全区，使内容不被系统 UI 遮盖。
    /// </summary>
    public override void SafeAreaInsetsDidChange()
    {
        base.SafeAreaInsetsDidChange();
        var insets = SafeAreaInsets;
        _controller.SetSafeAreaInsets(
            (float)insets.Left, (float)insets.Top, (float)insets.Right, (float)insets.Bottom);
    }

    void IMTKViewDelegate.DrawableSizeWillChange(MTKView view, CGSize size)
    {
        // 视图暂停时尺寸变化（旋转、分屏）不会自动重绘，主动请求一帧，避免旧画面被拉伸停留。
        SetNeedsDisplay();
    }

    /// <summary>内存告警：清掉 GPU 资源缓存里未被引用的资源。在主线程调用（与绘制同一线程）。</summary>
    internal void TrimGpuResources() => _controller.TrimGpuResources(_gpu);

    void IMTKViewDelegate.Draw(MTKView view)
    {
        // 后台不得提交 GPU 命令（会被系统以 Insufficient Permission 中止）。进入后台的过渡期里
        // 旋转、安全区或尺寸变化仍可能请求一帧，直接跳过；应用切换器沿用最后呈现的画面。
        if (_controller.IsSuspended) return;

        // 可绘制纹理全部在 GPU 上排队时，CurrentDrawable 会等待其中一块空出来（GPU 背压）。
        var drawable = CurrentDrawable;
        var texture = drawable?.Texture;
        if (drawable == null || texture == null) return;

        int width = (int)texture.Width;
        int height = (int)texture.Height;
        if (width <= 0 || height <= 0) return;

        // CAMetalLayer 每帧轮换可绘制纹理，包装对象随帧新建、随帧释放。
        // Only the drawable rotates. Reuse the CPU surface across frames to avoid a full
        // screen allocation on each display link and preserve pixels outside dirty regions.
        if (_gpu == GraphicsDevice.Software && (_rasterSurface?.Width != width || _rasterSurface.Height != height))
        {
            _rasterSurface?.Dispose();
            _rasterSurface = _controller.Engine.Graphics.CreateSurface(width, height);
        }
        using var drawableSurface = _gpu == GraphicsDevice.Software ? null : _gpu.CreateMetalSurface(texture.Handle, width, height);
        var surface = drawableSurface ?? _rasterSurface;
        if (surface == null) return;

        RenderFrame(surface.Context, width, height);

        // 先提交本帧的绘制命令，再在同一队列上用一个命令缓冲呈现。
        _gpu.Flush();
        var commandBuffer = _queue.CommandBuffer();
        if (commandBuffer == null) return;
        using (commandBuffer)
        {
            if (drawableSurface == null) EncodeUpload(commandBuffer, surface, texture);
            // 本帧登记的视频纹理在呈现缓冲完成（即本帧绘制命令已执行完）后释放。
            var retained = MetalFrameResources.TakePending();
            if (retained != null)
            {
                commandBuffer.AddCompletedHandler(_ =>
                {
                    foreach (var resource in retained)
                        resource.Dispose();
                });
            }

            commandBuffer.PresentDrawable(drawable);
            commandBuffer.Commit();
        }
    }

    // Only the view thread acquires buffers. The completion handler signals when
    // Metal has finished reading the cached one. Never stall a frame waiting for it.
    private void EncodeUpload(IMTLCommandBuffer command, RenderSurface surface, IMTLTexture texture)
    {
        int stride = checked((surface.Width * 4 + 255) & ~255);
        nuint length = (nuint)checked(stride * surface.Height);
        bool cache = !_uploadPending;
        if (cache && _uploadBuffer != null && _uploadBuffer.Length != length)
        {
            _uploadBuffer.Dispose();
            _uploadBuffer = null;
        }
        var buffer = (cache ? _uploadBuffer : null) ??
            Device!.CreateBuffer(length, MTLResourceOptions.StorageModeShared) ??
            throw new OutOfMemoryException();
        if (cache) _uploadBuffer = buffer;
        try
        {
            surface.CopyBgra(buffer.Contents, stride);
            using var blit = command.BlitCommandEncoder ?? throw new InvalidOperationException("Metal blit unavailable.");
            blit.CopyFromBuffer(buffer, 0, (nuint)stride, length, new MTLSize(surface.Width, surface.Height, 1),
                texture, 0, 0, default);
            blit.EndEncoding();
            if (cache)
            {
                command.AddCompletedHandler(_ => _uploadPending = false);
                _uploadPending = true;
            }
        }
        finally
        {
            // The command buffer retains transient resources until GPU completion.
            if (!cache) buffer.Dispose();
        }
    }

    private void RenderFrame(IDrawingContext canvas, int pixelWidth, int pixelHeight)
    {
        // 可绘制纹理为物理像素，逻辑尺寸 = 物理像素 / 缩放系数。
        _scale = (float)ContentScaleFactor;
        float logicalWidth = pixelWidth / _scale;
        float logicalHeight = pixelHeight / _scale;

        if (!_initialized)
        {
            Graphics.Default.RasterFontManager.ResolvePingFang = static () =>
            {
                using var font = new CoreText.CTFont("PingFangSC-Regular", 16);
                using var descriptor = font.GetFontDescriptor();
                return descriptor?.GetAttributes()?.Url?.Path;
            };
            _context.RegisterFonts();
            // PaintFrame clears this drawable and paints at the display scale.
            _controller.InitializeForRenderFrame(canvas, logicalWidth, logicalHeight, _scale);
            _controller.RunPostInitHooks();
            _frameTimer.Start();
            _initialized = true;
        }

        float currentTime = (float)_frameTimer.Elapsed.TotalSeconds;
        float deltaTime = currentTime - _lastFrameTime;
        _lastFrameTime = currentTime;

        // RenderFrame holds the input/render lock so touch-driven DOM mutations can't race
        // the layout walk.
        _controller.RenderFrame(canvas, logicalWidth, logicalHeight, deltaTime, _paint);
    }

    private void PaintFrame(IDrawingContext canvas)
    {
        // 用根背景色填充整个 surface，使安全区内的系统栏带与内容背景一致（而非白边）。
        var rootBg = _controller.Engine.GetRootBackgroundColor();
        canvas.Clear(rootBg ?? Common.Color.White);
        canvas.Save();
        canvas.Scale(_scale, _scale);
        _controller.Engine.Render(canvas);
        canvas.Restore();
    }

    // UITouch.LocationInView 返回的是逻辑点（point），与渲染所用的逻辑坐标一致，无需再除以缩放系数。

    public override void TouchesBegan(NSSet touches, UIEvent? evt)
    {
        if (TryGetPoint(touches, out var x, out var y))
        {
            _controller.OnPointerDown(x, y, MouseButton.Left, PointerType.Touch);
            SetNeedsDisplay();
        }
    }

    public override void TouchesMoved(NSSet touches, UIEvent? evt)
    {
        if (TryGetPoint(touches, out var x, out var y))
        {
            _controller.OnPointerMove(x, y);
            if (_controller.HasPendingWork) SetNeedsDisplay();
        }
    }

    public override void TouchesEnded(NSSet touches, UIEvent? evt)
    {
        if (TryGetPoint(touches, out var x, out var y))
        {
            _controller.OnPointerUp(x, y, MouseButton.Left, PointerType.Touch);
            SetNeedsDisplay();
        }
    }

    public override void TouchesCancelled(NSSet touches, UIEvent? evt)
    {
        if (TryGetPoint(touches, out var x, out var y))
        {
            _controller.OnPointerCancel(x, y);
            SetNeedsDisplay();
        }
    }

    private bool TryGetPoint(NSSet touches, out float x, out float y)
    {
        x = 0;
        y = 0;
        if (touches.AnyObject is not UITouch touch) return false;
        var location = touch.LocationInView(this);
        x = (float)location.X;
        y = (float)location.Y;
        return true;
    }

    /// <summary>
    /// 左缘返回手势（ISSUE-138）。iOS 没有硬件返回键，系统惯例是从屏幕左缘向右滑。
    /// <para>
    /// 手势在抬手（<c>Ended</c>）时才分发一次返回，中途取消不算。识别成功后 UIKit 会取消视图上
    /// 的触摸（<c>TouchesCancelled</c> → 指针取消），因此从左缘起手的拖动不会同时被页面当作滚动——
    /// 无论这次返回最终有没有组件消费。iOS 没有可交还的"系统默认返回"，未消费时什么也不发生。
    /// </para>
    /// </summary>
    private void AttachEdgeBackGesture()
    {
        var recognizer = new UIScreenEdgePanGestureRecognizer
        {
            Edges = UIRectEdge.Left,
        };
        recognizer.AddTarget(() =>
        {
            if (recognizer.State != UIGestureRecognizerState.Ended) return;
            // 经控制器（持锁）分发：手势回调在主线程，与渲染互斥。
            if (_controller.OnBackButton()) SetNeedsDisplay();
        });
        AddGestureRecognizer(recognizer);
    }

    public override bool CanBecomeFirstResponder => true;

    public bool HasText => !string.IsNullOrEmpty(_inputMethod.Text);

    public void InsertText(string text)
    {
        // 组合中的 marked text 由这次提交取代（输入法选定候选后直接 InsertText 最终文字）。
        _markedText = string.Empty;
        _markedSelection = default;
        _inputMethod.Commit(text);
        SetNeedsDisplay();
    }

    public void DeleteBackward()
    {
        // The soft keyboard reports a tap, not a press and a release: send both.
        _controller.OnKeyDown(MikoKey.Backspace, MikoKeyModifiers.None);
        _controller.OnKeyUp(MikoKey.Backspace, MikoKeyModifiers.None);
        SetNeedsDisplay();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // 视频帧源持有本设备上的 GPU 图像，须先于设备释放（与桌面宿主关闭时的顺序一致）。
            _controller.Engine.Accessibility.Invalidated -= AccessibilityInvalidated;
            _controller.Engine.DisposeMediaSessions();
            _controller.Engine.GraphicsDevice = null;
            _rasterSurface?.Dispose();
            _uploadBuffer?.Dispose();
            _gpu.Dispose();
            _queue.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class IosInputMethod : InputMethodBase
    {
        private readonly MikoMetalView _view;
        private readonly MikoInteractionController _controller;
        private InputMethodState? _state;

        public IosInputMethod(MikoMetalView view, MikoInteractionController controller)
        {
            _view = view;
            _controller = controller;
        }

        public string Text => _state?.Text ?? string.Empty;
        public int CursorPosition => _state?.CursorPosition ?? 0;
        public int SelectionStart => _state?.SelectionStart ?? 0;
        public int SelectionEnd => _state?.SelectionEnd ?? 0;
        public bool SupportsSelection => _state?.SelectionAnchor.HasValue == true;
        public Common.RectF CursorRect => _state?.CursorRect ?? default;

        public override void SetState(InputMethodState? state)
        {
            _state = state;
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (state == null)
                    _view.ResignFirstResponder();
                else
                    _view.BecomeFirstResponder();
                _view.NotifyTextInputStateChanged();
            });
        }

        /// <summary>
        /// iOS 上"成为第一响应者"即等于唤起键盘。用户下拉收起键盘后会自动放弃第一响应者身份，
        /// 因此这里无条件重新申请即可再次弹出。
        /// </summary>
        public override void ShowKeyboard()
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (_state == null) return;
                _view.BecomeFirstResponder();
            });
        }

        public void Commit(string text) => EndComposition(string.IsNullOrEmpty(text) ? null : text);
        public void Begin() => StartComposition();
        public void Update(string text) => UpdateComposition(text);
        public void End(string? text = null) => EndComposition(text);
    }
}

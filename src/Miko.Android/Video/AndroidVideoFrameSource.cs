using System.Numerics;
using Android.Graphics;
using Android.Opengl;
using Android.Views;
using Miko.Graphics;
using Miko.Platform.Video;

namespace Miko.Android.Video;

/// <summary>
/// Android 帧源：把 <c>MediaCodec</c> 直出到 <c>SurfaceTexture</c> 的 OES 外部纹理
/// 包装为 <see cref="Image"/>。Skia 与内置渲染器均在 GPU 上直接采样解码器纹理。
///
/// <para>
/// 与其它平台不同，这里不继承 <see cref="VideoFrameSourceBase"/>：那套骨架面向
/// 「解码线程入队帧数据」的模型，而 Android 解码器直接写进
/// 纹理，本类只需在渲染线程把纹理内容刷新（<c>UpdateTexImage</c>）并复用同一个纹理 id。
/// </para>
///
/// <para>
/// 线程约束：<see cref="AcquireCurrentFrame"/> 在渲染线程调用，GL 纹理与
/// <c>SurfaceTexture</c> 都在此惰性创建 —— 它们必须属于渲染线程的 GL 上下文。
/// 解码线程只调用 <see cref="WaitForSurface"/> 与 <see cref="NotifyFrameAvailable"/>。
/// </para>
///
/// <para>已在 Android API 36 x86_64 模拟器验证播放及暂停定位预览。</para>
/// </summary>
internal sealed class AndroidVideoFrameSource : IVideoFrameSource, IDisposable
{
    /// <summary>
    /// <c>GL_TEXTURE_EXTERNAL_OES</c>。<see cref="GraphicsDevice.WrapGlTexture"/> 接受任意 GL 纹理目标，
    /// 因此可以直接用外部纹理目标 —— 这是本路径可行的关键。
    /// </summary>
    private const uint GlTextureExternalOes = 0x8D65;

    /// <summary><c>GL_RGBA8</c>：外部纹理采样后即为 RGB，按 RGBA8 声明格式。</summary>
    private const uint GlRgba8 = 0x8058;

    private readonly object _lock = new();
    private readonly ManualResetEventSlim _surfaceReady = new(false);

    private SurfaceTexture? _surfaceTexture;
    private Surface? _surface;
    private int _textureId;
    private readonly float[] _transformMatrix = new float[16];

    private Image? _currentImage;
    private bool _hasPendingFrame;
    private int _frameWidth;
    private int _frameHeight;
    private bool _disposed;

    internal event Action? FrameAvailable;

    /// <summary>
    /// 解码线程等待渲染线程创建好输出 Surface。<c>MediaCodec.Configure</c> 需要它，
    /// 而它只能在持有 GL 上下文的渲染线程创建，故用事件同步。
    /// </summary>
    internal Surface? WaitForSurface(TimeSpan timeout)
    {
        // 渲染线程尚未走到 AcquireCurrentFrame 时，这里会阻塞等待其创建纹理。
        if (!_surfaceReady.Wait(timeout))
            return null;

        lock (_lock)
        {
            // 等待期间可能已调用 Dispose（事件被 Set 以解除阻塞），此时返回 null。
            return _disposed ? null : _surface;
        }
    }

    /// <summary>解码线程通知有新帧已写入 Surface，渲染线程下次取帧时刷新纹理。</summary>
    internal void NotifyFrameAvailable(TimeSpan pts, int width, int height)
    {
        lock (_lock)
        {
            if (_disposed) return;
            _hasPendingFrame = true;
            _frameWidth = width;
            _frameHeight = height;
        }
    }

    /// <inheritdoc />
    public Image? AcquireCurrentFrame(GraphicsDevice device)
    {
        // 无 GL 上下文时外部纹理无从采样（Android 宿主始终有 GL 上下文，此为防御）。
        if (device.Backend != GraphicsBackend.OpenGl) return null;

        lock (_lock)
        {
            if (_disposed) return null;

            EnsureSurfaceCreated();

            if (!_hasPendingFrame)
                return _currentImage;

            _hasPendingFrame = false;

            (device as GlPresentation)?.BeforeExternalUpdate();
            // 把最新一帧刷进 OES 纹理。必须在渲染线程、GL 上下文内调用。
            _surfaceTexture?.UpdateTexImage();

            if (_surfaceTexture == null || _frameWidth <= 0 || _frameHeight <= 0)
                return _currentImage;

            Image? image;
            if (device is GlPresentation presenter)
            {
                _surfaceTexture.GetTransformMatrix(_transformMatrix);
                var m = _transformMatrix;
                image = presenter.WrapSurfaceTexture((uint)_textureId, _frameWidth, _frameHeight,
                    new Matrix3x2(m[0], m[1], m[4], m[5], m[12], m[13]));
            }
            else
            {
                // Skia caches image contents, so re-wrap even though the texture id is stable.
                image = device.WrapGlTexture(GlTextureExternalOes, (uint)_textureId, GlRgba8,
                    _frameWidth, _frameHeight, ImagePixelFormat.Rgbx8888);
            }

            if (image != null)
            {
                _currentImage?.Dispose();
                _currentImage = image;
            }

            return _currentImage;
        }
    }

    /// <inheritdoc />
    public void ReleaseCurrentFrame()
    {
        // 纹理由 SurfaceTexture 拥有，帧内容持有到下次 UpdateTexImage 为止，无需逐帧释放。
    }

    /// <summary>
    /// 惰性创建 OES 纹理与 <c>SurfaceTexture</c>。只在渲染线程调用（GL 上下文所属线程）。
    /// </summary>
    private void EnsureSurfaceCreated()
    {
        if (_surfaceTexture != null) return;

        var textureIds = new int[1];
        GLES20.GlGenTextures(1, textureIds, 0);
        _textureId = textureIds[0];
        if (_textureId == 0) return;

        GLES20.GlBindTexture(GLES11Ext.GlTextureExternalOes, _textureId);
        // 外部纹理不支持 mipmap，且必须 CLAMP_TO_EDGE，否则采样出错。
        GLES20.GlTexParameteri(GLES11Ext.GlTextureExternalOes, GLES20.GlTextureMinFilter, GLES20.GlLinear);
        GLES20.GlTexParameteri(GLES11Ext.GlTextureExternalOes, GLES20.GlTextureMagFilter, GLES20.GlLinear);
        GLES20.GlTexParameteri(GLES11Ext.GlTextureExternalOes, GLES20.GlTextureWrapS, GLES20.GlClampToEdge);
        GLES20.GlTexParameteri(GLES11Ext.GlTextureExternalOes, GLES20.GlTextureWrapT, GLES20.GlClampToEdge);

        _surfaceTexture = new SurfaceTexture(_textureId);
        _surfaceTexture.FrameAvailable += (_, _) => FrameAvailable?.Invoke();
        _surface = new Surface(_surfaceTexture);

        // 通知等待中的解码线程：Surface 已可用于 MediaCodec.Configure。
        _surfaceReady.Set();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            FrameAvailable = null;

            _currentImage?.Dispose();
            _currentImage = null;

            _surface?.Release();
            _surface = null;

            _surfaceTexture?.Release();
            _surfaceTexture = null;

            if (_textureId != 0)
            {
                // 删除纹理必须在拥有 GL 上下文的线程。正常回收路径（引擎 SyncVideoSessions）
                // 发生在 OnPaintSurface 驱动的渲染线程上，故此处通常成立；但若从其它线程
                // 释放（宿主关闭顺序等），GL 调用会静默失败或抛出 —— 捕获后交由上下文销毁
                // 时统一回收，避免 Dispose 抛异常掩盖真正的关闭错误。
                try
                {
                    GLES20.GlDeleteTextures(1, new[] { _textureId }, 0);
                }
                catch (Exception)
                {
                    // 上下文已失效或不在 GL 线程：纹理随上下文销毁一并释放。
                }

                _textureId = 0;
            }
        }

        // 释放可能仍在等待 Surface 的解码线程，使其以超时收尾而不是永久阻塞。
        _surfaceReady.Set();
        _surfaceReady.Dispose();
    }
}

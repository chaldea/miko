using Miko.Graphics;
using Miko.Common;
using Miko.Core;
using Miko.Core.DomElements;
using Miko.Hosting;
using Miko.Layout;
using Miko.Platform.Video;
using Miko.Routing;
using Miko.Styling;
using Miko.Styling.Selectors;
using Shouldly;
using SkiaSharp;

namespace Miko.Tests.Core;

/// <summary>
/// 视频会话生命周期：用 fake 后端验证引擎在渲染时创建会话、写入内禀尺寸、
/// 处理跨线程失效，并在元素离开树时回收会话——不依赖真实 FFmpeg。
/// </summary>
public class VideoSessionLifecycleTests : IDisposable
{
    private readonly SKBitmap _bitmap = new(800, 600);
    private readonly SKCanvas _canvas;

    public VideoSessionLifecycleTests() => _canvas = new SKCanvas(_bitmap);

    public void Dispose()
    {
        _canvas.Dispose();
        _bitmap.Dispose();
    }

    private static List<StyleSheet> VideoSheet() => new()
    {
        new StyleSheet
        {
            Rules = new List<StyleRule>
            {
                new() { Selector = new TagSelector("div"), Style = new Style { Display = Display.Block } },
                new() { Selector = new TagSelector("video"), Style = new Style { Display = Display.Block } },
            }
        }
    };

    [Fact]
    public void Initialize_WithVideoElement_CreatesSession()
    {
        var backend = new FakeVideoBackend();
        var engine = new MikoEngineBuilder().Build();
        engine.VideoBackend = backend;
        var video = new VideoElement { Source = "movie.mp4" };
        var root = new DivElement { Children = { video } };

        engine.Initialize(root, VideoSheet(), _canvas, 800, 600);

        backend.CreatedSessions.Count.ShouldBe(1);
        backend.CreatedSessions[0].SourceUri.ShouldBe("movie.mp4");
        video.Session.ShouldNotBeNull();
    }

    [Fact]
    public void VideoWithoutSource_DoesNotCreateSession()
    {
        var backend = new FakeVideoBackend();
        var engine = new MikoEngineBuilder().Build();
        engine.VideoBackend = backend;
        var root = new DivElement { Children = { new VideoElement() } };

        engine.Initialize(root, VideoSheet(), _canvas, 800, 600);

        backend.CreatedSessions.ShouldBeEmpty();
    }

    [Fact]
    public void LoadedEvent_WritesIntrinsicSize_AndRelayoutUsesIt()
    {
        var backend = new FakeVideoBackend();
        var engine = new MikoEngineBuilder().Build();
        engine.VideoBackend = backend;
        var video = new VideoElement { Source = "movie.mp4" };
        var root = new DivElement { Children = { video } };

        engine.Initialize(root, VideoSheet(), _canvas, 800, 600);

        // 首帧前回退到默认 300×150
        engine.GetCurrentLayout().ShouldNotBeNull();
        FindBox(engine.GetCurrentLayout()!, video)!.BoxModel.Content.Width.ShouldBe(300);

        // 后端报告媒体尺寸（模拟解码线程事件）
        backend.CreatedSessions[0].RaiseLoaded(1280, 720, TimeSpan.FromSeconds(10));

        // 跨线程失效在下一次 Render 时排空并重排
        engine.Render(_canvas);

        video.IntrinsicWidth.ShouldBe(1280);
        video.IntrinsicHeight.ShouldBe(720);
        FindBox(engine.GetCurrentLayout()!, video)!.BoxModel.Content.Width.ShouldBe(1280);
    }

    [Fact]
    public void VideoRemovedFromTree_DisposesSession()
    {
        var backend = new FakeVideoBackend();
        var engine = new MikoEngineBuilder().Build();
        engine.VideoBackend = backend;
        var video = new VideoElement { Source = "movie.mp4" };
        var root = new DivElement { Children = { video } };

        engine.Initialize(root, VideoSheet(), _canvas, 800, 600);
        var session = backend.CreatedSessions[0];
        session.Disposed.ShouldBeFalse();

        // 移除 video 后重新渲染：会话应被回收
        root.Children.Clear();
        engine.Render(_canvas);

        session.Disposed.ShouldBeTrue();
        video.Session.ShouldBeNull();
    }

    [Fact]
    public void DisposeVideoSessions_DisposesAll()
    {
        var backend = new FakeVideoBackend();
        var engine = new MikoEngineBuilder().Build();
        engine.VideoBackend = backend;
        var root = new DivElement
        {
            Children =
            {
                new VideoElement { Source = "a.mp4" },
                new VideoElement { Source = "b.mp4" },
            }
        };

        engine.Initialize(root, VideoSheet(), _canvas, 800, 600);
        backend.CreatedSessions.Count.ShouldBe(2);

        engine.DisposeVideoSessions();

        backend.CreatedSessions.ShouldAllBe(s => s.Disposed);
    }

    [Fact]
    public void PostInvalidate_IsThreadSafeEntryPoint()
    {
        var engine = new MikoEngineBuilder().Build();
        var root = new DivElement();
        engine.Initialize(root, VideoSheet(), _canvas, 800, 600);

        engine.HasPendingInvalidations.ShouldBeFalse();
        engine.PostInvalidate(root);
        engine.HasPendingInvalidations.ShouldBeTrue();
        engine.Dispatcher.HasPendingActions.ShouldBeTrue("an on-demand host must be woken by async resource completion");

        // Render 排空待处理失效
        engine.Render(_canvas);
        engine.HasPendingInvalidations.ShouldBeFalse();
    }

    private static LayoutBox? FindBox(LayoutBox box, Element element)
    {
        if (box.Element == element) return box;
        foreach (var child in box.Children)
        {
            var found = FindBox(child, element);
            if (found != null) return found;
        }
        return null;
    }

    [Fact]
    public void Should_render_only_the_selected_video_region_and_preserve_frame_ownership()
    {
        var backend = new FakeVideoBackend();
        var engine = new MikoEngineBuilder().Build();
        engine.VideoBackend = backend;
        var video = new VideoElement { Source = "panorama.mp4", Style = new Style { Width = Length.Px(200), Height = Length.Px(100) } };
        var root = new DivElement { Children = { video } };
        engine.Initialize(root, VideoSheet(), _canvas, 800, 600);
        byte[] pixels = new byte[8 * 4 * 4];
        for (int y = 0; y < 4; y++) for (int x = 0; x < 8; x++)
        {
            int i = (y * 8 + x) * 4;
            pixels[i + (x < 4 ? 0 : 2)] = 255; pixels[i + 3] = 255;
        }
        using var image = engine.Graphics.CreateImage(8, 4, ImagePixelFormat.Rgba8888, pixels)!;
        var frames = (FakeFrameSource)backend.CreatedSessions[0].FrameSource;
        frames.Image = image;
        video.SourceRegion = new RectF(0, 0, .5f, 1);
        engine.RequestRepaint(); engine.Render(_canvas);
        _bitmap.GetPixel(100, 50).ShouldBe(SKColors.Red);
        _bitmap.GetPixel(10, 50).ShouldBe(SKColors.Black); // square crop is letterboxed in a 2:1 box
        int released = frames.ReleaseCount;
        video.SourceRegion = new RectF(.5f, 0, .5f, 1);
        engine.RequestRepaint(); engine.Render(_canvas);
        _bitmap.GetPixel(100, 50).ShouldBe(SKColors.Blue);
        frames.ReleaseCount.ShouldBeGreaterThan(released);
        image.Width.ShouldBe(8);
        engine.DisposeVideoSessions();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Should_orient_video_frames_before_applying_source_crop(bool flipVertically)
    {
        var backend = new FakeVideoBackend();
        var engine = new MikoEngineBuilder().Build();
        engine.VideoBackend = backend;
        var video = new VideoElement { Source = "oriented.mp4", Style = new Style { Width = Length.Px(100), Height = Length.Px(100) } };
        engine.Initialize(new DivElement { Children = { video } }, VideoSheet(), _canvas, 800, 600);
        byte[] pixels = new byte[8 * 8 * 4];
        for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
        {
            int i = (y * 8 + x) * 4;
            pixels[i + (y < 4 ? 0 : 2)] = 255;
            pixels[i + 3] = 255;
        }
        using var image = engine.Graphics.CreateImage(8, 8, ImagePixelFormat.Rgba8888, pixels)!;
        var frames = (FakeFrameSource)backend.CreatedSessions[0].FrameSource;
        frames.Image = image;
        frames.FlipVertically = flipVertically;
        engine.RequestRepaint(); engine.Render(_canvas);
        _bitmap.GetPixel(50, 10).ShouldBe(flipVertically ? SKColors.Blue : SKColors.Red);
        _bitmap.GetPixel(50, 90).ShouldBe(flipVertically ? SKColors.Red : SKColors.Blue);
        video.SourceRegion = new RectF(0, 0, 1, .5f);
        engine.RequestRepaint(); engine.Render(_canvas);
        _bitmap.GetPixel(50, 50).ShouldBe(flipVertically ? SKColors.Blue : SKColors.Red);
        image.Width.ShouldBe(8);
        engine.DisposeVideoSessions();
    }

    private sealed class BackFade(bool slide) : NavigationTransition
    {
        public override float Duration => 1;
        public override Miko.Animation.TimingFunction TimingFunction => Miko.Animation.TimingFunction.Linear;
        public override void Apply(NavigationTransitionContext context, float progress)
        {
            context.EnteringBelow = true;
            context.LeavingOpacity = 1 - progress;
            context.LeavingOffsetX = slide ? 40 * progress : 0;
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void BackFade_ShouldReuseOnlyTheLastMatchingVideoPage(bool slide, bool changeSurface)
    {
        using var first = GraphicsDevice.Software.CreateSurface(80, 80)!;
        using var other = GraphicsDevice.Software.CreateSurface(80, 80)!;
        var engine = new MikoEngineBuilder().Build();
        var backend = new FakeVideoBackend();
        engine.VideoBackend = backend;
        var video = new VideoElement { Source = "movie.mp4", Style = new Style { Width = Length.Px(40), Height = Length.Px(40) } };
        engine.Initialize(new DivElement { Children = { video } }, VideoSheet(), first.Context, 40, 40);
        var session = backend.CreatedSessions.Single();
        var source = (FakeFrameSource)session.FrameSource;
        using var red = GraphicsDevice.Software.CreateImage(1, 1, ImagePixelFormat.Rgbx8888, [255, 0, 0, 0])!;
        source.Image = red;
        void Paint(RenderSurface target)
        {
            target.Context.Clear(Color.White);
            target.Context.Save();
            target.Context.Scale(2, 2);
            engine.Render(target.Context);
            target.Context.Restore();
        }
        Paint(first);
        int released = source.ReleaseCount;
        released.ShouldBeGreaterThan(0);
        var surface = changeSurface ? other : first;
        var home = new DivElement { Style = new Style { Width = Length.Px(40), Height = Length.Px(40), BackgroundColor = new Color(0, 0, 255) } };
        engine.Initialize(home, VideoSheet(), surface.Context, 40, 40,
            new NavigationTransitionInfo(new BackFade(slide), NavigationDirection.Back, "/video", "/"), paint: false);
        engine.AdvanceNavigationTransition(.5f);
        Paint(surface);
        source.ReleaseCount.ShouldBe(released + (slide || changeSurface ? 1 : 0));
        surface.GetPixel(60, 40).ShouldBe(new Color(127, 0, 128));
        if (slide) surface.GetPixel(10, 40).ShouldBe(new Color(0, 0, 255));
        session.Disposed.ShouldBeFalse();
        engine.AdvanceNavigationTransition(.5f);
        session.Disposed.ShouldBeTrue();
        Paint(surface);
        surface.GetPixel(60, 40).ShouldBe(new Color(0, 0, 255));
    }

    // ---- fakes -------------------------------------------------------------

    private sealed class FakeVideoBackend : IVideoBackend
    {
        public List<FakeVideoSession> CreatedSessions { get; } = new();

        public VideoBackendCapabilities Capabilities { get; } =
            new(HardwareDecode: false, Hdr: false, SupportedMimeTypes: new[] { "video/mp4" });

        public IVideoSession CreateSession(VideoSourceDescriptor source, VideoSessionOptions options)
        {
            var session = new FakeVideoSession(source.Uri);
            CreatedSessions.Add(session);
            return session;
        }
    }

    private sealed class FakeVideoSession : IVideoSession
    {
        public string SourceUri { get; }
        public bool Disposed { get; private set; }

        public FakeVideoSession(string uri) => SourceUri = uri;

        public void RaiseLoaded(int w, int h, TimeSpan duration)
            => Event?.Invoke(new VideoSessionEvent.Loaded(w, h, duration));

        public IVideoFrameSource FrameSource { get; } = new FakeFrameSource();
        public VideoSessionState State => VideoSessionState.Ready;
        public TimeSpan Duration => TimeSpan.Zero;
        public TimeSpan Position => TimeSpan.Zero;
        public int VideoWidth => 0;
        public int VideoHeight => 0;
        public event Action<VideoSessionEvent>? Event;

        public void Play() { }
        public void Pause() { }
        public void Seek(TimeSpan position) { }
        public void SetVolume(float volume) { }
        public void SetMuted(bool muted) { }
        public void SetPlaybackRate(float rate) { }
        public void SetLoop(bool loop) { }
        public void Dispose() => Disposed = true;
    }

    private sealed class FakeFrameSource : IVideoFrameSource
    {
        public bool FlipVertically { get; set; }
        public Image? Image { get; set; }
        public int ReleaseCount { get; private set; }
        public Image? AcquireCurrentFrame(GraphicsDevice device) => Image;
        public void ReleaseCurrentFrame() { ReleaseCount++; }
    }
}

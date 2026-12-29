using Microsoft.Extensions.DependencyInjection;
using Miko.Hosting;
using Miko.Graphics;
using System.Numerics;
using Miko.Platform.Video;
using Shouldly;

namespace Miko.HarmonyOS.Tests;

public sealed class HarmonyOSVideoBackendTests
{
    [Fact]
    public void WrappingDecoderTextureShouldOnlyBorrowItsHandleAndPreserveTheProducerTransform()
    {
        using var app = MikoAppBuilder.CreateDefault().Build();
        using var presenter = new GlPresentation(app.Engine.Graphics,
            name => throw new InvalidOperationException($"Unexpected GL call while wrapping: {name}"));
        using var target = presenter.CreateWindowRenderTarget();
        target.Acquire(16, 16, 0).ShouldNotBeNull();
        var transform = new Matrix3x2(.75f, 0, 0, -.5f, .125f, .875f);
        using var first = presenter.WrapSurfaceTexture(7, 320, 180, transform);
        long start = GC.GetAllocatedBytesForCurrentThread();
        using var image = presenter.WrapSurfaceTexture(13, 3840, 2160, transform);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        bytes.ShouldBeLessThan(4096L);
        var frame = image.ShouldBeOfType<GlTarget.ExternalImage>();
        frame.Id.ShouldBe(13u);
        frame.Width.ShouldBe(3840);
        frame.Height.ShouldBe(2160);
        Vector2.Transform(Vector2.Zero, frame.Uv).ShouldBe(new Vector2(.125f, .375f));
        Vector2.Transform(Vector2.One, frame.Uv).ShouldBe(new Vector2(.875f, .875f));
        presenter.WrapSurfaceTexture(0, 8, 8, transform).ShouldBeNull();

        // NativeImage supplies the complete producer matrix as a 4x4 transform.
        using var native = presenter.WrapNativeImage(14, 320, 180, new Matrix4x4(transform));
        var uv = native.ShouldBeOfType<GlTarget.ExternalImage>().Uv;
        Vector2.Transform(Vector2.Zero, uv).ShouldBe(new Vector2(.125f, .375f));
        Vector2.Transform(Vector2.One, uv).ShouldBe(new Vector2(.875f, .875f));
    }

    [Fact]
    public void Should_Register_System_Backend_With_Local_And_Network_Media_Capabilities()
    {
        using var app = MikoAppBuilder.CreateDefault()
            .UseHarmonyOSVideo()
            .Build();

        var backend = app.Services.GetRequiredService<IVideoBackend>();
        backend.ShouldBeOfType<HarmonyOSVideoBackend>();
        backend.Capabilities.HardwareDecode.ShouldBeTrue();
        backend.Capabilities.SupportedMimeTypes.ShouldContain("video/mp4");
        backend.Capabilities.SupportedMimeTypes.ShouldContain("application/vnd.apple.mpegurl");
    }

    [Fact]
    public void Should_Use_Framework_Playback_Rate_Policy()
        => OpenHarmony.Media.PlaybackRate.GetSupportedRate(1.2f).ShouldBe(1.25f);
}

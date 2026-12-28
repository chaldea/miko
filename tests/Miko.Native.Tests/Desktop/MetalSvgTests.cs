using Miko.Graphics;
using Miko.Platform.Resources;
using Miko.Windowing.MacOS;
using static Miko.Windowing.MacOS.ObjC;

namespace Miko.Native.Tests.Desktop;

public class MetalSvgTests
{
    private sealed class MetalFactAttribute : FactAttribute
    {
        public MetalFactAttribute()
        {
            if (!OperatingSystem.IsMacOS() || !MetalWindowGraphics.IsSupported)
                Skip = "Requires a macOS Metal device.";
        }
    }

    [MetalFact]
    public async Task SvgMetalReadbackMatchesSoftware()
    {
        var thumbnail = await new ResourceManager().LoadAsync(Path.Combine(AppContext.BaseDirectory, "thumbnail.svg"));
        Assert.NotNull(thumbnail);
        Assert.True(thumbnail.IsVector);
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();

        var pool = AutoreleasePoolPush();
        nint device = 0, queue = 0;
        try
        {
            device = MetalInterop.CreateSystemDefaultDevice();
            queue = SendPtr(device, GetSelector("newCommandQueue"));
            Assert.NotEqual(0, queue);
            using GraphicsDevice metal = new MetalDevice(device, queue);
            Assert.Equal(GraphicsBackend.Metal, metal.Backend);
            foreach (int size in new[] { 48, 56, 126, 144, 147, 168 })
                Compare(metal, size, size, (_, c) => c.DrawImage(thumbnail, new(0, 0, size, size)));

            // The simulator composites the device snapshot into a smaller window.
            foreach (var (size, pixels) in new[] { (48, 144), (56, 168), (48, 126), (56, 147) })
            {
                Compare(metal, size, size, (device, c) =>
                {
                    using var app = device.CreateSurface(pixels, pixels)!;
                    app.Context.DrawImage(thumbnail, new(0, 0, pixels, pixels));
                    using var snapshot = app.Snapshot();
                    c.DrawImage(snapshot, new(0, 0, size, size), ImageSampling.Cubic);
                });
            }

            Compare(metal, 64, 8, (_, c) =>
            {
                using var slope = c.Graphics.DecodeImage(
                    """<svg viewBox="0 0 64 8"><path d="M0 2L64 3V8H0Z"/></svg>"""u8);
                Assert.NotNull(slope);
                c.DrawImage(slope, new(0, 0, 64, 8));
            });
            Compare(metal, 512, 512, (_, c) =>
            {
                using var circle = c.Graphics.DecodeImage(
                    """<svg viewBox="0 0 16 16"><circle cx="8" cy="8" r="6"/></svg>"""u8);
                Assert.NotNull(circle);
                c.Scale(2, 2);
                c.DrawImage(circle, new(0, 0, 256, 256));
            });
        }
        finally
        {
            if (queue != 0) CFRelease(queue);
            if (device != 0) CFRelease(device);
            AutoreleasePoolPop(pool);
        }
    }

    private static void Compare(GraphicsDevice metal, int width, int height, Action<GraphicsDevice, IDrawingContext> draw)
    {
        byte[] Render(GraphicsDevice device)
        {
            using var surface = device.CreateSurface(width, height)!;
            surface.Context.Clear(Miko.Common.Color.Transparent);
            draw(device, surface.Context);
            surface.Flush();
            var pixels = new byte[width * height * 4];
            surface.ReadRgba8888(pixels);
            return pixels;
        }

        var cpu = Render(GraphicsDevice.Software);
        var gpu = Render(metal);
        // BGRA8 blending may round a colour channel one unit differently.
        for (int i = 0; i < cpu.Length; i++)
            if (Math.Abs(cpu[i] - gpu[i]) > (i % 4 == 3 ? 0 : 1))
                Assert.Fail($"{width}x{height} pixel ({i / 4 % width},{i / 4 / width}) channel {i % 4}: CPU {cpu[i]}, Metal {gpu[i]}");
    }
}

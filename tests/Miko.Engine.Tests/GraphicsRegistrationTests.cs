using Miko.Graphics.Default;
using Microsoft.Extensions.DependencyInjection;
using Miko.Common;
using Miko.Core;
using Miko.Core.DomElements;
using Miko.Graphics;
using Miko.Hosting;
using Xunit;

namespace Miko.Engine.Tests;

public class GraphicsRegistrationTests
{
    [Fact]
    public void DifferentBackendsRenderInIndependentContainers()
    {
        using var managed = new ServiceCollection().AddMikoEngine().AddDefaultGraphics().BuildServiceProvider();
        using var skia = new ServiceCollection().AddMikoEngine().AddSkiaGraphics().AddMikoEngine().BuildServiceProvider();
        using var early = new ServiceCollection().AddSkiaGraphics().AddMikoEngine().BuildServiceProvider();
        Assert.Equal(typeof(MikoEngine).Assembly, Render(managed));
        Assert.Equal("Miko.Graphics.Skia", Render(skia).GetName().Name);
        Assert.Equal(Render(skia), Render(early));
        Assert.Equal(typeof(MikoEngine).Assembly, Render(managed));
    }

    private static System.Reflection.Assembly Render(ServiceProvider provider)
    {
        var engine = provider.GetRequiredService<MikoEngine>();
        Assert.Same(Assert.Single(provider.GetServices<IGraphicsFactory>()), engine.Graphics);
        using var surface = engine.Graphics.CreateSurface(40, 40);
        Assert.Same(engine.Graphics, surface.Context.Graphics);
        engine.Initialize(new DivElement { Style = new() { BackgroundColor = Color.White, Width = Length.Px(40), Height = Length.Px(40) } },
            [], surface.Context, 40, 40);
        surface.Flush();
        Assert.Equal(Color.White, surface.GetPixel(10, 10));
        return surface.Context.GetType().Assembly;
    }
}

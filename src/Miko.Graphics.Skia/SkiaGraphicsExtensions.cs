using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Miko.Graphics;
using Miko.Graphics.Skia;

namespace Miko.Hosting;

public static class SkiaGraphicsExtensions
{
    public static IServiceCollection AddSkiaGraphics(this IServiceCollection services)
    {
        services.RemoveAll<IGraphicsFactory>();
        return services.AddSingleton<IGraphicsFactory>(SkiaGraphicsFactory.Instance);
    }
}

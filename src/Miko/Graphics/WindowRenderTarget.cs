namespace Miko.Graphics;

/// <summary>Owns the current framebuffer surface. The host acquires it for one frame at a time.</summary>
public abstract class WindowRenderTarget : IDisposable
{
    public abstract RenderSurface? Acquire(int width, int height, uint framebuffer, int sampleCount = 0, int stencilBits = 8);
    public abstract void Dispose();

    internal static bool NeedsRebuild(
        int cachedWidth, int cachedHeight, uint cachedFramebuffer,
        int width, int height, uint framebuffer) =>
        cachedWidth != width || cachedHeight != height || cachedFramebuffer != framebuffer;
}

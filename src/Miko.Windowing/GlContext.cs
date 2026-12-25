using System.Runtime.InteropServices;

namespace Miko.Windowing;

/// <summary>One system GL context per window. Entry points are resolved with that context current.</summary>
public abstract unsafe class GlContext : IDisposable
{
    private delegate* unmanaged<uint, int*, void> _getInteger;
    private delegate* unmanaged<int, int, int, int, void> _viewport;
    private delegate* unmanaged<uint, nint> _getString;

    public abstract nint GetProcAddress(string name);
    protected abstract void Bind();
    public abstract void Clear();
    public abstract void SwapBuffers();
    public abstract void Dispose();

    public void MakeCurrent()
    {
        Bind();
        if (_getString != null) return;
        _getInteger = (delegate* unmanaged<uint, int*, void>)GetProcAddress("glGetIntegerv");
        _viewport = (delegate* unmanaged<int, int, int, int, void>)GetProcAddress("glViewport");
        _getString = (delegate* unmanaged<uint, nint>)GetProcAddress("glGetString");
        if (_getInteger == null || _viewport == null || _getString == null)
            throw new InvalidOperationException("Missing system OpenGL entry points.");
        int major = 0, minor = 0;
        _getInteger(0x821B, &major);
        _getInteger(0x821C, &minor);
        if (major < 3 || (major == 3 && minor < 3))
            throw new InvalidOperationException($"OpenGL 3.3 required, got {Version} ({Renderer}). Check the GPU driver and desktop session.");
    }

    public string? Renderer => Marshal.PtrToStringAnsi(_getString(0x1F01));
    public string? Version => Marshal.PtrToStringAnsi(_getString(0x1F02));
    public void Viewport(WindowPoint size) => _viewport(0, 0, size.X, size.Y);
    public int Framebuffer
    {
        get
        {
            int id;
            _getInteger(0x8CA6, &id);
            return id;
        }
    }
}

using System.Runtime.InteropServices;
using Miko.Graphics.Default;

namespace Miko.Graphics;

internal sealed partial class GlPresentation(IGraphicsFactory graphics, Func<string, IntPtr>? resolve) : GpuDevice
{
    private GlTarget? _present;
    private nint library;
    private uint vao, vbo, program, basicProgram, externalProgram, linear, nearest;
    private GpuTexture upload, dummy;
    private const uint Texture2D = 0x0DE1, External = 0x8D65, Framebuffer = 0x8D40, ArrayBuffer = 0x8892;
    public static GraphicsDevice Create(IGraphicsFactory graphics, Func<string, IntPtr>? resolve = null)
        => graphics is IGraphicsDeviceFactory gpu ? gpu.CreateOpenGl(resolve) : new GlPresentation(graphics, resolve);

    public override GraphicsBackend Backend => GraphicsBackend.OpenGl;
    public override WindowRenderTarget CreateWindowRenderTarget() => new GlTarget(this);
    public override RenderSurface? CreateSurface(int width, int height, bool subpixelText = false)
        => graphics is DefaultGraphicsFactory ? base.CreateSurface(width, height, subpixelText)
            : width > 0 && height > 0 ? graphics.CreateSurface(width, height) : null;
    internal void SetPresenter(GlTarget present) => _present = present;

    private delegate void Bind(uint target, uint value);
    private delegate void Generate(int count, out uint id);
    private delegate void Upload(uint target, int level, int formatOrX, int widthOrY, int heightOrWidth,
        int borderOrHeight, uint format, uint type, IntPtr pixels);
    private delegate void Attach(uint target, uint attachment, uint texTarget, uint texture, int level);
    private delegate void Blit(int x0, int y0, int x1, int y1, int dx0, int dy0, int dx1, int dy1, uint mask, uint filter);
    private readonly Dictionary<string, Delegate> functions = new();

    private T Proc<T>(string name) where T : Delegate
    {
        if (functions.TryGetValue(name, out var cached)) return (T)cached;
        if (resolve == null && library == 0) library = NativeLibrary.Load("libGLESv3.so");
        var address = resolve?.Invoke(name) ?? NativeLibrary.GetExport(library, name);
        if (address == 0) throw new EntryPointNotFoundException(name);
        var function = Marshal.GetDelegateForFunctionPointer<T>(address);
        functions.Add(name, function);
        return function;
    }
    private delegate uint CreateShader(uint type);
    private delegate uint CreateProgram();
    private delegate void ObjectOp(uint id);
    private delegate void ShaderSource(uint shader, int count, ref IntPtr text, IntPtr lengths);
    private delegate void GetStatus(uint id, uint parameter, out int value);
    private delegate uint CheckStatus(uint target);
    private delegate void Region(int x, int y, int width, int height);
    private delegate void BindAttribute(uint program, uint index, [MarshalAs(UnmanagedType.LPStr)] string name);
    private delegate int GetUniform(uint program, [MarshalAs(UnmanagedType.LPStr)] string name);
    private delegate void UniformInt(int location, int value);
    private delegate void Attribute(uint index, int size, uint type, byte normalized, int stride, IntPtr address);
    private delegate void Draw(uint mode, int first, int count);

    private delegate void Remove(int count, ref uint id);
    private delegate void Parameter(uint target, uint name, int value);
    private delegate void BufferData(uint target, nint size, nint data, uint usage);
    private delegate void ReadPixels(int x, int y, int w, int h, uint format, uint type, nint data);
    private delegate nint GetString(uint name);
    private delegate void InfoLog(uint id, int size, out int length, [Out] byte[] log);
    private delegate void UniformRows(int location, int count, float[] data);

    private uint GenerateOne(string name)
    {
        Proc<Generate>(name)(1, out uint id);
        return id;
    }

    protected override GpuTexture Allocate(int width, int height, bool renderable, bool alpha)
    {
        uint texture = GenerateOne("glGenTextures"), target = 0;
        Proc<Bind>("glBindTexture")(Texture2D, texture);
        Proc<Upload>("glTexImage2D")(Texture2D, 0, alpha ? 0x8229 : 0x8058,
            width, height, 0, alpha ? 0x1903u : 0x1908u, 0x1401, 0);
        if (renderable)
        {
            activeTarget = default;
            target = GenerateOne("glGenFramebuffers");
            Proc<Bind>("glBindFramebuffer")(Framebuffer, target);
            Proc<Attach>("glFramebufferTexture2D")(Framebuffer, 0x8CE0, Texture2D, texture, 0);
            if (Proc<CheckStatus>("glCheckFramebufferStatus")(Framebuffer) != 0x8CD5)
            {
                Delete(new((nint)texture, width, height, (nint)target));
                throw new InvalidOperationException($"Incomplete GL framebuffer {width}x{height}");
            }
        }
        return new((nint)texture, width, height, (nint)target);
    }

    protected override void Delete(GpuTexture texture)
    {
        uint id = (uint)texture.Handle, target = (uint)texture.Target;
        if (target != 0) Proc<Remove>("glDeleteFramebuffers")(1, ref target);
        if (id != 0) Proc<Remove>("glDeleteTextures")(1, ref id);
    }

    protected override void Update(GpuTexture texture, int x, int y, int width, int height, Array data, bool alpha)
        => UploadPixels(texture, x, y, width, height, GCHandle.Alloc(data, GCHandleType.Pinned), alpha);

    private void UploadPixels(GpuTexture texture, int x, int y, int width, int height, GCHandle pin, bool alpha)
    {
        try
        {
            Proc<Bind>("glBindTexture")(Texture2D, (uint)texture.Handle);
            if (alpha) Proc<Bind>("glPixelStorei")(0x0CF5, 1);
            Proc<Upload>("glTexSubImage2D")(Texture2D, 0, x, y, width, height,
                alpha ? 0x1903u : 0x1908u, 0x1401, pin.AddrOfPinnedObject());
        }
        finally
        {
            pin.Free();
            if (alpha) Proc<Bind>("glPixelStorei")(0x0CF5, 4);
        }
    }

    protected override void Download(GpuTexture texture, uint[] destination)
    {
        Proc<Bind>("glBindFramebuffer")(Framebuffer, (uint)texture.Target);
        var pin = GCHandle.Alloc(destination, GCHandleType.Pinned);
        try { Proc<ReadPixels>("glReadPixels")(0, 0, texture.Width, texture.Height, 0x1908, 0x1401, pin.AddrOfPinnedObject()); }
        finally { pin.Free(); }
    }

    private Exception ShaderError(uint id, string function)
    {
        var log = new byte[4096];
        Proc<InfoLog>(function)(id, log.Length, out int length, log);
        return new InvalidOperationException(function + ": " + System.Text.Encoding.UTF8.GetString(log, 0, length));
    }

    private uint Compile(uint type, string text)
    {
        uint shader = Proc<CreateShader>("glCreateShader")(type);
        var sourceText = Marshal.StringToCoTaskMemUTF8(text);
        try
        {
            Proc<ShaderSource>("glShaderSource")(shader, 1, ref sourceText, IntPtr.Zero);
            Proc<ObjectOp>("glCompileShader")(shader);
            Proc<GetStatus>("glGetShaderiv")(shader, 0x8B81, out int ok);
            if (ok != 0) return shader;
            var error = ShaderError(shader, "glGetShaderInfoLog");
            Proc<ObjectOp>("glDeleteShader")(shader);
            throw error;
        }
        finally { Marshal.FreeCoTaskMem(sourceText); }
    }


    // SurfaceTexture and NativeImage can expose OES without its ESSL3 variant.
    // Use GLSL ES 1.00 for this program, including the original decoder sampler.
    private const string ExternalVertex = """
        attribute vec4 pos, color, bounds, paramsIn, maskIn;
        varying highp vec2 uv;
        varying highp vec4 tint, rect, args, maskUv;
        void main() {
            gl_Position = vec4(pos.xy,0.0,1.0);
            uv = pos.zw; tint = color; rect = bounds; args = paramsIn; maskUv = maskIn;
        }
        """;
    private const string ExternalFragment = """
        #extension GL_OES_EGL_image_external : require
        precision highp float;
        uniform samplerExternalOES source;
        uniform sampler2D maskTex;
        varying highp vec2 uv;
        varying highp vec4 tint, rect, args, maskUv;
        void main() {
            if (any(lessThan(maskUv.zw,rect.xy)) || any(greaterThanEqual(maskUv.zw,rect.zw))) discard;
            vec4 pixel = vec4(texture2D(source,uv).rgb,1.0) * tint;
            if (args.w > 0.5) pixel *= texture2D(maskTex,maskUv.xy).r;
            gl_FragColor = pixel;
        }
        """;

    // Keep the common fill, atlas and texture draws independent of the
    // multi-tap blur loop and YUV samplers on mobile fragment processors.
    private const string BasicFragment = """
        vec4 c = tint;
        if (args.x > 1.5) c *= texture(source,uv).r;
        else if (args.x > 0.5) c *= texture(source,uv);
        if (args.w > 0.5) c *= texture(maskTex,maskUv.xy).r;
        """;

    private uint Link(bool external, bool basic)
    {
        var version = Marshal.PtrToStringAnsi(Proc<GetString>("glGetString")(0x1F02));
        bool es = version?.Contains("OpenGL ES") == true;
        string header = es ? "#version 300 es\n" : "#version 330 core\n";
        string precision = es ? "precision highp float;\nprecision highp sampler2D;\n" : "";
        uint vertex = 0, fragment = 0, id = 0;
        try
        {
            vertex = Compile(0x8B31, external ? ExternalVertex : header + precision + """
                layout(location=0) in vec4 pos;
                layout(location=1) in vec4 color;
                layout(location=2) in vec4 bounds;
                layout(location=3) in vec4 paramsIn;
                layout(location=4) in vec4 maskIn;
                layout(location=5) in vec4 sizeIn;
                out vec2 uv;
                out vec4 tint, rect, args, maskUv, extent;
                void main() {
                    gl_Position = vec4(pos.xy,0.0,1.0);
                    uv = pos.zw; tint = color; rect = bounds;
                    args = paramsIn; maskUv = maskIn; extent = sizeIn;
                }
                """);
            fragment = Compile(0x8B30, external ? ExternalFragment : header + precision + """
                uniform sampler2D source, maskTex, chroma;
                uniform vec4 rows[5];
                in vec2 uv;
                in vec4 tint, rect, args, maskUv, extent;
                out vec4 outputColor;
                #define float2 vec2
                #define float4 vec4
                #define SAMPLE(p) texture(source,p)
                #define MASK(p) texture(maskTex,p)
                #define CHROMA(p) texture(chroma,p)
                void main() {
                    if (any(lessThan(maskUv.zw,rect.xy)) || any(greaterThanEqual(maskUv.zw,rect.zw))) discard;

                """ + (basic ? BasicFragment : GpuShader.Fragment) + "\noutputColor = c; }");
            id = Proc<CreateProgram>("glCreateProgram")();
            Proc<Bind>("glAttachShader")(id, vertex);
            Proc<Bind>("glAttachShader")(id, fragment);
            if (external)
            {
                var bind = Proc<BindAttribute>("glBindAttribLocation");
                bind(id, 0, "pos");
                bind(id, 1, "color");
                bind(id, 2, "bounds");
                bind(id, 3, "paramsIn");
                bind(id, 4, "maskIn");
            }
            Proc<ObjectOp>("glLinkProgram")(id);
            Proc<GetStatus>("glGetProgramiv")(id, 0x8B82, out int ok);
            if (ok == 0) throw ShaderError(id, "glGetProgramInfoLog");
            Proc<ObjectOp>("glUseProgram")(id);
            Proc<UniformInt>("glUniform1i")(Proc<GetUniform>("glGetUniformLocation")(id, "maskTex"), 1);
            Proc<UniformInt>("glUniform1i")(Proc<GetUniform>("glGetUniformLocation")(id, "chroma"), 2);
            return id;
        }
        catch
        {
            if (id != 0) Proc<ObjectOp>("glDeleteProgram")(id);
            throw;
        }
        finally
        {
            if (vertex != 0) Proc<ObjectOp>("glDeleteShader")(vertex);
            if (fragment != 0) Proc<ObjectOp>("glDeleteShader")(fragment);
        }
    }

    private uint Sampler(int filter)
    {
        uint id = GenerateOne("glGenSamplers");
        var set = Proc<Parameter>("glSamplerParameteri");
        set(id, 0x2800, filter);
        set(id, 0x2801, filter);
        set(id, 0x2802, 0x812F);
        set(id, 0x2803, 0x812F);
        return id;
    }

    private void BindSource(uint unit, uint kind, GpuTexture texture, uint sampler)
    {
        Proc<ObjectOp>("glActiveTexture")(0x84C0 + unit);
        Proc<Bind>("glBindTexture")(kind, (uint)(texture.Handle == 0 ? dummy.Handle : texture.Handle));
        Proc<Bind>("glBindSampler")(unit, sampler);
    }

    private uint activeProgram;
    private bool replacing;
    private GpuTexture activeTarget;

    protected override void Submit(GpuBatch batch, GpuVertex[] data, int count)
    {
        bool basic = true;
        for (int i = 0; i < count; i += 6)
            if (data[i].Parameters.X > (int)GpuMode.Glyph) { basic = false; break; }
        ref uint shader = ref (batch.External ? ref externalProgram : ref (basic ? ref basicProgram : ref program));
        if (shader == 0) shader = Link(batch.External, basic);
        if (activeProgram != shader) Proc<ObjectOp>("glUseProgram")(shader);
        if (batch.Rows != null)
            Proc<UniformRows>("glUniform4fv")(Proc<GetUniform>("glGetUniformLocation")(shader, "rows[0]"), 5, batch.Rows);
        if (vao == 0)
        {
            dummy = Allocate(1, 1, false, false);
            linear = Sampler(0x2601);
            nearest = Sampler(0x2600);
            vao = GenerateOne("glGenVertexArrays");
            vbo = GenerateOne("glGenBuffers");
            Proc<ObjectOp>("glBindVertexArray")(vao);
            Proc<Bind>("glBindBuffer")(ArrayBuffer, vbo);
            for (uint i = 0; i < 6; ++i)
            {
                Proc<ObjectOp>("glEnableVertexAttribArray")(i);
                Proc<Attribute>("glVertexAttribPointer")(i, 4, 0x1406, 0, 96, (nint)(16 * i));
            }
        }
        if (activeProgram == 0)
        {
            Proc<ObjectOp>("glBindVertexArray")(vao);
            Proc<Bind>("glBindBuffer")(ArrayBuffer, vbo);
            var disable = Proc<ObjectOp>("glDisable");
            disable(0x0B71); // depth
            disable(0x0B90); // stencil
            disable(0x0B44); // cull
            disable(0x0C11); // scissor
            Proc<Bind>("glBlendFunc")(1, 0x0303);
        }
        var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        try { Proc<BufferData>("glBufferData")(ArrayBuffer, count * 96, pin.AddrOfPinnedObject(), 0x88E0); }
        finally { pin.Free(); }
        var target = batch.Target;
        if (activeTarget != target)
        {
            Proc<Bind>("glBindFramebuffer")(Framebuffer, (uint)target.Target);
            Proc<Region>("glViewport")(0, 0, target.Width, target.Height);
            activeTarget = target;
        }
        if (activeProgram == 0 || replacing != batch.Replace)
        {
            Proc<ObjectOp>(batch.Replace ? "glDisable" : "glEnable")(0x0BE2);
            replacing = batch.Replace;
        }
        activeProgram = shader;
        if (!basic && !batch.External) BindSource(2, Texture2D, batch.Chroma, linear);
        BindSource(1, Texture2D, batch.Mask, nearest);
        if (batch.External)
        {
            Proc<ObjectOp>("glActiveTexture")(0x84C0);
            Proc<Bind>("glBindTexture")(Texture2D, 0);
        }
        BindSource(0, batch.External ? External : Texture2D, batch.Source, batch.External ? 0 : batch.Nearest ? nearest : linear);
        Proc<Draw>("glDrawArrays")(4, 0, count);
        if (batch.External) Proc<Bind>("glBindTexture")(External, 0);
    }

    public override void ResetContext()
    {
        activeProgram = 0;
        activeTarget = default;
    }

    // Submit draws that reference the previous frame before the producer replaces it.
    internal void BeforeExternalUpdate()
    {
        Drain();
        Commit();
        if (_present != null) Proc<Bind>("glBindFramebuffer")(Framebuffer, _present.Framebuffer);
    }

    protected override void Commit()
    {
        activeProgram = 0;
        activeTarget = default;
        if (vao == 0) return;
        Proc<ObjectOp>("glBindVertexArray")(0);
        Proc<Bind>("glBindBuffer")(ArrayBuffer, 0);
        Proc<ObjectOp>("glUseProgram")(0);
        for (int i = 2; i >= 0; --i)
        {
            Proc<ObjectOp>("glActiveTexture")(0x84C0 + (uint)i);
            Proc<Bind>("glBindSampler")((uint)i, 0);
            Proc<Bind>("glBindTexture")(Texture2D, 0);
        }
        Proc<ObjectOp>("glDisable")(0x0BE2);
    }

    public override void Flush()
    {
        var present = _present;
        _present = null;
        if (present?.Surface is not { } surface) { base.Flush(); return; }
        int w = surface.Width, h = surface.Height;
        GpuTexture source;
        if (surface is GpuSurface gpu) source = gpu.Texture;
        else
        {
            // Third-party factories that only supply software surfaces.
            if (upload.Width != w || upload.Height != h)
            {
                Delete(upload);
                upload = Allocate(w, h, true, false);
            }
            UploadPixels(upload, 0, 0, w, h, surface.PinRgba(), false);
            source = upload;
        }
        base.Flush();
        var bind = Proc<Bind>("glBindFramebuffer");
        bind(0x8CA8, (uint)source.Target);
        bind(0x8CA9, present.Framebuffer);
        Proc<Blit>("glBlitFramebuffer")(0, 0, w, h, 0, h, w, 0, 0x4000, 0x2600);
        bind(0x8CA8, present.Framebuffer);
        Proc<Region>("glViewport")(0, 0, w, h);
    }

    public override void Dispose()
    {
        if (Closed) return;
        base.Dispose();
        Delete(upload);
        Delete(dummy);
        if (vao != 0) Proc<Remove>("glDeleteVertexArrays")(1, ref vao);
        if (vbo != 0) Proc<Remove>("glDeleteBuffers")(1, ref vbo);
        if (linear != 0) Proc<Remove>("glDeleteSamplers")(1, ref linear);
        if (nearest != 0) Proc<Remove>("glDeleteSamplers")(1, ref nearest);
        if (program != 0) Proc<ObjectOp>("glDeleteProgram")(program);
        if (basicProgram != 0) Proc<ObjectOp>("glDeleteProgram")(basicProgram);
        if (externalProgram != 0) Proc<ObjectOp>("glDeleteProgram")(externalProgram);
        ReleaseLibrary();
    }

    public override void Abandon() { base.Abandon(); ReleaseLibrary(); }
    private void ReleaseLibrary()
    {
        _present = null;
        functions.Clear();
        if (library != 0) NativeLibrary.Free(library);
        library = 0;
    }
}

internal sealed partial class GlTarget(GlPresentation device) : WindowRenderTarget
{
    internal RenderSurface? Surface { get; private set; }
    internal uint Framebuffer { get; private set; }
    private bool disposed;

    public override RenderSurface? Acquire(int width, int height, uint framebuffer, int sampleCount = 0, int stencilBits = 8)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (width <= 0 || height <= 0) return null;
        Framebuffer = framebuffer;
        if (Surface == null || Surface.Width != width || Surface.Height != height)
        {
            Surface?.Dispose();
            Surface = device.CreateSurface(width, height);
        }
        device.SetPresenter(this);
        return Surface;
    }

    public override void Dispose()
    {
        disposed = true;
        Surface?.Dispose();
        Surface = null;
    }
}

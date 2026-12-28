using System.Numerics;
using System.Runtime.InteropServices;
using Miko.Graphics.Default;

namespace Miko.Graphics;

// The host owns the device and queue. All render passes, including the final
// drawable copy, are ordered before the host's present command on that queue.
internal sealed class MetalDevice(nint device, nint queue) : GpuDevice
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    [DllImport(ObjC, EntryPoint = "sel_registerName")]
    private static extern nint Selector(string name);
    [DllImport(ObjC, EntryPoint = "objc_getClass")]
    private static extern nint Class(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector, nint a = 0, nint b = 0, nint c = 0, nint d = 0);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint StringMessage(nint receiver, nint selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint CreateLibrary(nint receiver, nint selector, nint source, nint options, out nint error);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint CreatePipeline(nint receiver, nint selector, nint descriptor, out nint error);
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Triple(nint X, nint Y, nint Z);
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Region(Triple Origin, Triple Size);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void Replace(nint receiver, nint selector, Region region, nint level, nint data, nint stride);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void CopyToBuffer(nint receiver, nint selector, nint texture, nint slice, nint level,
        Triple origin, Triple size, nint buffer, nint offset, nint stride, nint bytes);

    private static nint String(string s) => StringMessage(Class("NSString"), Selector("stringWithUTF8String:"), s);
    private static nint Required(nint value, nint error = 0)
    {
        if (value != 0) return value;
        var description = Send(error, Selector("localizedDescription"));
        throw new InvalidOperationException(Marshal.PtrToStringUTF8(Send(description, Selector("UTF8String"))) ??
            "Metal resource creation failed.");
    }
    private static void Release(nint value) => Send(value, Selector("release"));
    private static nint Attachment(nint descriptor) =>
        Send(Send(descriptor, Selector("colorAttachments")), Selector("objectAtIndexedSubscript:"), 0);

    private const string Source = """
        #include <metal_stdlib>
        using namespace metal;
        struct Vertex { float4 pos, color, bounds, params, mask, size; };
        struct Output {
            float4 position [[position]];
            float2 coords;
            float4 color, bounds, params, mask, size;
        };
        vertex Output drawVertex(const device Vertex* data [[buffer(0)]], uint index [[vertex_id]]) {
            Vertex v = data[index];
            return { float4(v.pos.x,-v.pos.y,0.0,1.0), v.pos.zw, v.color, v.bounds, v.params, v.mask, v.size };
        }
        fragment float4 drawFragment(Output v [[stage_in]],
                texture2d<float> source [[texture(0)]], texture2d<float> maskTex [[texture(1)]],
                texture2d<float> chroma [[texture(2)]], constant float4* rows [[buffer(0)]],
                sampler sampling [[sampler(0)]]) {
            constexpr sampler point(filter::nearest, address::clamp_to_edge);
            constexpr sampler smoothSampler(filter::linear, address::clamp_to_edge);
            float2 uv = v.coords;
            float4 tint = v.color, args = v.params, maskUv = v.mask, extent = v.size;
            if (any(maskUv.zw < v.bounds.xy) || any(maskUv.zw >= v.bounds.zw)) discard_fragment();
            #define SAMPLE(p) source.sample(sampling,p)
            #define MASK(p) maskTex.sample(point,p)
            #define CHROMA(p) chroma.sample(smoothSampler,p)

        """ + GpuShader.Fragment + "\nreturn c; }";

    private nint blend, replace, nearest, linear, command, encoder, current;
    private GpuTexture dummy, drawable;
    private GpuSurface? surface;
    private static readonly float[] EmptyRows = new float[20];

    public override GraphicsBackend Backend => GraphicsBackend.Metal;
    public override Image? WrapMetalTexture(nint texture, int width, int height, ImagePixelFormat format)
        => texture != 0 && width > 0 && height > 0 ? new TextureImage(this, new(texture, width, height)) : null;

    public override RenderSurface? CreateMetalSurface(nint texture, int width, int height)
    {
        if (texture == 0 || width <= 0 || height <= 0) return null;
        drawable = new(texture, width, height, texture);
        return surface = new GpuSurface(this, width, height);
    }

    private nint Sampler(int filter)
    {
        nint desc = Required(Send(Class("MTLSamplerDescriptor"), Selector("new")));
        try
        {
            Send(desc, Selector("setMinFilter:"), filter);
            Send(desc, Selector("setMagFilter:"), filter);
            return Required(Send(device, Selector("newSamplerStateWithDescriptor:"), desc));
        }
        finally { Release(desc); }
    }

    private void Initialize()
    {
        nint library = Required(CreateLibrary(device, Selector("newLibraryWithSource:options:error:"), String(Source), 0, out var error), error);
        nint vertex = 0, fragment = 0, descriptor = 0;
        try
        {
            vertex = Required(Send(library, Selector("newFunctionWithName:"), String("drawVertex")));
            fragment = Required(Send(library, Selector("newFunctionWithName:"), String("drawFragment")));
            descriptor = Required(Send(Class("MTLRenderPipelineDescriptor"), Selector("new")));
            Send(descriptor, Selector("setVertexFunction:"), vertex);
            Send(descriptor, Selector("setFragmentFunction:"), fragment);
            nint color = Attachment(descriptor);
            Send(color, Selector("setPixelFormat:"), 80); // BGRA8Unorm
            var create = Selector("newRenderPipelineStateWithDescriptor:error:");
            replace = Required(CreatePipeline(device, create, descriptor, out error), error);
            Send(color, Selector("setBlendingEnabled:"), 1);
            Send(color, Selector("setSourceRGBBlendFactor:"), 1);
            Send(color, Selector("setSourceAlphaBlendFactor:"), 1);
            Send(color, Selector("setDestinationRGBBlendFactor:"), 5); // OneMinusSourceAlpha
            Send(color, Selector("setDestinationAlphaBlendFactor:"), 5);
            blend = Required(CreatePipeline(device, create, descriptor, out error), error);
            linear = Sampler(1);
            nearest = Sampler(0);
            dummy = Allocate(1, 1, false, false);
        }
        finally { Release(descriptor); Release(vertex); Release(fragment); Release(library); }
    }

    protected override GpuTexture Allocate(int width, int height, bool renderable, bool alpha)
    {
        nint desc = Send(Class("MTLTextureDescriptor"),
            Selector("texture2DDescriptorWithPixelFormat:width:height:mipmapped:"),
            renderable ? 80 : alpha ? 10 : 70, width, height, 0);
        Send(desc, Selector("setUsage:"), renderable ? 5 : 1);
        if (renderable) Send(desc, Selector("setStorageMode:"), 2); // private
        var texture = Required(Send(device, Selector("newTextureWithDescriptor:"), desc));
        return new(texture, width, height, renderable ? texture : 0);
    }

    protected override void Delete(GpuTexture texture) => Release(texture.Handle);

    protected override void Update(GpuTexture texture, int x, int y, int width, int height, Array data, bool alpha)
    {
        var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            Replace(texture.Handle, Selector("replaceRegion:mipmapLevel:withBytes:bytesPerRow:"),
                new(new(x, y, 0), new(width, height, 1)), 0, pin.AddrOfPinnedObject(), width * (alpha ? 1 : 4));
        }
        finally { pin.Free(); }
    }

    protected override void Download(GpuTexture texture, uint[] destination)
    {
        int w = texture.Width, h = texture.Height, stride = checked((w * 4 + 255) & ~255);
        int bytes = checked(stride * h);
        nint buffer = Required(Send(device, Selector("newBufferWithLength:options:"), bytes, 0));
        try
        {
            var read = Required(Send(queue, Selector("commandBuffer")));
            var blit = Required(Send(read, Selector("blitCommandEncoder")));
            CopyToBuffer(blit, Selector("copyFromTexture:sourceSlice:sourceLevel:sourceOrigin:sourceSize:toBuffer:destinationOffset:destinationBytesPerRow:destinationBytesPerImage:"),
                texture.Handle, 0, 0, default, new(w, h, 1), buffer, 0, stride, bytes);
            Send(blit, Selector("endEncoding"));
            Send(read, Selector("commit"));
            Send(read, Selector("waitUntilCompleted"));
            var data = Send(buffer, Selector("contents"));
            var row = new int[w];
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(data + y * stride, row, 0, w);
                RasterBitmap.CopyBgraRow(MemoryMarshal.Cast<int, uint>(row), destination.AsSpan(y * w, w));
            }
        }
        finally { Release(buffer); }
    }

    private void BeginPass(nint target)
    {
        if (encoder != 0 && current == target) return;
        EndPass();
        if (command == 0) command = Required(Send(queue, Selector("commandBuffer")));
        var descriptor = Send(Class("MTLRenderPassDescriptor"), Selector("renderPassDescriptor"));
        var color = Attachment(descriptor);
        Send(color, Selector("setTexture:"), target);
        Send(color, Selector("setLoadAction:"), 1);
        Send(color, Selector("setStoreAction:"), 1);
        encoder = Required(Send(command, Selector("renderCommandEncoderWithDescriptor:"), descriptor));
        current = target;
    }

    private void EndPass()
    {
        if (encoder != 0) Send(encoder, Selector("endEncoding"));
        current = encoder = 0;
    }

    private void BindTexture(GpuTexture texture, int index)
        => Send(encoder, Selector("setFragmentTexture:atIndex:"), texture.Handle == 0 ? dummy.Handle : texture.Handle, index);

    protected override void Submit(GpuBatch batch, GpuVertex[] data, int count)
    {
        if (blend == 0) Initialize();
        BeginPass(batch.Target.Handle);
        Send(encoder, Selector("setRenderPipelineState:"), batch.Replace ? replace : blend);
        BindTexture(batch.Source, 0);
        BindTexture(batch.Mask, 1);
        BindTexture(batch.Chroma, 2);
        Send(encoder, Selector("setFragmentSamplerState:atIndex:"), batch.Nearest ? nearest : linear, 0);
        var rows = GCHandle.Alloc(batch.Rows ?? EmptyRows, GCHandleType.Pinned);
        try { Send(encoder, Selector("setFragmentBytes:length:atIndex:"), rows.AddrOfPinnedObject(), 80, 0); }
        finally { rows.Free(); }
        var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            int length = count * 96;
            if (length <= 4096)
                Send(encoder, Selector("setVertexBytes:length:atIndex:"), pin.AddrOfPinnedObject(), length, 0);
            else
            {
                var buffer = Required(Send(device, Selector("newBufferWithBytes:length:options:"), pin.AddrOfPinnedObject(), length, 0));
                try { Send(encoder, Selector("setVertexBuffer:offset:atIndex:"), buffer, 0, 0); }
                finally { Release(buffer); }
            }
            Send(encoder, Selector("drawPrimitives:vertexStart:vertexCount:"), 3, 0, count);
        }
        finally { pin.Free(); }
    }

    protected override void Commit()
    {
        EndPass();
        if (command != 0) Send(command, Selector("commit"));
        command = 0;
    }

    public override void Flush()
    {
        if (surface != null)
        {
            Copy(drawable, surface.Texture, Matrix3x2.Identity);
            surface = null;
        }
        base.Flush();
    }

    public override void Dispose()
    {
        if (Closed) return;
        base.Dispose();
        Release(nearest);
        Release(linear);
        Release(blend);
        Release(replace);
        Delete(dummy);
        surface = null;
    }
}

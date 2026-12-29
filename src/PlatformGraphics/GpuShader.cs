namespace Miko.Graphics;

// Shared fragment operations for GLSL and Metal. Keep the mode numbers in sync
// with GpuMode. Inputs and output are premultiplied except during colour filters.
internal static class GpuShader
{
    internal const string Fragment = """
        float4 c = tint;
        int mode = int(args.x + 0.5);
        if (mode == 1) c *= SAMPLE(uv);
        else if (mode == 2) c *= SAMPLE(uv).r;
        else if (mode == 3) {
            float2 radius = max(args.yz, float2(0.001, 0.001));
            float2 q = abs(uv) - extent.xy + radius;
            float2 v = max(q, float2(0.0, 0.0)) / radius;
            float d = max(q.x - radius.x, q.y - radius.y);
            if (min(q.x, q.y) > 0.0)
                d = (length(v) - 1.0) / max(length(normalize(v) / radius), 0.00001);
            c *= clamp(0.5 - d, 0.0, 1.0);
        }
        else if (mode == 4) c *= SAMPLE(uv).a;
        else if (mode == 5 || mode == 6) {
            float y = 1.164 * (SAMPLE(uv).r - 16.0 / 255.0);
            float2 channels = CHROMA(uv).rg - 128.0 / 255.0;
            float u = channels.x, v = channels.y;
            c = mode == 5 ? float4(y+1.596*v, y-0.392*u-0.813*v, y+2.017*u, 1.0)
                          : float4(y+1.793*v, y-0.213*u-0.533*v, y+2.112*u, 1.0);
        }
        else if (mode == 7) {
            c = SAMPLE(uv);
            float weight = 1.0;
            for (int i = 1; i <= 8; ++i) {
                float t = float(i) * 0.375;
                float w = exp(-0.5*t*t);
                float2 offset = args.yz * t;
                c += w * (SAMPLE(uv-offset) + SAMPLE(uv+offset));
                weight += 2.0*w;
            }
            c /= weight;
        }
        else if (mode == 8 || mode == 9) {
            float t = mode == 8 ? uv.x : length(uv);
            if (args.y > 1.5) t = 1.0 - abs(t - 2.0*floor(t*0.5) - 1.0);
            else if (args.y > 0.5) t -= floor(t);
            c *= SAMPLE(float2((255.0*t + 0.5)/256.0, 0.5));
        }
        else if (mode == 10) c *= float4(SAMPLE(uv).rgb, 1.0);
        else if (mode == 11) {
            c = SAMPLE(uv);
            c.rgb /= max(c.a, 0.00001);
            c = clamp(float4(dot(rows[0],c), dot(rows[1],c), dot(rows[2],c), dot(rows[3],c)) + rows[4], 0.0, 1.0);
            c.rgb *= c.a;
        }
        else if (mode == 12) c += SAMPLE(uv) * (1.0-c.a);
        else if (mode == 13 || mode == 14) {
            // Match RasterCanvas.DrawDownsampled, including fractional device scales.
            float2 lo = uv * extent.xy - 0.5 * args.yz;
            float2 hi = lo + args.yz;
            float4 sum = float4(0.0);
            for (float y = floor(lo.y); y < hi.y; y += 1.0) {
                float wy = min(hi.y, y+1.0) - max(lo.y, y);
                for (float x = floor(lo.x); x < hi.x; x += 1.0) {
                    float wx = min(hi.x, x+1.0) - max(lo.x, x);
                    sum += SAMPLE((float2(x,y) + 0.5) / extent.xy) * (wx * wy);
                }
            }
            sum /= args.y * args.z;
            c *= mode == 14 ? float4(sum.a) : sum;
        }
        if (args.w > 0.5) c *= MASK(maskUv.xy).r;
        """;

    private static string GlHeader(bool es) => es
        ? "#version 300 es\nprecision highp float;\nprecision highp sampler2D;\n"
        : "#version 330 core\n";

    internal static string GlVertex(bool es) => GlHeader(es) + """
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
        """;

    // Keep the common fill, atlas and texture draws independent of the
    // multi-tap blur loop and YUV samplers on mobile fragment processors.
    private const string BasicFragment = """
        vec4 c = tint;
        if (args.x > 1.5) c *= texture(source,uv).r;
        else if (args.x > 0.5) c *= texture(source,uv);
        if (args.w > 0.5) c *= texture(maskTex,maskUv.xy).r;
        """;

    internal static string GlFragment(bool es, bool basic = false) => GlHeader(es) + """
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

        """ + (basic ? BasicFragment : Fragment) + "\noutputColor = c; }";
}

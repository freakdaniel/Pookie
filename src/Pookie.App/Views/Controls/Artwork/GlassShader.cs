using System.Runtime.InteropServices;
using System.Text;
using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Rendering.Filters;

namespace Pookie.App;

// One filter graph per backdrop, including the three disjoint navigation
// cards. Keep the 40 DIP halo for sampling next to the edge of a card.
internal static partial class GlassShader
{
    internal const int MaxCards = 8;
    private static readonly ShaderFilterProgram? program = CreateProgram();
    internal static readonly BlurFilter InputBlur = new(20);
    private static readonly ImageFilter?[] inputs = [null, InputBlur];

    internal static void Prepare() => _ = program;

    internal static ShaderFilter? Create(ReadOnlySpan<float> parameters) =>
        program == null ? null : new ShaderFilter(program, parameters, inputs);

    private static ShaderFilterProgram? CreateProgram()
    {
        ShaderModuleDescriptor module;
        if (OperatingSystem.IsWindows())
        {
            var bytes = CompileDirect2D(Encoding.UTF8.GetBytes(Hlsl + "\n" + Lens));
            if (bytes == null) return null;
            module = new(ShaderModuleFormat.HlslBytecode, "main", bytes);
        }
        else if (OperatingSystem.IsMacOS())
            module = new(ShaderModuleFormat.MetalSource, "glass", Encoding.UTF8.GetBytes(Metal + "\n" + Lens));
        else
            module = new(ShaderModuleFormat.GlslSource, "main", Encoding.UTF8.GetBytes(Glsl + "\n" + Lens));
        return new([module], 4 + MaxCards * 5, inputCount: 2);
    }

    // Only the input bindings differ. Coordinates in the shared body are
    // top-down. c[11] holds the tint, c[12..19] card boxes in sample pixels,
    // c[20..21] their radii in DIPs. Empty slots have zero extent.
    private const string Glsl = """
        #version 140
        in vec2 mew_position;
        out vec4 color;
        uniform sampler2D mew_input0;
        uniform sampler2D mew_input1;
        uniform vec4 mew_constants[22];
        #define c mew_constants
        #define float2 vec2
        #define float3 vec3
        #define float4 vec4
        #define SHARP(p) texture(mew_input0, (p) * c[4].xy + c[4].zw).rgb
        #define SOFT(p) texture(mew_input1, (p) * c[6].xy + c[6].zw).rgb
        #define FINISH(v) { color = (v); return; }
        void main() {
            vec2 pixel = mew_position;
        """;

    private const string Metal = """
        #include <metal_stdlib>
        using namespace metal;
        struct Input { float4 position [[position]]; float2 pixel [[user(mew_position)]]; };
        #define SHARP(p) src.sample(s, (p) * c[4].xy + c[4].zw).rgb
        #define SOFT(p) blur.sample(s, (p) * c[6].xy + c[6].zw).rgb
        #define FINISH(v) return (v)
        fragment float4 glass(Input input [[stage_in]], texture2d<float> src [[texture(0)]],
            texture2d<float> blur [[texture(1)]], sampler s [[sampler(0)]], constant float4* c [[buffer(0)]]) {
            float2 pixel = input.pixel;
        """;

    private const string Hlsl = """
        cbuffer Constants : register(b0) { float4 c[22]; };
        Texture2D src : register(t0);
        Texture2D blur : register(t1);
        SamplerState s0 : register(s0);
        SamplerState s1 : register(s1);
        #define SHARP(p) src.SampleLevel(s0, t0.xy + ((p) - pixel) * t0.zw, 0).rgb
        #define SOFT(p) blur.SampleLevel(s1, t1.xy + ((p) - pixel) * t1.zw, 0).rgb
        #define mix lerp
        #define FINISH(v) return (v)
        float4 main(float4 clipPosition : SV_POSITION, float4 scenePosition : SCENE_POSITION,
                    float4 t0 : TEXCOORD0, float4 t1 : TEXCOORD1) : SV_Target {
            float2 pixel = scenePosition.xy;
        """;

    // Match LiquidGlassOptics. Only the bevel takes displaced RGB samples.
    // The existing reflection layer remains above the shader's tinted output.
    private const string Lens = """
            float4 tint = c[11];
            float scale = c[0].z;
            float3 rgb = SOFT(pixel);
            for (int i = 0; i < 8; ++i) {
                float4 box = c[12+i];
                if (box.z <= 0.0) break;
                float2 extent = box.zw * 0.5;
                float2 p = pixel - box.xy - extent;
                if (abs(p.x) > extent.x + 1.0 || abs(p.y) > extent.y + 1.0) continue;
                float r = min(c[20+i/4][i%4] * scale, min(extent.x, extent.y));
                float2 q = abs(p) - extent + r;
                float2 corner = max(q, float2(0.0, 0.0));
                float d = length(corner);
                float depth = r - d - min(max(q.x, q.y), 0.0);
                if (depth < 9.0 * scale) {
                    float2 n = d > 0.0 ? corner / d * sign(p) :
                        (q.x > q.y ? float2(sign(p.x), 0.0) : float2(0.0, sign(p.y)));
                    float rim = 1.0 - clamp(depth / (9.0 * scale), 0.0, 1.0);
                    float bend = 8.0 * scale * tan(asin(rim*rim) - asin(rim*rim / 1.48));
                    float2 uv = pixel - n * bend;
                    float2 delta = n * (0.14 * bend);
                    float3 softRgb = float3(SOFT(uv - delta).r, SOFT(uv).g, SOFT(uv + delta).b);
                    float3 sharpRgb = float3(SHARP(uv - delta).r, SHARP(uv).g, SHARP(uv + delta).b);
                    rgb = mix(softRgb, sharpRgb, 0.48 * rim * rim);
                }
                break;
            }
            FINISH(float4(mix(rgb, tint.rgb, tint.a), 1.0));
        }
        """;

    [LibraryImport("d3dcompiler_47.dll", EntryPoint = "D3DCompile")]
    private static unsafe partial int Compile(byte* source, nuint length, nint path, nint defines, nint include,
        byte* entry, byte* target, uint flags, uint effectFlags, nint* result, nint diagnostics);

    private static unsafe byte[]? CompileDirect2D(byte[] source)
    {
        nint blob = 0;
        try
        {
            fixed (byte* text = source, entry = "main\0"u8, target = "ps_4_0\0"u8)
            {
                if (Compile(text, (nuint)source.Length, 0, 0, 0, entry, target, 0, 0, &blob, 0) < 0 || blob == 0)
                    return null;
            }
            var methods = *(void***)blob;
            var bytes = ((delegate* unmanaged[Stdcall]<nint, byte*>)methods[3])(blob);
            var count = ((delegate* unmanaged[Stdcall]<nint, nuint>)methods[4])(blob);
            return new ReadOnlySpan<byte>(bytes, checked((int)count)).ToArray();
        }
        catch (DllNotFoundException) { return null; }
        finally
        {
            if (blob != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)(*(void***)blob)[2])(blob);
        }
    }
}

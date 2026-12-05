#nullable disable
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using DrawnUi.Draw;
using DrawnUi.Views;
using SkiaSharp;

namespace DrawnUi.Add3d;

/// <summary>
/// The GPU side: shader programs and one copy of each model per GL context (one renderer each, used only on that
/// context's thread), shared by every control of that context; each control draws its objects in one pass into its
/// own texture, which Skia then shows. GL calls go through the head's <c>Gl</c> binding; the shader texts are the ones
/// of DrawnUI for Rust (render.rs), so both engines draw the same. One program per distinct set of SkSL slots
/// (<see cref="Slots"/>; none = the plain program).
/// </summary>
internal sealed unsafe class Renderer3D
{
    /// <summary>Joint matrices a skinned mesh may use (WebGL2 guarantees 256 vertex uniform vectors).</summary>
    const int MaxJoints = 64;

    const string Vs = """
#version 300 es
layout(location=0) in vec3 a_pos;
layout(location=1) in vec3 a_nrm;
layout(location=2) in vec2 a_uv;
layout(location=3) in vec4 a_joints;
layout(location=4) in vec4 a_weights;
layout(location=5) in vec3 a_outline_nrm;
layout(location=6) in vec4 a_tangent;
uniform mat4 u_model;
uniform mat4 u_view_proj;
uniform mat4 u_joints[64];
uniform bool u_skinned;
uniform float u_outline;
uniform vec2 u_viewport;
uniform highp int u_pick;
uniform highp mat4 u_field;
out vec3 v_nrm;
out vec3 v_pos;
out vec2 v_uv;
out vec4 v_tan;
//DUI_SLOTS
void main() {
    vec3 dui_p = a_pos;
#ifdef DUI_INPUTS
    // A movement slot's 3D inputs: the vertex in the model's own units, before skinning.
    iPosition = a_pos;
    iNormal = a_nrm;
    iViewDirection = vec3(0.0);
#endif
#ifdef DUI_MOVEMENT
    dui_p += dui_movement(a_uv * u_shader_size).xyz;
#endif
    mat4 skin = mat4(1.0);
    if (u_skinned) {
        skin = a_weights.x * u_joints[int(a_joints.x)] + a_weights.y * u_joints[int(a_joints.y)]
             + a_weights.z * u_joints[int(a_joints.z)] + a_weights.w * u_joints[int(a_joints.w)];
    }
    mat4 m = u_model * skin;
    v_nrm = mat3(m) * a_nrm;
    v_tan = vec4(mat3(m) * a_tangent.xyz, a_tangent.w);
    v_uv = a_uv;
    vec4 world = m * vec4(dui_p, 1.0);
    v_pos = world.xyz;
    gl_Position = u_view_proj * world;
    // A shadow map: the point in field space, seen from the light (`u_view_proj` there).
    if (u_pick == 3) { gl_Position = u_view_proj * (u_field * world); return; }
    if (u_outline > 0.0) {
        // The outline pass: the back faces pushed out along their smoothed normals (one per
        // position, so hard edges do not split), a fixed number of pixels on screen.
        vec4 n = u_view_proj * vec4(mat3(m) * a_outline_nrm, 0.0);
        vec2 dir = normalize(n.xy + vec2(1e-6));
        gl_Position.xy += dir * u_outline * 2.0 / u_viewport * gl_Position.w;
        // A little behind: where it meets a surface at the same depth, the surface wins.
        gl_Position.z += 0.002 * gl_Position.w;
    }
}
""";

    const string ShadowGlsl = """
uniform int u_shadow_count;
uniform highp mat4 u_shadow_vp[2];
uniform int u_shadow_light[2];
uniform highp float u_shadow_bias[2];
uniform float u_shadow_soft;
uniform highp sampler2DShadow u_shadow0;
uniform highp sampler2DShadow u_shadow1;
float dui_shadow_map(int s, highp vec3 fp, vec3 fn) {
    highp vec4 c = u_shadow_vp[s] * vec4(fp + fn * u_shadow_bias[s], 1.0);
    if (c.w <= 0.0) return 1.0;
    highp vec3 p = c.xyz / c.w * 0.5 + 0.5;
    if (p.z >= 1.0 || p.x < 0.0 || p.y < 0.0 || p.x > 1.0 || p.y > 1.0) return 1.0;
    highp vec2 step = u_shadow_soft / vec2(textureSize(u_shadow0, 0));
    float sum = 0.0;
    for (int y = 0; y < 4; y++) {
        for (int x = 0; x < 4; x++) {
            highp vec3 q = vec3(p.xy + (vec2(float(x), float(y)) - 1.5) * step, p.z);
            sum += s == 0 ? texture(u_shadow0, q) : texture(u_shadow1, q);
        }
    }
    return sum / 16.0;
}
// How much of light `light` (-1 = the look's own) reaches field point `fp` with normal `fn`.
float dui_light_shadow(int light, highp vec3 fp, vec3 fn) {
    float k = 1.0;
    for (int s = 0; s < 2; s++) {
        if (s >= u_shadow_count) break;
        if (u_shadow_light[s] == light) k = dui_shadow_map(s, fp, fn);
    }
    return k;
}
""";

    const string GroundVs = """
#version 300 es
layout(location=0) in vec3 a_pos;
uniform mat4 u_view_proj;
uniform mat4 u_ground_to_world;
out vec3 v_field;
void main() {
    v_field = a_pos;
    gl_Position = u_view_proj * (u_ground_to_world * vec4(a_pos, 1.0));
}
""";

    const string GroundFs = """
#version 300 es
precision highp float;
in vec3 v_field;
uniform float u_ground;
out vec4 o_color;
""" + "\n" + ShadowGlsl + "\n" + """

void main() {
    float k = 1.0;
    for (int s = 0; s < 2; s++) {
        if (s >= u_shadow_count) break;
        k = min(k, dui_shadow_map(s, v_field, vec3(0.0, 0.0, 1.0)));
    }
    o_color = vec4(0.0, 0.0, 0.0, (1.0 - k) * u_ground);
}
""";

    const string Fs = """
#version 300 es
precision mediump float;
in vec3 v_nrm;
in vec3 v_pos;
in vec2 v_uv;
in vec4 v_tan;
uniform vec4 u_color;
uniform float u_rough;
uniform float u_cut;
// The material's maps (`scene::Maps`): which are on (1 normal, 2 metallic-roughness, 4 emissive,
// 8 occlusion), their textures and factors.
uniform int u_maps;
uniform sampler2D u_normal_map;
uniform float u_normal_scale;
uniform sampler2D u_mr_map;
uniform float u_metal;
uniform vec3 u_emissive;
uniform sampler2D u_emissive_map;
uniform sampler2D u_occlusion_map;
uniform float u_occlusion_strength;
uniform vec4 u_eye;
uniform bool u_textured;
uniform sampler2D u_texture;
uniform vec3 u_light;
uniform int u_look;
uniform int u_tone;
uniform float u_exposure;
uniform int u_fog;
uniform vec3 u_fog_color;
uniform vec2 u_fog_range;
uniform bool u_outline_pass;
uniform vec4 u_outline_color;
uniform highp mat4 u_field;
uniform highp int u_pick;
uniform float u_pick_id;
out vec4 o_color;
""" + "\n" + ShadowGlsl + "\n" + """

// A tangent-space normal map's color (rgb = n * 0.5 + 0.5, green up, as glTF normal textures) on
// normal `n`, its frame from the surface's texture coordinates on screen.
vec3 dui_perturb(vec3 n, vec3 rgb) {
    vec3 dp1 = dFdx(v_pos), dp2 = dFdy(v_pos);
    vec2 duv1 = dFdx(v_uv), duv2 = dFdy(v_uv);
    vec3 dp2perp = cross(dp2, n), dp1perp = cross(n, dp1);
    vec3 t = dp2perp * duv1.x + dp1perp * duv2.x;
    vec3 b = dp2perp * duv1.y + dp1perp * duv2.y;
    float scale = inversesqrt(max(max(dot(t, t), dot(b, b)), 1e-20));
    vec3 m = rgb * 2.0 - 1.0;
    // v runs down the image, the map's green up.
    return normalize(mat3(t * scale, -b * scale, n) * m);
}
// The material's normal map on `n`: along the file's tangents (w = the bitangent's sign, 0 = none),
// else as `dui_perturb`.
vec3 dui_normal_map(vec3 n) {
    vec3 m = texture(u_normal_map, v_uv).rgb * 2.0 - 1.0;
    m.xy *= u_normal_scale;
    if (v_tan.w == 0.0) return dui_perturb(n, m * 0.5 + 0.5);
    vec3 t = normalize(v_tan.xyz - n * dot(n, v_tan.xyz));
    vec3 b = cross(n, t) * sign(v_tan.w);
    return normalize(mat3(t, b, n) * m);
}
// What a surface mirrors of `env` (the sky in the reflected direction, linear): glass and lacquer
// at grazing angles (Schlick, 4% head-on), metal in its own color; rough surfaces mirror nothing.
// ponytail: a sky gradient stands in for an environment map (IBL).
vec3 dui_reflect(vec3 env, float n_dot_v, vec3 albedo, float metal, float rough) {
    float gloss = 1.0 - clamp(rough, 0.0, 1.0);
    vec3 f0 = mix(vec3(0.04), albedo, metal);
    vec3 f = f0 + (1.0 - f0) * pow(1.0 - clamp(n_dot_v, 0.0, 1.0), 5.0);
    return env * f * gloss * gloss;
}
// Lit color to screen color (linear in, linear out): exposure, then the ACES filmic curve
// (u_tone 1), as three.js ACESFilmicToneMapping.
vec3 dui_tone(vec3 c) {
    c *= u_exposure;
    if (u_tone != 1) return c;
    c = mat3(0.59719, 0.07600, 0.02840, 0.35458, 0.90834, 0.13383, 0.04823, 0.01566, 0.83777) * (c / 0.6);
    c = (c * (c + 0.0245786) - 0.000090537) / (c * (0.983729 * c + 0.4329510) + 0.238081);
    return clamp(mat3(1.60475, -0.10208, -0.00327, -0.53108, 1.10813, -0.07276, -0.07367, -0.00605, 1.07602) * c, 0.0, 1.0);
}
//DUI_SLOTS
void main() {
    if (u_outline_pass) { o_color = vec4(u_outline_color.rgb * u_outline_color.a, u_outline_color.a); return; }
#ifdef DUI_INPUTS
    // The slots' 3D inputs, in the lights' space (lights::LIGHTS_SKSL): the surface point, its
    // normal facing the viewer and the direction toward the viewer.
    iPosition = (u_field * vec4(v_pos, 1.0)).xyz;
    iNormal = normalize(mat3(u_field) * (gl_FrontFacing ? v_nrm : -v_nrm));
    iViewDirection = normalize(u_eye.w > 0.5 ? (u_field * vec4(u_eye.xyz, 1.0)).xyz - iPosition : mat3(u_field) * u_eye.xyz);
#endif
#ifdef DUI_COLOR
    // The slot's color (premultiplied sRGB, as Skia's) in place of the material's.
    vec4 dui_c = dui_color(v_uv * u_shader_size);
    vec4 c = vec4(pow(dui_c.rgb / max(dui_c.a, 1e-5), vec3(2.2)), dui_c.a);
#else
    vec4 c = u_color;
    // glTF colors are linear; textures are sRGB: light in linear, show in sRGB.
    if (u_textured) { vec4 t = texture(u_texture, v_uv); c *= vec4(pow(t.rgb, vec3(2.2)), t.a); }
#endif
#ifdef DUI_ALPHA
    c.a *= dui_alpha(v_uv * u_shader_size).a;
#endif
#ifdef DUI_CUT
    if (c.a < u_cut) discard;
#endif
    if (u_pick == 3) { o_color = vec4(0.0); return; }
    // A pick (one pixel under a tap), two passes: the surface (its id, signed as the normal's z),
    // the texture coordinate and the normal's x; then the point and the normal's y.
    if (u_pick > 0) {
        vec3 dui_n = normalize(gl_FrontFacing ? v_nrm : -v_nrm);
        o_color = u_pick == 1 ? vec4(dui_n.z < 0.0 ? -u_pick_id : u_pick_id, v_uv, dui_n.x) : vec4(v_pos, dui_n.y);
        return;
    }
    vec3 n = normalize(v_nrm);
    if (!gl_FrontFacing) n = -n;
    float rough = u_rough;
    float metal = u_metal;
    float ao = 1.0;
    vec3 glow = u_emissive;
    if ((u_maps & 1) != 0) n = dui_normal_map(n);
    if ((u_maps & 2) != 0) { vec4 mr = texture(u_mr_map, v_uv); rough *= mr.g; metal *= mr.b; }
    if ((u_maps & 4) != 0) glow *= pow(texture(u_emissive_map, v_uv).rgb, vec3(2.2));
    if ((u_maps & 8) != 0) ao = 1.0 + u_occlusion_strength * (texture(u_occlusion_map, v_uv).r - 1.0);
#ifdef DUI_NORMAL
    n = dui_perturb(n, dui_normal(v_uv * u_shader_size).rgb);
#endif
    float sun = max(dot(n, u_light), 0.0);
    if (u_shadow_count > 0) sun *= dui_light_shadow(-1, (u_field * vec4(v_pos, 1.0)).xyz, normalize(mat3(u_field) * n));
    float sky = 0.5 + 0.5 * n.y;
    vec3 lit;
#ifdef DUI_LIGHTS
    // The app's lights (lights::LIGHTS_SKSL), in their own space.
    vec3 dui_fp = (u_field * vec4(v_pos, 1.0)).xyz;
    vec3 dui_fn = normalize(mat3(u_field) * n);
    vec3 dui_eye = normalize(u_eye.w > 0.5 ? (u_field * vec4(u_eye.xyz, 1.0)).xyz - dui_fp : mat3(u_field) * u_eye.xyz);
    if (u_look == 2) lit = c.rgb;
    else if (u_look == 1) lit = lightToon(dui_fp, dui_fn, c.rgb);
    else {
        // Metal lights little by diffuse light; smooth surfaces mirror the app's sky.
        lit = lightSurface(dui_fp, dui_fn, dui_eye, c.rgb, rough, metal);
        vec3 dui_r = reflect(-dui_eye, dui_fn);
        lit += dui_reflect(mix(iSkyBottom, iSkyTop, 0.5 + 0.5 * dui_r.z), dot(dui_fn, dui_eye), c.rgb, metal, rough) * ao;
    }
#else
    if (u_look == 2) lit = c.rgb;                                  // flat: the color as it is
    else if (u_look == 1) lit = c.rgb * (sun > 0.35 ? 1.0 : 0.62);  // toon: lit and shade, two tones
    else {
        // A key light, a soft fill from the other side, the sky; a highlight as glossy as the
        // material is smooth (glTF roughness 1 = none).
        // Metal (glTF metallic 1): little diffuse light, the sky and the highlight in its own color.
        float fill = max(dot(n, normalize(vec3(-u_light.x, 0.3, -u_light.z))), 0.0);
        lit = c.rgb * ((0.24 + 0.20 * sky) * ao + mix(0.68 * sun + 0.22 * fill, 0.2 * sun, metal));
        float gloss = 1.0 - clamp(rough, 0.0, 1.0);
        if (gloss > 0.01 && sun > 0.0) {
            vec3 v = u_eye.w > 0.5 ? normalize(u_eye.xyz - v_pos) : normalize(u_eye.xyz);
            float s = pow(max(dot(n, normalize(u_light + v)), 0.0), mix(6.0, 90.0, gloss * gloss));
            lit += mix(vec3(1.0), c.rgb, metal) * ((0.55 + 0.45 * metal) * gloss * gloss * s);
        }
        // Smooth surfaces mirror a neutral sky: ground below, light above.
        vec3 v = u_eye.w > 0.5 ? normalize(u_eye.xyz - v_pos) : normalize(u_eye.xyz);
        vec3 r = reflect(-v, n);
        lit += dui_reflect(mix(vec3(0.16), vec3(0.62, 0.66, 0.72), 0.5 + 0.5 * r.y), dot(n, v), c.rgb, metal, rough) * ao;
    }
#endif
    lit = dui_tone(lit + glow);
    if (u_fog != 0 && u_eye.w > 0.5) {
        // Distance fog, after tone mapping as three.js: 1 linear (near, far), 2 exp2 (density).
        float d = length(u_eye.xyz - v_pos);
        float f = u_fog == 1 ? clamp((d - u_fog_range.x) / max(u_fog_range.y - u_fog_range.x, 1e-4), 0.0, 1.0)
                             : 1.0 - exp(-u_fog_range.x * u_fog_range.x * d * d);
        lit = mix(lit, u_fog_color, f);
    }
#ifdef DUI_GLOW
    vec4 dui_g = dui_glow(v_uv * u_shader_size);
    o_color = vec4(min(pow(lit, vec3(1.0 / 2.2)) + dui_g.rgb, vec3(1.0)) * c.a, c.a);
#else
    o_color = vec4(pow(lit, vec3(1.0 / 2.2)) * c.a, c.a);
#endif
}
""";

    const string SkslPrelude = """
#define half float
#define half2 vec2
#define half3 vec3
#define half4 vec4
#define float2 vec2
#define float3 vec3
#define float4 vec4
#define int2 ivec2
#define int3 ivec3
#define int4 ivec4
#define bool2 bvec2
#define bool3 bvec3
#define bool4 bvec4
#define float2x2 mat2
#define float3x3 mat3
#define float4x4 mat4
#define half2x2 mat2
#define half3x3 mat3
#define half4x4 mat4
float saturate(float x) { return clamp(x, 0.0, 1.0); }
vec2 saturate(vec2 x) { return clamp(x, 0.0, 1.0); }
vec3 saturate(vec3 x) { return clamp(x, 0.0, 1.0); }
vec4 saturate(vec4 x) { return clamp(x, 0.0, 1.0); }
uniform vec2 u_shader_size;
// The 3D inputs a slot reads by declaring them as uniforms (`uniform float3 iPosition;`): in 2D they
// stay uniforms the app sets, on a 3D surface they are the point's own (see main).
#define DUI_INPUTS
vec3 iPosition;
vec3 iNormal;
vec3 iViewDirection;
// SkSL `child.eval(p)`: p in the image's pixels, y down, clamped to its edge, linear, premultiplied.
vec4 dui_eval(sampler2D s, vec2 p) {
    vec2 size = max(vec2(textureSize(s, 0)), vec2(1.0));
    vec4 t = texture(s, clamp(p, vec2(0.5), size - 0.5) / size);
    return vec4(t.rgb * t.a, t.a);
}
""";


    /// <summary>
    /// <paramref name="source"/> (VS or FS) with these slots: the SkSL prelude, their uniforms declared once, each slot's
    /// function, <c>DUI_&lt;SLOT&gt;</c> defined for each; the uniforms it declares go into <paramref name="decls"/>.
    /// </summary>
    static string WithSlots(string source, Slots slots, Slot[] stage, bool lights, bool cut, List<Decl> decls)
    {
        var used = stage.Where(s => slots[s] != null).ToArray();
        if (used.Length == 0 && !lights && !cut)
            return source;
        var own = new List<Decl>();
        var code = new StringBuilder();
        foreach (var slot in used)
            code.Append(Shaders3D.SlotCode(slot, slots[slot], own));
        if (lights)
        {
            // The library's shadow hook (1 in 2D) reads this surface's shadow maps.
            var library = Lights.Sksl.Replace(Lights.ShadowHook,
                "float lightShadow(int i, float3 position) { return dui_light_shadow(i, position, normalize(mat3(u_field) * v_nrm)); }");
            code.Append(Shaders3D.LibraryCode(library, own));
        }
        var insert = new StringBuilder();
        foreach (var slot in used)
            insert.Append("#define DUI_").Append(slot.Name().ToUpperInvariant()).Append('\n');
        if (lights)
            insert.Append("#define DUI_LIGHTS\n");
        if (cut)
            insert.Append("#define DUI_CUT\n");
        insert.Append(SkslPrelude).Append('\n');
        var seen = new HashSet<string>();
        own.RemoveAll(d => !seen.Add(d.Name));
        insert.Append(Shaders3D.GlslDeclarations(own));
        insert.Append(code);
        foreach (var d in own)
            if (!decls.Any(e => e.Name == d.Name))
                decls.Add(d);
        // The hook's line (whatever line ends the file was saved with) gives way to the slots.
        source = source.Replace("precision mediump float;", "precision highp float;");
        var at = source.IndexOf("//DUI_SLOTS", StringComparison.Ordinal);
        var end = source.IndexOf('\n', at) + 1;
        return source[..at] + insert + source[end..];
    }

    static readonly Slot[] VertexSlots = { Slot.Movement };
    static readonly Slot[] FragmentSlots = { Slot.Color, Slot.Alpha, Slot.Normal, Slot.Glow };

    /// <summary>The GL ES vertex and fragment texts of these slots (none: the plain program), and the uniforms the slots declare.</summary>
    internal static (string Vs, string Fs, List<Decl> Decls) SlotTexts(Slots slots)
    {
        var decls = new List<Decl>();
        var vs = WithSlots(Vs, slots, VertexSlots, false, false, decls);
        var fs = WithSlots(Fs, slots, FragmentSlots, slots.Lit, slots.Cut, decls);
        return (vs, fs, decls);
    }

    static readonly Vector3 Light = Shadows3D.OwnLight;

    /// <summary>
    /// Where the light's highlight is seen from, for the shader: the eye as a point (w = 1) for a perspective camera,
    /// else the direction toward the viewer (w = 0, orthographic: SkiaScene3D). The same rule as DrawnUI for Rust.
    /// </summary>
    internal static Vector4 Eye(in Matrix4x4 viewProj)
    {
        if (!Matrix4x4.Invert(viewProj, out var inverse))
            return new Vector4(0, 0, 1, 0);
        var e = Vector4.Transform(new Vector4(0, 0, 1, 0), inverse);
        if (MathF.Abs(e.W) > 1e-6f)
            return new Vector4(e.X / e.W, e.Y / e.W, e.Z / e.W, 1);
        var toward = new Vector3(-e.X, -e.Y, -e.Z);
        return new Vector4(toward.LengthSquared() > 0 ? Vector3.Normalize(toward) : Vector3.UnitZ, 0);
    }

#if !(IOS || MACCATALYST)
    // Apple heads draw with Metal only (MetalRenderer3D): no GL code is compiled there, so the app links no OpenGLES
    // (Mac Catalyst has none).
    const uint ARRAY_BUFFER = 0x8892, ELEMENT_ARRAY_BUFFER = 0x8893, STATIC_DRAW = 0x88E4, DYNAMIC_DRAW = 0x88E8;
    const uint FLOAT = 0x1406, UNSIGNED_BYTE = 0x1401, UNSIGNED_INT = 0x1405;
    const uint TEXTURE_2D = 0x0DE1, RGBA = 0x1908, RGBA8 = 0x8058, DEPTH_COMPONENT = 0x1902;
    const uint FRAMEBUFFER = 0x8D40, RENDERBUFFER = 0x8D41, COLOR_ATTACHMENT0 = 0x8CE0, DEPTH_ATTACHMENT = 0x8D00, DEPTH_COMPONENT24 = 0x81A6;
    const uint DEPTH_TEST = 0x0B71, CULL_FACE = 0x0B44, BLEND = 0x0BE2, SCISSOR_TEST = 0x0C11, STENCIL_TEST = 0x0B90, POLYGON_OFFSET_FILL = 0x8037;
    const uint TRIANGLES = 0x0004, TRIANGLE_FAN = 0x0006, LESS = 0x0201, LEQUAL = 0x0203, BACK = 0x0405, FRONT = 0x0404, CCW = 0x0901;
    const uint ONE = 1, ONE_MINUS_SRC_ALPHA = 0x0303, TEXTURE0 = 0x84C0, UNPACK_ALIGNMENT = 0x0CF5;
    const uint COLOR_BUFFER_BIT = 0x4000, DEPTH_BUFFER_BIT = 0x0100;
    const uint TEXTURE_MIN_FILTER = 0x2801, TEXTURE_MAG_FILTER = 0x2800, TEXTURE_WRAP_S = 0x2802, TEXTURE_WRAP_T = 0x2803, CLAMP_TO_EDGE = 0x812F;
    const uint LINEAR = 0x2601, LINEAR_MIPMAP_LINEAR = 0x2703, TEXTURE_COMPARE_MODE = 0x884C, COMPARE_REF_TO_TEXTURE = 0x884E, TEXTURE_COMPARE_FUNC = 0x884D;
    const uint READ_FRAMEBUFFER = 0x8CA8, DRAW_FRAMEBUFFER = 0x8CA9, NEAREST = 0x2600, MAX_SAMPLES = 0x8D57;
    const uint VERTEX_SHADER = 0x8B31, FRAGMENT_SHADER = 0x8B30, COMPILE_STATUS = 0x8B81, LINK_STATUS = 0x8B82;

    /// <summary>The first texture unit of a material's maps: normal, metallic-roughness, emissive, occlusion.</summary>
    // ponytail: below ShadowUnit, above the slots' children while a slot reads at most 7 images.
    const uint MapUnit = 10;

    /// <summary>The first texture unit of the shadow maps: above the material's, the slots' children and iMaterialImage.</summary>
    const uint ShadowUnit = 14;

    struct Uniforms
    {
        public int Model, ViewProj, Joints, Skinned, Color, Textured, Texture, Light, Rough, Cut, Eye, Look, Tone, Exposure, Fog, FogColor, FogRange;
        public int Outline, Viewport, OutlinePass, OutlineColor, Field, Pick, Material, MaterialImage, MaterialImageResolution, Mouse;
        public int ShadowCount, ShadowVp, ShadowLight, ShadowBias, ShadowSoft, Shadow0, Shadow1;
        public int Maps, NormalMap, NormalScale, MrMap, Metal, Emissive, EmissiveMap, OcclusionMap, OcclusionStrength;
    }

    /// <summary>One program: the plain one (no slots) or one set of SkSL slots, and where its SkSL's inputs are (-1: not declared).</summary>
    sealed class Program3D
    {
        public uint Id, Vs, Fs;
        public bool Ready;
        /// <summary>Why it did not compile; null = it did (or is not built yet).</summary>
        public string Error;
        public List<Decl> Decls;
        public Uniforms U;
        public int Size, Time, Resolution, ImageResolution, Offset;
        public (string Name, int At, int Components, bool Ints, int Length)[] Values = Array.Empty<(string, int, int, bool, int)>();
        public (string Name, int At)[] Children = Array.Empty<(string, int)>();
        /// <summary>An alpha slot: its surfaces go to the blended pass.</summary>
        public bool Blend;
        /// <summary>The run that last wrote its per-run uniforms.</summary>
        public int Primed;
        // The values its per-surface uniforms hold now: written again only when they change (a crowd of one model
        // repeats the same materials object after object, and each write is a call into the driver).
        public Vector4 LastColor = new(float.NaN);
        public float LastRough = float.NaN, LastCut = float.NaN, LastNormalScale = float.NaN, LastMetal = float.NaN, LastOcclusion = float.NaN;
        public int LastMaps = int.MinValue, LastMaterial = int.MinValue;
        public Vector3 LastEmissive = new(float.NaN);
    }

    /// <summary>One model on the GPU: per mesh, per primitive its vertex array and index count; its textures.</summary>
    sealed class GpuModel
    {
        public uint[][] Vaos;
        public int[][] Counts;
        public uint[] Textures;
    }

    /// <summary>One renderer per GL context: two canvases (each with its own context, maybe its own thread) never share GL objects.</summary>
    static readonly ConditionalWeakTable<GRContext, Renderer3D> Renderers = new();

    /// <summary>Programs by their slots; <see cref="Slots.Empty"/> = the plain one.</summary>
    readonly Dictionary<Slots, Program3D> _programs = new();
    bool _ready;
    /// <summary>The most samples per pixel this context offers (GL_MAX_SAMPLES).</summary>
    int _maxSamples = 1;
    /// <summary>The sampler the slots' children read through (linear, clamped), as 2D effects sample.</summary>
    uint _childSampler;
    /// <summary>A 1 x 1 depth texture on the shadow units of surfaces drawn without shadows.</summary>
    uint _noShadow;
    /// <summary>The floor showing the shadows: its program, vertex array and buffer.</summary>
    uint _groundProgram, _groundVao, _groundVbo;
    Uniforms _groundU;
    int _groundToWorld, _groundDarkness;
    /// <summary>1 x 1 textures of a color (sRGB), for iMaterialImage on surfaces without a texture.</summary>
    readonly Dictionary<uint, uint> _colorTextures = new();
    int _run;

    // ponytail: a model whose scene is gone keeps its GL buffers until the context goes; delete them when apps load
    // and drop many different models.
    readonly ConditionalWeakTable<Scene3D, GpuModel> _models = new();

    /// <summary>A texture of an image put on a material from code (<see cref="Texture3D"/>).</summary>
    sealed class GpuImage
    {
        public uint Texture;
    }

    // ponytail: like models, the texture of an image that is gone is deleted only when the context goes.
    /// <summary>Images put on materials from code, by their pixels: uploaded once per context.</summary>
    readonly ConditionalWeakTable<Image3D, GpuImage> _images = new();

    /// <summary>Targets of disposed controls, deleted at the next draw (on the GL thread, context current).</summary>
    readonly List<RenderTarget> _released = new();

    readonly Matrix4x4[] _joints = new Matrix4x4[MaxJoints];
    readonly Matrix4x4[] _shadowVp = new Matrix4x4[Shadows3D.MaxCasters];
    readonly int[] _shadowLight = new int[Shadows3D.MaxCasters];
    readonly float[] _shadowBias = new float[Shadows3D.MaxCasters];

    /// <summary>GL state set during one draw, 0 = not set yet (Skia's state is unknown after it ran).</summary>
    struct DrawState
    {
        /// <summary>1 = cull on, 2 = off.</summary>
        public int Cull;
        /// <summary>The texture bound on unit 0 + 1.</summary>
        public uint Texture;
        /// <summary>1 = skinned, 2 = not.</summary>
        public int Skinned;
    }

    DrawState _state;
#endif

    /// <summary>
    /// Frees a control's GPU images now, because its canvas left the screen (its window closed). On Vulkan they are
    /// destroyed at once; on Metal released at once (as <see cref="Release"/>); GL objects belong to the view's GL
    /// context and go with it, anything left is deleted at that context's next draw.
    /// </summary>
    public static void ReleaseNow(RenderTarget target)
    {
        if (target == null)
            return;
#if ANDROID
        if (target.Native != null)
        {
            VulkanRenderer3D.ReleaseNow(target);
            return;
        }
#endif
        Release(target);
    }

    /// <summary>Frees a control's texture and buffers at the next draw.</summary>
    public static void Release(RenderTarget target)
    {
        if (target == null)
            return;
#if ANDROID
        if (target.Native != null)
        {
            VulkanRenderer3D.Release(target);
            return;
        }
#elif IOS || MACCATALYST
        if (target.Native != null)
        {
            MetalRenderer3D.Release(target);
            return;
        }
#endif
        target.Image?.Dispose();
        target.Image = null;
#if !(IOS || MACCATALYST)
        // Its GL objects are deleted by the renderer of the context that made them, at its next draw.
        if (target.Context is GRContext gr && Renderers.TryGetValue(gr, out var owner))
            lock (owner._released)
                owner._released.Add(target);
#endif
    }

#if IOS || MACCATALYST
    /// <summary>Metal compiles its pipeline at the first draw: nothing to start ahead.</summary>
    internal static bool StartProgram(GRContext gr) => false;

    /// <summary>Metal: slots are not drawn yet.</summary>
    internal static bool PrepareSlots(GRContext gr, Slots slots) => false;

    internal static string SlotsError(GRContext gr, Slots slots) => null;

    internal static string BuildSlots(GRContext gr, Slots slots) => null;
#else
    static uint Shader(uint kind, string source)
    {
        var s = Gl.glCreateShader(kind);
        // Desktop OpenGL compiles the same program as GLSL 330 core (precision qualifiers are accepted and ignored there).
        if (Gl.Desktop)
            source = source.Replace("#version 300 es", "#version 330 core");
        var bytes = Encoding.UTF8.GetBytes(source);
        fixed (byte* p = bytes)
        {
            var ptr = p;
            var len = bytes.Length;
            Gl.glShaderSource(s, 1, &ptr, &len);
        }
        Gl.glCompileShader(s);
        return s;
    }

    /// <summary>A shader's compile log when it failed, null when it compiled; the first status query waits for the compile to end.</summary>
    static string Failed(uint s)
    {
        int ok;
        Gl.glGetShaderiv(s, COMPILE_STATUS, &ok);
        if (ok != 0)
            return null;
        var log = new byte[4096];
        int n;
        fixed (byte* p = log)
            Gl.glGetShaderInfoLog(s, log.Length, &n, p);
        return Encoding.UTF8.GetString(log, 0, Math.Max(0, n)).Trim();
    }

    static int Location(uint program, string name)
    {
        var bytes = Encoding.UTF8.GetBytes(name + "\0");
        fixed (byte* p = bytes)
            return Gl.glGetUniformLocation(program, p);
    }

    // A uniform written only when its value changes; NaN / MinValue = never written.
    static void Uniform(int at, ref float last, float value)
    {
        if (at < 0 || last == value)
            return;
        last = value;
        Gl.glUniform1f(at, value);
    }

    static void Uniform(int at, ref int last, int value)
    {
        if (at < 0 || last == value)
            return;
        last = value;
        Gl.glUniform1i(at, value);
    }

    static void Uniform(int at, ref Vector3 last, Vector3 value)
    {
        if (at < 0 || last == value)
            return;
        last = value;
        Gl.glUniform3fv(at, 1, (float*)&value);
    }

    static void Uniform(int at, ref Vector4 last, Vector4 value)
    {
        if (at < 0 || last == value)
            return;
        last = value;
        Gl.glUniform4fv(at, 1, (float*)&value);
    }

    static uint Link(string vs, string fs, out uint v, out uint f)
    {
        v = Shader(VERTEX_SHADER, vs);
        f = Shader(FRAGMENT_SHADER, fs);
        var program = Gl.glCreateProgram();
        Gl.glAttachShader(program, v);
        Gl.glAttachShader(program, f);
        Gl.glLinkProgram(program);
        return program;
    }

    /// <summary>
    /// Starts compiling and linking the program of these slots without asking for its status: the driver (Chrome's GPU
    /// process on the web) does the work in parallel and the first draw finds it done.
    /// </summary>
    Program3D Start(Slots slots)
    {
        if (_programs.TryGetValue(slots, out var program))
            return program;
        var (vs, fs, decls) = SlotTexts(slots);
        program = new Program3D { Decls = decls, Blend = slots[Slot.Alpha] != null };
        program.Id = Link(vs, fs, out program.Vs, out program.Fs);
        _programs[slots] = program;
        return program;
    }

    /// <summary>The program of these slots, built and its uniforms looked up (waits for the compile the first time).</summary>
    Program3D Get(Slots slots)
    {
        var p = Start(slots ?? Slots.Empty);
        if (p.Ready)
            return p;
        p.Ready = true;
        int ok;
        Gl.glGetProgramiv(p.Id, LINK_STATUS, &ok);
        if (ok == 0)
        {
            p.Error = Failed(p.Vs) ?? Failed(p.Fs) ?? "the program did not link";
            Super.Log($"[SkiaModel3D] shader: {p.Error}");
            return p;
        }
        p.U = Locations(p.Id);
        int Loc(string name) => Location(p.Id, name);
        p.Size = Loc("u_shader_size");
        p.Time = Loc("iTime");
        p.Resolution = Loc("iResolution");
        p.ImageResolution = Loc("iImageResolution");
        p.Offset = Loc("iOffset");
        var standard = new[] { "iTime", "iResolution", "iImageResolution", "iOffset", "iMouse", "iPosition", "iNormal", "iViewDirection", "iMaterialIndex", "iMaterialImageResolution" };
        p.Values = p.Decls.Where(d => !standard.Contains(d.Name) && Shaders3D.Kind(d.Type) != null)
            .Select(d =>
            {
                var kind = Shaders3D.Kind(d.Type).Value;
                return (d.Name, Loc(d.Name), kind.Components, kind.Ints, int.TryParse(d.Array.Trim('[', ']'), out var n) ? n : 1);
            }).ToArray();
        p.Children = p.Decls.Where(d => d.Type == "shader").Select(d => (d.Name, Loc(d.Name))).ToArray();
        return p;
    }

    static Uniforms Locations(uint program)
    {
        int Loc(string name) => Location(program, name);
        return new Uniforms
        {
            Model = Loc("u_model"),
            ViewProj = Loc("u_view_proj"),
            Joints = Loc("u_joints"),
            Skinned = Loc("u_skinned"),
            Color = Loc("u_color"),
            Textured = Loc("u_textured"),
            Texture = Loc("u_texture"),
            Light = Loc("u_light"),
            Rough = Loc("u_rough"),
            Cut = Loc("u_cut"),
            Eye = Loc("u_eye"),
            Look = Loc("u_look"),
            Tone = Loc("u_tone"),
            Exposure = Loc("u_exposure"),
            Fog = Loc("u_fog"),
            FogColor = Loc("u_fog_color"),
            FogRange = Loc("u_fog_range"),
            Outline = Loc("u_outline"),
            Viewport = Loc("u_viewport"),
            OutlinePass = Loc("u_outline_pass"),
            OutlineColor = Loc("u_outline_color"),
            Field = Loc("u_field"),
            Pick = Loc("u_pick"),
            Material = Loc("iMaterialIndex"),
            MaterialImage = Loc("iMaterialImage"),
            MaterialImageResolution = Loc("iMaterialImageResolution"),
            Mouse = Loc("iMouse"),
            ShadowCount = Loc("u_shadow_count"),
            ShadowVp = Loc("u_shadow_vp"),
            ShadowLight = Loc("u_shadow_light"),
            ShadowBias = Loc("u_shadow_bias"),
            ShadowSoft = Loc("u_shadow_soft"),
            Shadow0 = Loc("u_shadow0"),
            Shadow1 = Loc("u_shadow1"),
            Maps = Loc("u_maps"),
            NormalMap = Loc("u_normal_map"),
            NormalScale = Loc("u_normal_scale"),
            MrMap = Loc("u_mr_map"),
            Metal = Loc("u_metal"),
            Emissive = Loc("u_emissive"),
            EmissiveMap = Loc("u_emissive_map"),
            OcclusionMap = Loc("u_occlusion_map"),
            OcclusionStrength = Loc("u_occlusion_strength"),
        };
    }

    /// <summary>
    /// Starts the plain program on this context ahead of the first 3D draw (GL only), called after a frame once a 3D
    /// control is on the canvas (<see cref="Prefetch3D"/>); true when it started just now.
    /// </summary>
    internal static bool StartProgram(GRContext gr) => PrepareSlots(gr, Slots.Empty);

    /// <summary>Starts the program of these slots on this context ahead of the frame that first draws it; true when it started just now.</summary>
    internal static bool PrepareSlots(GRContext gr, Slots slots)
    {
        if (gr?.Backend != GRBackend.OpenGL)
            return false;
        var renderer = Renderers.GetValue(gr, _ => new Renderer3D());
        if (renderer._programs.ContainsKey(slots))
            return false;
        renderer.Start(slots);
        return true;
    }

    /// <summary>Builds the program of these slots on this context now (waits for its compile); why it failed, null when it compiled.</summary>
    internal static string BuildSlots(GRContext gr, Slots slots) =>
        gr?.Backend == GRBackend.OpenGL ? Renderers.GetValue(gr, _ => new Renderer3D()).Get(slots).Error : null;

    /// <summary>Why the program of these slots did not compile on this context; null when it did or is not built yet.</summary>
    internal static string SlotsError(GRContext gr, Slots slots) =>
        gr != null && Renderers.TryGetValue(gr, out var r) && r._programs.TryGetValue(slots, out var p) && p.Ready ? p.Error : null;

    /// <summary>The context's own objects, made at the first draw.</summary>
    void FirstDraw()
    {
        _ready = true;
        int max;
        Gl.glGetIntegerv(MAX_SAMPLES, &max);
        _maxSamples = Math.Max(1, max);
        uint sampler;
        Gl.glGenSamplers(1, &sampler);
        Gl.glSamplerParameteri(sampler, TEXTURE_MIN_FILTER, (int)LINEAR);
        Gl.glSamplerParameteri(sampler, TEXTURE_MAG_FILTER, (int)LINEAR);
        Gl.glSamplerParameteri(sampler, TEXTURE_WRAP_S, (int)CLAMP_TO_EDGE);
        Gl.glSamplerParameteri(sampler, TEXTURE_WRAP_T, (int)CLAMP_TO_EDGE);
        _childSampler = sampler;
        _noShadow = DepthTexture(1);
    }

    void GroundProgram()
    {
        _groundProgram = Link(GroundVs, GroundFs, out var vs, out var fs);
        int ok;
        Gl.glGetProgramiv(_groundProgram, LINK_STATUS, &ok);
        if (ok == 0)
            Super.Log($"[SkiaModel3D] shader: {Failed(vs) ?? Failed(fs) ?? "the ground program did not link"}");
        _groundU = Locations(_groundProgram);
        _groundToWorld = Location(_groundProgram, "u_ground_to_world");
        _groundDarkness = Location(_groundProgram, "u_ground");
        uint id;
        Gl.glGenVertexArrays(1, &id);
        _groundVao = id;
        Gl.glGenBuffers(1, &id);
        _groundVbo = id;
        Gl.glBindVertexArray(_groundVao);
        Gl.glBindBuffer(ARRAY_BUFFER, _groundVbo);
        Gl.glEnableVertexAttribArray(0);
        Gl.glVertexAttribPointer(0, 3, FLOAT, 0, 12, 0);
        Gl.glBindVertexArray(0);
        Gl.glBindBuffer(ARRAY_BUFFER, 0);
    }

    /// <summary>A square depth texture that texture() compares (sampler2DShadow, linear: a 2 x 2 comparison per read); unbound again after.</summary>
    static uint DepthTexture(int size)
    {
        uint depth;
        Gl.glGenTextures(1, &depth);
        Gl.glBindTexture(TEXTURE_2D, depth);
        Gl.glTexImage2D(TEXTURE_2D, 0, (int)DEPTH_COMPONENT24, size, size, 0, DEPTH_COMPONENT, UNSIGNED_INT, null);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MIN_FILTER, (int)LINEAR);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MAG_FILTER, (int)LINEAR);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_WRAP_S, (int)CLAMP_TO_EDGE);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_WRAP_T, (int)CLAMP_TO_EDGE);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_COMPARE_MODE, (int)COMPARE_REF_TO_TEXTURE);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_COMPARE_FUNC, (int)LEQUAL);
        Gl.glBindTexture(TEXTURE_2D, 0);
        return depth;
    }

    /// <summary>A depth map and the frame drawing into it (depth only); the frame is left bound.</summary>
    static (uint Frame, uint Depth) ShadowMap(int size)
    {
        var depth = DepthTexture(size);
        uint frame;
        Gl.glGenFramebuffers(1, &frame);
        Gl.glBindFramebuffer(FRAMEBUFFER, frame);
        Gl.glFramebufferTexture2D(FRAMEBUFFER, DEPTH_ATTACHMENT, TEXTURE_2D, depth, 0);
        // Depth only: no color to draw into (desktop GL calls a frame without one incomplete otherwise).
        uint none = 0;
        Gl.glDrawBuffers(1, &none);
        return (frame, depth);
    }

    static uint Buffer<T>(uint target, T[] data) where T : unmanaged
    {
        uint b;
        Gl.glGenBuffers(1, &b);
        Gl.glBindBuffer(target, b);
        fixed (T* p = data)
            Gl.glBufferData(target, data.Length * sizeof(T), p, STATIC_DRAW);
        return b;
    }

    static void Attribute<T>(uint index, T[] data, int size) where T : unmanaged
    {
        if (data == null || data.Length == 0)
            return;
        Buffer(ARRAY_BUFFER, data);
        Gl.glEnableVertexAttribArray(index);
        Gl.glVertexAttribPointer(index, size, FLOAT, 0, 0, 0);
    }

    /// <summary>One RGBA image as a mipmapped texture.</summary>
    static uint Texture(Image3D image)
    {
        Gl.glPixelStorei(UNPACK_ALIGNMENT, 4);
        uint t;
        Gl.glGenTextures(1, &t);
        Gl.glBindTexture(TEXTURE_2D, t);
        fixed (byte* p = image.Rgba)
            Gl.glTexImage2D(TEXTURE_2D, 0, (int)RGBA8, image.Width, image.Height, 0, RGBA, UNSIGNED_BYTE, p);
        Gl.glGenerateMipmap(TEXTURE_2D);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MIN_FILTER, (int)LINEAR_MIPMAP_LINEAR);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MAG_FILTER, (int)LINEAR);
        // Text and fine lines on a surface at an angle (a tilted card) stay sharp.
        var most = Anisotropy();
        if (most > 1)
            Gl.glTexParameteri(TEXTURE_2D, 0x84FE, most); // TEXTURE_MAX_ANISOTROPY_EXT (whole samples)
        return t;
    }

    static int _anisotropy = -1;

    /// <summary>
    /// How sharp a texture stays seen at a slant (anisotropic filtering, up to 8 samples); 0 when the GPU has no such
    /// filtering (the query then leaves 0). Asked once. The same as DrawnUI for Rust.
    /// </summary>
    static int Anisotropy()
    {
        if (_anisotropy >= 0)
            return _anisotropy;
        // ponytail: asked without reading the extension list (that needs another GL import on the web heads); a GPU
        // without the extension answers nothing and the texture keeps plain trilinear filtering.
        int max = 0;
        Gl.glGetIntegerv(0x84FF, &max); // MAX_TEXTURE_MAX_ANISOTROPY_EXT
        _anisotropy = Math.Clamp(max, 0, 8);
        return _anisotropy;
    }

    /// <summary>The texture of an image put on a material or given to a slot, uploaded the first time it is drawn in this context.</summary>
    uint ImageTexture(Image3D image)
    {
        if (!_images.TryGetValue(image, out var gpu))
        {
            gpu = new GpuImage { Texture = Texture(image) };
            _images.AddOrUpdate(image, gpu);
        }
        return gpu.Texture;
    }

    /// <summary>A linear color as 8-bit sRGB (how images are stored), alpha as it is, packed RGBA.</summary>
    static uint Srgb8(Vector4 c)
    {
        static uint E(float v) => (uint)MathF.Round(MathF.Pow(Math.Clamp(v, 0, 1), 1 / 2.2f) * 255);
        return E(c.X) | E(c.Y) << 8 | E(c.Z) << 16 | (uint)MathF.Round(Math.Clamp(c.W, 0, 1) * 255) << 24;
    }

    /// <summary>A 1 x 1 texture of this color (sRGB), made the first time.</summary>
    uint ColorTexture(Vector4 color)
    {
        var key = Srgb8(color);
        if (!_colorTextures.TryGetValue(key, out var t))
        {
            var rgba = BitConverter.GetBytes(key);
            t = Texture(new Image3D { Rgba = rgba, Width = 1, Height = 1 });
            _colorTextures[key] = t;
        }
        return t;
    }

    static GpuModel Upload(Scene3D scene)
    {
        var model = new GpuModel { Textures = new uint[scene.Images.Length], Vaos = new uint[scene.Meshes.Length][], Counts = new int[scene.Meshes.Length][] };
        for (var i = 0; i < scene.Images.Length; i++)
            model.Textures[i] = Texture(scene.Images[i]);
        for (var m = 0; m < scene.Meshes.Length; m++)
        {
            var primitives = scene.Meshes[m];
            model.Vaos[m] = new uint[primitives.Length];
            model.Counts[m] = new int[primitives.Length];
            for (var k = 0; k < primitives.Length; k++)
            {
                var p = primitives[k];
                uint vao;
                Gl.glGenVertexArrays(1, &vao);
                Gl.glBindVertexArray(vao);
                Attribute(0, p.Positions, 3);
                Attribute(1, p.Normals, 3);
                Attribute(2, p.Uvs, 2);
                Attribute(3, p.Joints, 4);
                Attribute(4, p.Weights, 4);
                Attribute(5, p.OutlineDirections(), 3);
                Attribute(6, p.Tangents, 4);
                Buffer(ELEMENT_ARRAY_BUFFER, p.Indices);
                Gl.glBindVertexArray(0);
                model.Vaos[m][k] = vao;
                model.Counts[m][k] = p.Indices.Length;
            }
        }
        return model;
    }

    GpuModel Model(Scene3D scene)
    {
        if (!_models.TryGetValue(scene, out var model))
        {
            model = Upload(scene);
            _models.AddOrUpdate(scene, model);
        }
        return model;
    }

    void EnsureTarget(GRContext gr, RenderTarget target, int w, int h, int samplesWanted)
    {
        if (target.Context != gr)
        {
            // A new context: the old objects are left to the old one (deleted there, or gone with it).
            if (target.Context is GRContext old && Renderers.TryGetValue(old, out var owner))
                lock (owner._released)
                    owner._released.Add(new RenderTarget { Context = old, Frame = target.Frame, Color = target.Color, Depth = target.Depth, MsaaFrame = target.MsaaFrame, MsaaColor = target.MsaaColor, ShadowFrames = target.ShadowFrames, ShadowDepths = target.ShadowDepths });
            target.MsaaFrame = target.MsaaColor = 0;
            target.ShadowFrames = target.ShadowDepths = null;
            target.ShadowMapSize = 0;
            target.ShadowKey = null;
            target.Image?.Dispose();
            target.Image = null;
            target.Context = gr;
            uint id;
            Gl.glGenFramebuffers(1, &id);
            target.Frame = id;
            Gl.glGenTextures(1, &id);
            target.Color = id;
            Gl.glGenRenderbuffers(1, &id);
            target.Depth = id;
            target.Width = target.Height = 0;
        }
        var samples = samplesWanted > 1 ? Math.Max(1, Math3D.MsaaSamples(_maxSamples)) : 1;
        if (target.Width == w && target.Height == h && target.Samples == samples && target.Image != null)
            return;
        target.Image?.Dispose();
        target.Image = null;
        Gl.glBindTexture(TEXTURE_2D, target.Color);
        Gl.glTexImage2D(TEXTURE_2D, 0, (int)RGBA8, w, h, 0, RGBA, UNSIGNED_BYTE, null);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MIN_FILTER, (int)LINEAR);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MAG_FILTER, (int)LINEAR);
        Gl.glBindRenderbuffer(RENDERBUFFER, target.Depth);
        Gl.glBindFramebuffer(FRAMEBUFFER, target.Frame);
        Gl.glFramebufferTexture2D(FRAMEBUFFER, COLOR_ATTACHMENT0, TEXTURE_2D, target.Color, 0);
        if (samples > 1)
        {
            // Smooth edges: drawn into a multisampled color and depth, then resolved into the texture.
            uint id;
            if (target.MsaaFrame == 0)
            {
                Gl.glGenFramebuffers(1, &id);
                target.MsaaFrame = id;
                Gl.glGenRenderbuffers(1, &id);
                target.MsaaColor = id;
            }
            Gl.glRenderbufferStorageMultisample(RENDERBUFFER, samples, DEPTH_COMPONENT24, w, h);
            Gl.glFramebufferRenderbuffer(FRAMEBUFFER, DEPTH_ATTACHMENT, RENDERBUFFER, 0);
            Gl.glBindRenderbuffer(RENDERBUFFER, target.MsaaColor);
            Gl.glRenderbufferStorageMultisample(RENDERBUFFER, samples, RGBA8, w, h);
            Gl.glBindFramebuffer(FRAMEBUFFER, target.MsaaFrame);
            Gl.glFramebufferRenderbuffer(FRAMEBUFFER, COLOR_ATTACHMENT0, RENDERBUFFER, target.MsaaColor);
            Gl.glFramebufferRenderbuffer(FRAMEBUFFER, DEPTH_ATTACHMENT, RENDERBUFFER, target.Depth);
        }
        else
        {
            if (target.MsaaFrame != 0)
            {
                // Smooth edges turned off: the multisampled buffers go.
                uint id = target.MsaaFrame;
                Gl.glDeleteFramebuffers(1, &id);
                id = target.MsaaColor;
                Gl.glDeleteRenderbuffers(1, &id);
                target.MsaaFrame = target.MsaaColor = 0;
            }
            Gl.glRenderbufferStorage(RENDERBUFFER, DEPTH_COMPONENT24, w, h);
            Gl.glFramebufferRenderbuffer(FRAMEBUFFER, DEPTH_ATTACHMENT, RENDERBUFFER, target.Depth);
        }
        target.Width = w;
        target.Height = h;
        target.Samples = samples;
        // The texture keeps its identity: one image wraps it until the next resize. The frame is imported bottom-left.
        using var backend = new GRBackendTexture(w, h, false, new GRGlTextureInfo(TEXTURE_2D, target.Color, RGBA8));
        target.Image = SKImage.FromTexture(gr, backend, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888, SKAlphaType.Premul);
    }

    static void DeleteShadowMaps(RenderTarget t)
    {
        if (t.ShadowFrames == null)
            return;
        for (var i = 0; i < t.ShadowFrames.Length; i++)
        {
            uint id = t.ShadowFrames[i];
            Gl.glDeleteFramebuffers(1, &id);
            id = t.ShadowDepths[i];
            Gl.glDeleteTextures(1, &id);
        }
        t.ShadowFrames = t.ShadowDepths = null;
    }

    void DeleteReleased(GRContext gr)
    {
        lock (_released)
        {
            foreach (var t in _released)
            {
                if (t.Context != gr)
                    continue;
                uint id = t.Frame;
                Gl.glDeleteFramebuffers(1, &id);
                id = t.Color;
                Gl.glDeleteTextures(1, &id);
                id = t.Depth;
                Gl.glDeleteRenderbuffers(1, &id);
                if (t.MsaaFrame != 0)
                {
                    id = t.MsaaFrame;
                    Gl.glDeleteFramebuffers(1, &id);
                    id = t.MsaaColor;
                    Gl.glDeleteRenderbuffers(1, &id);
                }
                DeleteShadowMaps(t);
            }
            _released.Clear();
        }
    }

    /// <summary>What the depth maps show: the lights' matrices, and per object its scene, the places of its nodes and what is hidden.</summary>
    static long ShadowKey(Caster[] casters, RenderItem[] items, int count)
    {
        var h = new HashCode();
        void Matrix(in Matrix4x4 m)
        {
            h.Add(m.M11); h.Add(m.M12); h.Add(m.M13); h.Add(m.M14);
            h.Add(m.M21); h.Add(m.M22); h.Add(m.M23); h.Add(m.M24);
            h.Add(m.M31); h.Add(m.M32); h.Add(m.M33); h.Add(m.M34);
            h.Add(m.M41); h.Add(m.M42); h.Add(m.M43); h.Add(m.M44);
        }
        foreach (var c in casters)
            Matrix(c.ViewProj);
        for (var o = 0; o < count; o++)
        {
            var item = items[o];
            h.Add(RuntimeHelpers.GetHashCode(item.Scene));
            foreach (var m in item.Pose)
                Matrix(m);
            foreach (var hidden in item.Hidden)
                h.Add(hidden);
            if (item.Materials != null)
                foreach (var m in item.Materials)
                    h.Add(m.Hidden);
        }
        // ponytail: a 32-bit hash; a collision keeps last frame's shadows one frame longer.
        return h.ToHashCode();
    }
#endif

    /// <summary>
    /// Draws the objects into the control's texture in one pass and returns the image Skia shows of it (null when
    /// nothing could be drawn). Skia's GL state is reset after the GL calls.
    /// </summary>
    public static SKImage Draw(DrawnView canvas, GRContext gr, RenderTarget target, RenderItem[] items, int count, in RenderStyle style, in Matrix4x4 viewProj, int w, int h)
    {
        if (gr == null || w <= 0 || h <= 0)
            return null;
        if (gr.Backend != GRBackend.OpenGL)
        {
#if ANDROID
            if (gr.Backend == GRBackend.Vulkan)
                return VulkanRenderer3D.Draw(canvas, gr, target, items, count, style, viewProj, w, h);
#elif IOS || MACCATALYST
            if (gr.Backend == GRBackend.Metal)
                return MetalRenderer3D.Draw(canvas, gr, target, items, count, style, viewProj, w, h);
#endif
            return null;
        }
#if IOS || MACCATALYST
        return null;
    }
#else
#if ANDROID
        if (target.Native != null)
        {
            // The canvas went from Vulkan to GL: the Vulkan objects are left to their device.
            VulkanRenderer3D.Release(target);
            target.Native = null;
        }
#endif
        return Renderers.GetValue(gr, _ => new Renderer3D()).DrawOn(gr, target, items, count, style, viewProj, w, h);
    }

    SKImage DrawOn(GRContext gr, RenderTarget target, RenderItem[] items, int count, in RenderStyle style, in Matrix4x4 viewProj, int w, int h)
    {
        if (!_ready)
            FirstDraw();
        if (_released.Count > 0)
            DeleteReleased(gr);
        var shaders = style.Shaders;
        var slots = shaders?.Slots ?? Slots.Empty;
        // Every program this draw uses, built now (the first time a set of slots is drawn on this context).
        var plain = Get(Slots.Empty);
        var baseProgram = Get(slots);
        if (baseProgram.Error != null)
            baseProgram = plain;
        var units = 0u;
        if (shaders != null)
        {
            units = (uint)shaders.Images.Count;
            foreach (var (_, image) in shaders.Images)
                ImageTexture(image.Pixels);
        }
        for (var o = 0; o < count; o++)
            if (items[o].Materials != null)
                foreach (var m in items[o].Materials)
                {
                    if (m.Image != null)
                        ImageTexture(m.Image.Pixels);
                    if (m.Shaders != null && !m.Shaders.IsEmpty)
                        Get(slots.With(m.Shaders));
                }
        var shadows = style.Shadows;
        var casters = shadows?.Casters ?? Array.Empty<Caster>();
        if (shadows != null && shadows.Ground > 0 && casters.Length > 0 && _groundProgram == 0)
            GroundProgram();
        for (var o = 0; o < count; o++)
            Model(items[o].Scene);
        EnsureTarget(gr, target, w, h, style.Samples);
        var frame = target.MsaaFrame != 0 ? target.MsaaFrame : target.Frame;
        // The slots' children sample through the child sampler on units 1..; a child without an image reads the unit after them (empty).
        var slotted = baseProgram != plain;
        if (!slotted)
            for (var o = 0; o < count && !slotted; o++)
                if (items[o].Materials != null)
                    foreach (var m in items[o].Materials)
                        slotted |= m.Shaders != null && !m.Shaders.IsEmpty;
        var imageSize = shaders?.Size ?? new Vector2(512, 512);
        if (shaders != null)
            foreach (var (name, image) in shaders.Images)
                if (name == "iImage1")
                    imageSize = new Vector2(image.Width, image.Height);

        Gl.glBindFramebuffer(FRAMEBUFFER, frame);
        Gl.glViewport(0, 0, w, h);
        Gl.glDisable(SCISSOR_TEST);
        Gl.glDisable(STENCIL_TEST);
        Gl.glDisable(BLEND);
        Gl.glColorMask(1, 1, 1, 1);
        Gl.glDepthMask(1);
        Gl.glClearColor(0, 0, 0, 0);
        Gl.glClearDepthf(1);
        Gl.glClear(COLOR_BUFFER_BIT | DEPTH_BUFFER_BIT);
        Gl.glEnable(DEPTH_TEST);
        Gl.glDepthFunc(LESS);
        Gl.glFrontFace(CCW);
        Gl.glCullFace(BACK);
        if (slotted)
            for (var k = 0u; k <= units; k++)
            {
                Gl.glActiveTexture(TEXTURE0 + 1 + k);
                Gl.glBindSampler(1 + k, _childSampler);
                Gl.glBindTexture(TEXTURE_2D, k < units ? ImageTexture(shaders.Images[(int)k].Image.Pixels) : 0);
            }
        for (var k = 0u; k < Shadows3D.MaxCasters; k++)
        {
            Gl.glActiveTexture(TEXTURE0 + ShadowUnit + k);
            Gl.glBindSampler(ShadowUnit + k, 0);
            Gl.glBindTexture(TEXTURE_2D, _noShadow);
        }
        for (var k = 0u; k < 4; k++)
            Gl.glBindSampler(MapUnit + k, 0);
        Gl.glActiveTexture(TEXTURE0);
        // Skia samples its images through sampler objects and leaves one bound to the unit: a bound sampler overrides
        // the texture's own filtering, and the pictures on the model came out unfiltered (hard, stepped edges).
        Gl.glBindSampler(0, 0);
        // Joints and weights of a primitive without a skin: no joint moves it; no tangents: the normal map takes its
        // frame from the texture coordinates (generic values, used where its vertex array has no such attribute).
        Gl.glVertexAttrib4f(3, 0, 0, 0, 0);
        Gl.glVertexAttrib4f(4, 1, 0, 0, 0);
        Gl.glVertexAttrib4f(6, 0, 0, 0, 0);
        // the GL state cache starts each draw empty: the last draw ended with culling and blending off
        _state = default;
        var camera = new Pass(this, style, viewProj, Eye(viewProj), w, h, units, imageSize, baseProgram, slots);

        // Shadows first: each casting light's depth map, the objects seen from the light.
        if (casters.Length > 0)
        {
            var map = shadows.Map;
            if (target.ShadowMapSize != map || target.ShadowFrames == null || target.ShadowFrames.Length < casters.Length)
            {
                DeleteShadowMaps(target);
                target.ShadowFrames = new uint[casters.Length];
                target.ShadowDepths = new uint[casters.Length];
                for (var k = 0; k < casters.Length; k++)
                    (target.ShadowFrames[k], target.ShadowDepths[k]) = ShadowMap(map);
                target.ShadowMapSize = map;
                target.ShadowKey = null;
            }
            // The depth maps stay while what they show stays (the lights, the objects' places, what is hidden): a still
            // scene under a moving camera draws them once. Movement and alpha slots can change them every frame: with
            // those, drawn every frame.
            static bool Moving(Slots s) => s != null && (s[Slot.Movement] != null || s[Slot.Alpha] != null);
            var still = !Moving(slots);
            for (var o = 0; o < count && still; o++)
                if (items[o].Materials != null)
                    foreach (var m in items[o].Materials)
                        still &= !Moving(m.Shaders);
            long? key = still ? ShadowKey(casters, items, count) : null;
            if (key == null || key != target.ShadowKey)
            {
                target.ShadowKey = key;
                Gl.glColorMask(0, 0, 0, 0);
                Gl.glEnable(POLYGON_OFFSET_FILL);
                Gl.glPolygonOffset(1.5f, 4);
                for (var k = 0; k < casters.Length; k++)
                {
                    Gl.glBindFramebuffer(FRAMEBUFFER, target.ShadowFrames[k]);
                    Gl.glViewport(0, 0, map, map);
                    Gl.glClear(DEPTH_BUFFER_BIT);
                    new Pass(this, style, casters[k].ViewProj, camera.Eye, w, h, units, imageSize, baseProgram, slots) { Kind = 3 }.Run(items, count);
                }
                Gl.glDisable(POLYGON_OFFSET_FILL);
                Gl.glColorMask(1, 1, 1, 1);
            }
            Gl.glBindFramebuffer(FRAMEBUFFER, frame);
            Gl.glViewport(0, 0, w, h);
            for (var k = 0; k < casters.Length; k++)
            {
                Gl.glActiveTexture(TEXTURE0 + ShadowUnit + (uint)k);
                Gl.glBindTexture(TEXTURE_2D, target.ShadowDepths[k]);
            }
            Gl.glActiveTexture(TEXTURE0);
        }
        camera.Run(items, count);

        // The floor showing the shadows, over what is drawn, under nothing that stands on it.
        if (shadows != null && shadows.Ground > 0 && casters.Length > 0 && _groundProgram != 0)
        {
            Gl.glUseProgram(_groundProgram);
            var vp = viewProj;
            Gl.glUniformMatrix4fv(_groundU.ViewProj, 1, 0, (float*)&vp);
            var toWorld = shadows.GroundToWorld;
            Gl.glUniformMatrix4fv(_groundToWorld, 1, 0, (float*)&toWorld);
            Gl.glUniform1f(_groundDarkness, shadows.Ground);
            ShadowUniforms(_groundU, shadows);
            Gl.glBindVertexArray(_groundVao);
            Gl.glBindBuffer(ARRAY_BUFFER, _groundVbo);
            fixed (Vector3* quad = shadows.GroundQuad)
                Gl.glBufferData(ARRAY_BUFFER, 4 * sizeof(Vector3), quad, DYNAMIC_DRAW);
            Gl.glEnable(BLEND);
            Gl.glBlendFunc(ONE, ONE_MINUS_SRC_ALPHA);
            Gl.glDepthMask(0);
            Gl.glDisable(CULL_FACE);
            Gl.glDrawArrays(TRIANGLE_FAN, 0, 4);
            Gl.glDepthMask(1);
            Gl.glDisable(BLEND);
        }

        Gl.glBindVertexArray(0);
        if (slotted)
            for (var k = 0u; k <= units + 1; k++)
            {
                Gl.glActiveTexture(TEXTURE0 + 1 + k);
                Gl.glBindTexture(TEXTURE_2D, 0);
                Gl.glBindSampler(1 + k, 0);
            }
        for (var unit = MapUnit; unit < ShadowUnit + Shadows3D.MaxCasters; unit++)
        {
            Gl.glActiveTexture(TEXTURE0 + unit);
            Gl.glBindTexture(TEXTURE_2D, 0);
        }
        Gl.glActiveTexture(TEXTURE0);
        Gl.glBindTexture(TEXTURE_2D, 0);
        Gl.glUseProgram(0);
        Gl.glDisable(DEPTH_TEST);
        Gl.glDisable(CULL_FACE);
        Gl.glDisable(BLEND);
        Gl.glDepthMask(1);
        if (target.MsaaFrame != 0)
        {
            Gl.glBindFramebuffer(READ_FRAMEBUFFER, target.MsaaFrame);
            Gl.glBindFramebuffer(DRAW_FRAMEBUFFER, target.Frame);
            Gl.glBlitFramebuffer(0, 0, w, h, 0, 0, w, h, COLOR_BUFFER_BIT, NEAREST);
        }
        Gl.glBindFramebuffer(FRAMEBUFFER, 0);
        Gl.glBindBuffer(ARRAY_BUFFER, 0);
        gr.ResetContext();
        return target.Image;
    }

    /// <summary>The shadow maps a program reads (units <see cref="ShadowUnit"/> and after); none = no shadows.</summary>
    void ShadowUniforms(in Uniforms u, Shadows3D shadows)
    {
        var n = shadows?.Casters.Length ?? 0;
        Gl.glUniform1i(u.ShadowCount, n);
        Gl.glUniform1i(u.Shadow0, (int)ShadowUnit);
        Gl.glUniform1i(u.Shadow1, (int)ShadowUnit + 1);
        if (n == 0)
            return;
        for (var k = 0; k < n; k++)
        {
            _shadowVp[k] = shadows.Casters[k].ViewProj;
            _shadowLight[k] = shadows.Casters[k].Light;
            _shadowBias[k] = shadows.Casters[k].Bias;
        }
        fixed (Matrix4x4* vp = _shadowVp)
            Gl.glUniformMatrix4fv(u.ShadowVp, n, 0, (float*)vp);
        fixed (int* light = _shadowLight)
            Gl.glUniform1iv(u.ShadowLight, n, light);
        fixed (float* bias = _shadowBias)
            Gl.glUniform1fv(u.ShadowBias, n, bias);
        Gl.glUniform1f(u.ShadowSoft, shadows.Soft);
    }

    /// <summary>Writes what the slots read: the standard inputs, the app's uniforms, the children's units.</summary>
    static void SlotInputs(Program3D p, ShaderInputs shaders, Vector2 imageSize, uint units)
    {
        if (shaders == null)
            return;
        var size = shaders.Size;
        Gl.glUniform2f(p.Size, size.X, size.Y);
        Gl.glUniform1f(p.Time, shaders.Time);
        Gl.glUniform2f(p.Resolution, size.X, size.Y);
        Gl.glUniform2f(p.ImageResolution, imageSize.X, imageSize.Y);
        Gl.glUniform2f(p.Offset, 0, 0);
        foreach (var (name, at, n, ints, length) in p.Values)
        {
            float[] v = null;
            foreach (var (uname, values) in shaders.Uniforms)
                if (uname == name)
                    v = values;
            if (v == null)
                continue;
            var per = n < 0 ? n * n : n;
            var count = Math.Min(v.Length / per, length);
            if (count == 0)
                continue;
            if (ints)
            {
                var iv = new int[v.Length];
                for (var i = 0; i < v.Length; i++)
                    iv[i] = (int)v[i];
                fixed (int* pi = iv)
                    switch (n)
                    {
                        case 1: Gl.glUniform1iv(at, count, pi); break;
                        case 2: Gl.glUniform2iv(at, count, pi); break;
                        case 3: Gl.glUniform3iv(at, count, pi); break;
                        default: Gl.glUniform4iv(at, count, pi); break;
                    }
                continue;
            }
            fixed (float* pf = v)
                switch (n)
                {
                    case 1: Gl.glUniform1fv(at, count, pf); break;
                    case 2: Gl.glUniform2fv(at, count, pf); break;
                    case 3: Gl.glUniform3fv(at, count, pf); break;
                    case 4: Gl.glUniform4fv(at, count, pf); break;
                    case -2: Gl.glUniformMatrix2fv(at, count, 0, pf); break;
                    case -3: Gl.glUniformMatrix3fv(at, count, 0, pf); break;
                    default: Gl.glUniformMatrix4fv(at, count, 0, pf); break;
                }
        }
        foreach (var (name, at) in p.Children)
        {
            // iMaterialImage: the surface's own texture, bound per surface on the unit after the empty one.
            var unit = units;
            if (name == "iMaterialImage")
                unit = units + 1;
            else
                for (var k = 0; k < shaders.Images.Count; k++)
                    if (shaders.Images[k].Name == name)
                        unit = (uint)k;
            Gl.glUniform1i(at, 1 + (int)unit);
        }
    }

    /// <summary>One draw of every item through one view: Kind 0 = the frame, 3 = a shadow map (opaque surfaces only, depth).</summary>
    sealed class Pass
    {
        readonly Renderer3D _r;
        readonly RenderStyle _style;
        readonly Matrix4x4 _viewProj;
        public readonly Vector4 Eye;
        readonly int _w, _h;
        readonly uint _units;
        readonly Vector2 _imageSize;
        readonly Program3D _base;
        readonly Slots _slots;
        readonly int _run;
        public int Kind;
        Program3D _current;
        bool _outlinePass;

        public Pass(Renderer3D r, in RenderStyle style, in Matrix4x4 viewProj, Vector4 eye, int w, int h, uint units, Vector2 imageSize, Program3D baseProgram, Slots slots)
        {
            _r = r;
            _style = style;
            _viewProj = viewProj;
            Eye = eye;
            _w = w;
            _h = h;
            _units = units;
            _imageSize = imageSize;
            _base = baseProgram;
            _slots = slots;
            _run = ++r._run;
        }

        /// <summary>
        /// Puts a program in use: what it reads for the whole pass the first time (a program keeps its uniforms), the
        /// pass's own values each time.
        /// </summary>
        void Use(Program3D p)
        {
            _current = p;
            var u = p.U;
            Gl.glUseProgram(p.Id);
            Gl.glUniform1i(u.Pick, Kind);
            Gl.glUniform1i(u.OutlinePass, _outlinePass ? 1 : 0);
            Gl.glUniform1f(u.Outline, _outlinePass ? _style.Outline : 0);
            _r._state.Texture = 0;
            _r._state.Skinned = 0;
            if (p.Primed == _run)
                return;
            p.Primed = _run;
            var vp = _viewProj;
            Gl.glUniformMatrix4fv(u.ViewProj, 1, 0, (float*)&vp);
            var light = Light;
            Gl.glUniform3fv(u.Light, 1, (float*)&light);
            var eye = Eye;
            Gl.glUniform4fv(u.Eye, 1, (float*)&eye);
            Gl.glUniform1i(u.Texture, 0);
            Gl.glUniform1i(u.NormalMap, (int)MapUnit);
            Gl.glUniform1i(u.MrMap, (int)MapUnit + 1);
            Gl.glUniform1i(u.EmissiveMap, (int)MapUnit + 2);
            Gl.glUniform1i(u.OcclusionMap, (int)MapUnit + 3);
            Gl.glUniform1i(u.Look, (int)_style.Look);
            Gl.glUniform1i(u.Tone, _style.Tone == ToneMapping.AcesFilmic ? 1 : 0);
            Gl.glUniform1f(u.Exposure, _style.Exposure);
            var fog = _style.Fog;
            var c = fog.Color;
            var color = c == null ? Vector3.Zero : new Vector3(MathF.Pow(c.Red, 2.2f), MathF.Pow(c.Green, 2.2f), MathF.Pow(c.Blue, 2.2f));
            Gl.glUniform1i(u.Fog, (int)fog.Kind);
            Gl.glUniform3fv(u.FogColor, 1, (float*)&color);
            if (fog.Kind == FogKind.Linear)
                Gl.glUniform2f(u.FogRange, fog.Near, fog.Far);
            else
                Gl.glUniform2f(u.FogRange, fog.Density, 0);
            Gl.glUniform2f(u.Viewport, _w, _h);
            var outlineColor = _style.OutlineColor;
            Gl.glUniform4fv(u.OutlineColor, 1, (float*)&outlineColor);
            _r.ShadowUniforms(u, Kind == 0 ? _style.Shadows : null);
            SlotInputs(p, _style.Shaders, _imageSize, _units);
        }

        public void Run(RenderItem[] items, int count)
        {
            // The outline first (back faces pushed out), then opaque, then blended, each in tree order; a shadow map:
            // what blocks the light, opaque surfaces only.
            var first = Kind == 0 && _style.Outline > 0 ? 0 : 1;
            var last = Kind == 3 ? 1 : 2;
            for (var pass = first; pass <= last; pass++)
            {
                _outlinePass = pass == 0;
                var blendPass = pass == 2;
                _current = null;
                Gl.glCullFace(_outlinePass ? FRONT : BACK);
                if (blendPass)
                {
                    Gl.glEnable(BLEND);
                    Gl.glBlendFunc(ONE, ONE_MINUS_SRC_ALPHA);
                    Gl.glDepthMask(0);
                }
                for (var o = 0; o < count; o++)
                    DrawItem(items[o], blendPass);
            }
            Gl.glDisable(BLEND);
            Gl.glDepthMask(1);
        }

        void DrawItem(in RenderItem item, bool blendPass)
        {
            var r = _r;
            var scene = item.Scene;
            var gpu = r.Model(scene);
            var nodes = scene.Nodes;
            for (var i = 0; i < nodes.Length; i++)
            {
                var node = nodes[i];
                if (node.Mesh < 0 || node.Mesh >= gpu.Vaos.Length || item.Hidden[i])
                    continue;
                var skinned = node.Skin >= 0 && node.Skin < scene.Skins.Length;
                var primitives = scene.Meshes[node.Mesh];
                var vaos = gpu.Vaos[node.Mesh];
                var counts = gpu.Counts[node.Mesh];
                var jointCount = 0;
                if (skinned)
                    jointCount = scene.JointMatrices(node.Skin, item.Pose, r._joints);
                // The node's matrices go to the program of its first surface (again when a surface after it takes another program).
                Program3D nodeSet = null;
                for (var k = 0; k < primitives.Length; k++)
                {
                    var p = primitives[k];
                    var materialIndex = p.Material;
                    var material = materialIndex >= 0 && materialIndex < scene.Materials.Length ? scene.Materials[materialIndex] : null;
                    var changed = item.Materials != null && materialIndex >= 0 && materialIndex < item.Materials.Length ? item.Materials[materialIndex] : default;
                    var program = _base;
                    var keyed = changed.Shaders != null && !changed.Shaders.IsEmpty ? _slots.With(changed.Shaders) : _slots;
                    var cut = Shaders3D.CutOf(material, changed, scene, keyed);
                    if (cut > 0)
                        keyed = keyed.WithCut(true);
                    if (keyed != _slots)
                    {
                        program = r.Get(keyed);
                        if (program.Error != null)
                            program = r.Get(Slots.Empty);
                    }
                    var blend = (material?.Blend ?? false) || program.Blend;
                    if (changed.Hidden || blend != blendPass)
                        continue;
                    if (_current != program)
                    {
                        Use(program);
                        nodeSet = null;
                    }
                    var u = program.U;
                    if (nodeSet != program)
                    {
                        // A skinned mesh is placed by its joints only (glTF ignores its node's transform); the object's
                        // place is in the joints' world matrices.
                        nodeSet = program;
                        var model = skinned ? Matrix4x4.Identity : item.Pose[i];
                        if (skinned)
                            fixed (Matrix4x4* j = r._joints)
                                Gl.glUniformMatrix4fv(u.Joints, jointCount, 0, (float*)j);
                        Gl.glUniformMatrix4fv(u.Model, 1, 0, (float*)&model);
                        if (u.Mouse >= 0)
                        {
                            var mouse = item.Mouse;
                            Gl.glUniform4fv(u.Mouse, 1, (float*)&mouse);
                        }
                        if (u.Field >= 0)
                        {
                            var field = item.Field;
                            Gl.glUniformMatrix4fv(u.Field, 1, 0, (float*)&field);
                        }
                    }
                    var color = changed.HasColor ? changed.Color : material?.Color ?? new Vector4(0.8f, 0.8f, 0.8f, 1);
                    // An image put on the material from code, else the file's own.
                    var image = changed.Image?.Pixels ?? (material != null && material.Texture >= 0 && material.Texture < scene.Images.Length ? scene.Images[material.Texture] : null);
                    var texture = changed.Image != null ? r.ImageTexture(changed.Image.Pixels)
                        : material != null && material.Texture >= 0 && material.Texture < gpu.Textures.Length ? gpu.Textures[material.Texture] : 0u;
                    // GL state set only when it changes: a crowd of one model repeats the same state per object.
                    var cull = !((material?.DoubleSided ?? false) && !_outlinePass);
                    if (r._state.Cull != (cull ? 1 : 2))
                    {
                        if (cull)
                            Gl.glEnable(CULL_FACE);
                        else
                            Gl.glDisable(CULL_FACE);
                        r._state.Cull = cull ? 1 : 2;
                    }
                    Uniform(u.Color, ref program.LastColor, color);
                    Uniform(u.Rough, ref program.LastRough, changed.HasRoughness ? changed.Roughness : material?.Roughness ?? 1);
                    Uniform(u.Cut, ref program.LastCut, cut);
                    Uniform(u.Material, ref program.LastMaterial, materialIndex);
                    if (u.MaterialImage >= 0)
                    {
                        // The material's base texture, else a 1 x 1 of its color (sRGB, as images are).
                        var own = texture != 0 ? texture : r.ColorTexture(color);
                        if (u.MaterialImageResolution >= 0)
                            Gl.glUniform2f(u.MaterialImageResolution, image?.Width ?? 1, image?.Height ?? 1);
                        Gl.glActiveTexture(TEXTURE0 + 2 + _units);
                        Gl.glBindSampler(2 + _units, r._childSampler);
                        Gl.glBindTexture(TEXTURE_2D, own);
                        Gl.glActiveTexture(TEXTURE0);
                    }
                    var maps = 0;
                    if (Kind == 0 && material != null)
                    {
                        int Map(uint unit, int imageIndex)
                        {
                            if (imageIndex < 0 || imageIndex >= gpu.Textures.Length)
                                return 0;
                            Gl.glActiveTexture(TEXTURE0 + MapUnit + unit);
                            Gl.glBindTexture(TEXTURE_2D, gpu.Textures[imageIndex]);
                            return 1 << (int)unit;
                        }
                        maps = Map(0, material.NormalMap) | Map(1, material.MetalRoughMap) | Map(2, material.EmissiveMap) | Map(3, material.OcclusionMap);
                        if (maps != 0)
                            Gl.glActiveTexture(TEXTURE0);
                    }
                    Uniform(u.Maps, ref program.LastMaps, maps);
                    Uniform(u.NormalScale, ref program.LastNormalScale, material?.NormalScale ?? 1);
                    Uniform(u.Metal, ref program.LastMetal, material?.Metallic ?? 0);
                    Uniform(u.Emissive, ref program.LastEmissive, material?.Emissive ?? Vector3.Zero);
                    Uniform(u.OcclusionStrength, ref program.LastOcclusion, material?.OcclusionStrength ?? 1);
                    if (r._state.Texture != texture + 1)
                    {
                        Gl.glUniform1i(u.Textured, texture != 0 ? 1 : 0);
                        Gl.glBindTexture(TEXTURE_2D, texture);
                        r._state.Texture = texture + 1;
                    }
                    var skin = skinned && p.Joints.Length > 0 ? 1 : 2;
                    if (r._state.Skinned != skin)
                    {
                        Gl.glUniform1i(u.Skinned, skin == 1 ? 1 : 0);
                        r._state.Skinned = skin;
                    }
                    Gl.glBindVertexArray(vaos[k]);
                    Gl.glDrawElements(TRIANGLES, counts[k], UNSIGNED_INT, 0);
                }
            }
        }
    }
#endif
}

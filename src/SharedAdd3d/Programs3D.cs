#nullable disable
using System.Text;
using DrawnUi.Draw;

namespace DrawnUi.Add3d;

/// <summary>
/// The shader texts of the 3D renderers: the GL ES programs (DrawnUI for Rust's render.rs texts) with the SkSL slots,
/// the lights library and the cut put in. GL draws them as they are; Vulkan draws them translated (<see cref="Glsl3D"/>).
/// </summary>
internal static class Programs3D
{
    /// <summary>Joint matrices a skinned mesh may use (WebGL2 guarantees 256 vertex uniform vectors).</summary>
    internal const int MaxJoints = 64;

    internal const string Vs = """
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

    internal const string ShadowGlsl = """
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

    internal const string GroundVs = """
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

    internal const string GroundFs = """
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

    internal const string Fs = """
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

    internal const string SkslPrelude = """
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
    internal static string WithSlots(string source, Slots slots, Slot[] stage, bool lights, bool cut, List<Decl> decls)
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

    internal static readonly Slot[] VertexSlots = { Slot.Movement };
    internal static readonly Slot[] FragmentSlots = { Slot.Color, Slot.Alpha, Slot.Normal, Slot.Glow };

    /// <summary>The GL ES vertex and fragment texts of these slots (none: the plain program), and the uniforms the slots declare.</summary>
    internal static (string Vs, string Fs, List<Decl> Decls) SlotTexts(Slots slots)
    {
        var decls = new List<Decl>();
        var vs = WithSlots(Vs, slots, VertexSlots, false, false, decls);
        var fs = WithSlots(Fs, slots, FragmentSlots, slots.Lit, slots.Cut, decls);
        return (vs, fs, decls);
    }

}

#nullable disable
using System.Text;
using DrawnUi.Draw;

namespace DrawnUi.Add3d;

/// <summary>
/// The shader texts of the 3D renderers: the GL ES programs (DrawnUI for Rust's shaders, Shaders3D.Texts.g.cs) with the SkSL slots,
/// the lights library and the cut put in. GL draws them as they are; Vulkan draws them translated (<see cref="Glsl3D"/>).
/// </summary>
internal static partial class Programs3D
{
    /// <summary>
    /// Joint matrices a skin may use: 256 on Vulkan and Metal (Vulkan's guaranteed 16 KB uniform range); GL sizes its
    /// array from the device (<see cref="Renderer3D"/>), the instanced joint rows hold them all.
    /// </summary>
    internal const int MaxJoints = 256;

    /// <summary>The vertex text with its joints array <paramref name="joints"/> long (main_vs.glsl's DUI_MAX_JOINTS).</summary>
    internal static string WithJoints(string vs, int joints) => vs.Replace("#version 300 es\n", $"#version 300 es\n#define DUI_MAX_JOINTS {joints}\n");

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
layout(location=0) out vec4 o_color;
// With motion blur: nothing (alpha 0 under its blending), the floor keeps what is under it.
layout(location=1) out vec4 o_velocity;
#define DUI_SHADOW_COUNT_UNIFORM
""" + ShadowGlsl + """

void main() {
    o_velocity = vec4(0.0);
    float k = 1.0;
    for (int s = 0; s < 2; s++) {
        if (s >= u_shadow_count) break;
        k = min(k, dui_shadow_map(s, u_shadow_vp[s] * vec4(v_field, 1.0), vec3(0.0, 0.0, 1.0)));
    }
    o_color = vec4(0.0, 0.0, 0.0, (1.0 - k) * u_ground);
}
""";

    /// <summary>Blob shadows (Blobs3D): each corner places itself on the ground and gives its disc's darkness.</summary>
    internal const string BlobVs = """
#version 300 es
layout(location=0) in vec3 a_pos;
uniform mat4 u_view_proj;
uniform mat4 u_ground_to_world;
uniform float u_blob_z;
out vec2 v_d;
out float v_dark;
void main() {
    float c = floor(a_pos.z);
    v_d = vec2(mod(c, 2.0) * 2.0 - 1.0, step(1.5, c) * 2.0 - 1.0);
    v_dark = fract(a_pos.z) / 0.999;
    gl_Position = u_view_proj * (u_ground_to_world * vec4(a_pos.xy, u_blob_z, 1.0));
}
""";

    internal const string BlobFs = """
#version 300 es
precision mediump float;
in vec2 v_d;
in float v_dark;
layout(location=0) out vec4 o_color;
// With motion blur: nothing (alpha 0 under its blending), as the shadow floor.
layout(location=1) out vec4 o_velocity;
void main() {
    o_velocity = vec4(0.0);
    float k = 1.0 - smoothstep(0.4, 1.0, length(v_d));
    o_color = vec4(0.0, 0.0, 0.0, k * v_dark);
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
    internal static string WithSlots(string source, Slots slots, Slot[] stage, bool lights, bool cut, bool skinned, List<Decl> decls)
    {
        var used = stage.Where(s => slots[s] != null).ToArray();
        if (used.Length == 0 && !lights && !cut && !skinned)
            return source;
        var own = new List<Decl>();
        var code = new StringBuilder();
        foreach (var slot in used)
            code.Append(Shaders3D.SlotCode(slot, slots[slot], own));
        if (lights)
        {
            // The library's shadow hook (1 in 2D) reads this surface's shadow maps, at the surface: only the program's own
            // lighting calls it, a slot has its own copy of the library.
            var library = Lights.Sksl.Replace(Lights.ShadowHook,
                "float lightShadow(int i, float3 position) { return dui_light_shadow(i, normalize(mat3(u_field) * v_nrm)); }");
            code.Append(Shaders3D.LibraryCode(library, own));
        }
        var insert = new StringBuilder();
        foreach (var slot in used)
            insert.Append("#define DUI_").Append(slot.Name().ToUpperInvariant()).Append('\n');
        if (lights)
            insert.Append("#define DUI_LIGHTS\n");
        if (cut)
            insert.Append("#define DUI_CUT\n");
        if (skinned)
            insert.Append("#define DUI_SKINNED\n");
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

    /// <summary>The synced texts with LF line ends whatever the checkout made of them, as DrawnUI for Rust composes them.</summary>
    static readonly string MainVsLf = WithInstancePan(MainVs).Replace("\r\n", "\n"), MainFsLf = MainFs.Replace("\r\n", "\n");

    // A uniform branch containing discard can inhibit early depth tests even with zero fade.
    // Specialize the template before inserting user slots. Material alpha tests stay intact.
    static readonly string GlVs = WithInstancePan(GlMainVs).Replace("\r\n", "\n"),
        GlFs = GlMainFs.Replace("\r\n", "\n"),
        GlFsNoMirror = GlFs.Replace("if (u_mirror_fade.x > 0.0)", "if (false)");
    static readonly string MainFsNoMirror = MainFsLf.Replace("if (u_mirror_fade.x > 0.0)", "if (false)");

    // Thin glass, clear coat and brushing on Vulkan and Metal: the fragment text of GL without the vertex colors, which
    // those two renderers do not give it, so they look the same everywhere.
    static readonly string GlassFs = Swap(Swap(Swap(GlFs,
        "#else\nuniform highp mat4 u_field_one;\n#define u_field u_field_one\n", "#else\nuniform highp mat4 u_field;\n"),
        "in vec4 v_color;\n", ""),
        "    c *= v_color;\n", "");
    static readonly string GlassFsNoMirror = GlassFs.Replace("if (u_mirror_fade.x > 0.0)", "if (false)");

    // Clear coat and brushing alone: the same without glass.
    static readonly string FinishFs = WithoutGlass(GlassFs);

    static string WithoutGlass(string fs) => Swap(Swap(Swap(Swap(fs,
        "uniform vec3 u_transmission;\n", "const vec3 u_transmission = vec3(0.0);\n"),
        "uniform sampler2D u_transmit_map;\n", ""),
        "uniform mat4 u_transmit_vp;\n", "const mat4 u_transmit_vp = mat4(1.0);\n"),
        "textureLod(u_transmit_map, uv, clamp(rough, 0.0, 1.0) * 6.0)", "vec4(0.0)");
    static readonly string FinishFsNoMirror = FinishFs.Replace("if (u_mirror_fade.x > 0.0)", "if (false)");

    // Animated shapes on Vulkan and Metal: the vertex text of GL without the vertex colors; the weights as two vectors,
    // since the blocks of those two place a float[8] differently, and the vertex number as an int, unsigned in the translator.
    static readonly string OwnVs = Swap(Swap(Swap(Swap(GlVs,
        "#else\nuniform highp mat4 u_field_one;\n#define u_field u_field_one\n", "#else\nuniform highp mat4 u_field;\n"),
        "float u_morph_weights[8]", "vec4 u_morph_weights[2]"),
        "u_morph_weights[j]", "u_morph_weights[j / 4][j % 4]"),
        "(gl_VertexID * u_morph_count", "(int(gl_VertexID) * u_morph_count");
    static readonly string MorphVs = Swap(Swap(Swap(OwnVs,
        "out vec4 v_color;\n", ""),
        "layout(location=7) in vec4 a_color;\n", ""),
        "#ifdef DUI_INSTANCING\n    v_color = vec4(1.0);\n#else\n    v_color = a_color;\n#endif\n", "");

    // Vertex colors and maps with their own texture coordinates on Vulkan and Metal: both texts of GL, what the surface
    // does not use (glass, clear coat, brushing) as constants, so the compiler drops it.
    static string OwnFs(int finish, bool mirrorClip)
    {
        var fs = Swap(GlFs, "#else\nuniform highp mat4 u_field_one;\n#define u_field u_field_one\n", "#else\nuniform highp mat4 u_field;\n");
        if (finish < 2)
            fs = WithoutGlass(fs);
        if (finish < 1)
            fs = Swap(Swap(fs,
                "uniform vec2 u_clearcoat;\n", "const vec2 u_clearcoat = vec2(0.0);\n"),
                "uniform vec3 u_anisotropy;\n", "const vec3 u_anisotropy = vec3(0.0);\n");
        return mirrorClip ? fs : fs.Replace("if (u_mirror_fade.x > 0.0)", "if (false)");
    }

    static string Swap(string text, string old, string now) =>
        text.Contains(old, StringComparison.Ordinal) ? text.Replace(old, now) : throw new InvalidOperationException($"the shader text has no '{old}'");

    // Explicit batches store the foot in the first spare column of their previous pose.
    // A horizontal field translation is identical in world and light space. Apply it
    // before both projections so the shadow follows the visible copy.
    static string WithInstancePan(string vs) => vs.Replace("mat4 m = model * skin;", """
#ifdef DUI_INSTANCING
    bool dui_batch = u_instanced && u_model[3].w == 0.0;
    if (dui_batch) {
        vec3 pan = u_model[3].xyz;
        float dx = pan.x;
        if (pan.z > 0.0) dx -= pan.z * floor((a_i_before0.x + dx - pan.y) / pan.z);
        model[3] = model[3] + vec4(dx, 0.0, 0.0, 0.0);
    }
#endif
    mat4 m = model * skin;
""").Replace("v_before = before * vec4(dui_p, 1.0);", """
    v_before = before * vec4(dui_p, 1.0);
#ifdef DUI_INSTANCING
    if (dui_batch) v_before = v_clip;
#endif
""");

    internal static readonly Slot[] VertexSlots = { Slot.Movement };
    internal static readonly Slot[] FragmentSlots = { Slot.Color, Slot.Alpha, Slot.Normal, Slot.Glow };

    // The Apple translator shipped before draw blocks expands u_field as it reads
    // the macro. It must already know that u_instanced is stored as an integer.
    internal static (string Vs, string Fs, List<Decl> Decls) MetalTexts(Slots slots, bool mirror = false)
    {
        var (vs, fs, decls) = SlotTexts(slots, instancing: true);
        // Even a uniform branch around discard can force late fragment tests on Metal.
        // Compile out mirror clipping for scenes without reflections. Alpha cuts stay intact.
        if (!mirror)
            fs = fs.Replace("if (u_mirror_fade.x > 0.0)", "if (false)");
        const string flag = "uniform bool u_instanced;\n";
        const string field = "uniform highp mat4 u_field_one;";
        vs = vs.Replace(flag, "").Replace(field, flag + field);
        // Older translators assign locations only to unqualified varyings.
        static string Locate(string text, string direction) => text
            .Replace($"flat {direction} vec3 v_ifield;", $"layout(location=6) flat {direction} vec3 v_ifield;")
            .Replace($"flat {direction} vec4 v_icolor;", $"layout(location=7) flat {direction} vec4 v_icolor;");
        return (Locate(vs, "out"), Locate(fs, "in"), decls);
    }

    /// <summary>The defines that build <paramref name="grid"/> taps per side into shaders/shadow.glsl (0 = none: its default).</summary>
    internal static string ShadowGridDefines(int grid) =>
        grid is >= 1 and <= 4 ? $"#define DUI_SHADOW_GRID {grid}\n#define DUI_SHADOW_GRID_{grid}\n" : "";

    /// <summary>The text sets its own taps per side (<see cref="ShadowGridDefines"/> above the shadow code, whose own default comes later).</summary>
    internal static bool HasShadowGrid(string fs)
    {
        var at = fs.IndexOf("#define DUI_SHADOW_GRID ", StringComparison.Ordinal);
        var fallback = fs.IndexOf("#ifndef DUI_SHADOW_GRID", StringComparison.Ordinal);
        return at >= 0 && (fallback < 0 || at < fallback);
    }

    /// <summary>The shadow floor's fragment text with <paramref name="grid"/> taps per side (0 = shadow.glsl's default).</summary>
    internal static string GroundFsOf(int grid) =>
        grid == 0 ? GroundFs : GroundFs.Replace("#version 300 es", "#version 300 es\n" + ShadowGridDefines(grid).TrimEnd('\n'));

    /// <summary>Taps per side for <paramref name="samples"/> per pixel (1, 4, 9, 16 = 1..4); null = 0, the renderer's default.</summary>
    internal static int ShadowGridOf(int? samples) =>
        samples is int n ? (int)MathF.Round(MathF.Sqrt(Add3dSettings.SnapShadowSamples(n))) : 0;

    /// <summary>The GL ES vertex and fragment texts of these slots (none: the plain program), and the uniforms the slots declare.</summary>
    internal static (string Vs, string Fs, List<Decl> Decls) SlotTexts(Slots slots, bool instancing = false, bool mirrorClip = true, bool glSurface = false)
    {
        var decls = new List<Decl>();
        var vs = WithSlots(glSurface ? GlVs : slots.OwnStreams ? OwnVs : slots.Morph ? MorphVs : MainVsLf, slots, VertexSlots, false, false, slots.Skinned, decls);
        var fs = WithSlots(glSurface ? (mirrorClip ? GlFs : GlFsNoMirror) : slots.OwnStreams ? OwnFs(slots.Finish, mirrorClip) : slots.Finish == 2 ? (mirrorClip ? GlassFs : GlassFsNoMirror) : slots.Finish == 1 ? (mirrorClip ? FinishFs : FinishFsNoMirror) : (mirrorClip ? MainFsLf : MainFsNoMirror), slots, FragmentSlots, slots.Lit, slots.Cut, false, decls);
        // The shadow maps it reads, before the shadow code (shaders/shadow.glsl).
        if (slots.Shadows > 0)
        {
            var header = $"#version 300 es\n#define DUI_SHADOWS {slots.Shadows}\n" + (slots.Shadows > 1 ? "#define DUI_SHADOWS_2\n" : "");
            fs = fs.Replace("#version 300 es\n", header + ShadowGridDefines(slots.ShadowGrid));
            vs = vs.Replace("#version 300 es\n", header);
        }
        if (slots.Morph)
            vs = vs.Replace("#version 300 es\n", "#version 300 es\n#define DUI_MORPH\n");

        // GL and Metal use the instance streams declared by both stages. Vulkan adds
        // this define in its native translator before preprocessing the same sources.
        if (slots.OwnStreams && !glSurface)
        {
            // Drawn one at a time: its streams take the instance rows' inputs. The name is changed because Vulkan's translator
            // sets the define in every text it gets.
            const string header = "#version 300 es\n#define DUI_MAP_UV\n";
            vs = vs.Replace("DUI_INSTANCING", "DUI_ROWS").Replace("#version 300 es\n", header);
            fs = fs.Replace("DUI_INSTANCING", "DUI_ROWS").Replace("#version 300 es\n", header);
        }
        else if (instancing)
        {
            const string header = "#version 300 es\n#define DUI_INSTANCING\n";
            vs = vs.Replace("#version 300 es\n", header);
            fs = fs.Replace("#version 300 es\n", header);
        }
        else if (glSurface)
        {
            const string header = "#version 300 es\n#define DUI_MAP_UV\n";
            vs = vs.Replace("#version 300 es\n", header);
            fs = fs.Replace("#version 300 es\n", header);
        }
        return (vs, fs, decls);
    }

    // GL and Metal share the post ABI, SkSL conversion and depth helpers.
    internal static string PostFragment(string source, bool intermediate, List<Decl> decls)
    {
        var code = Shaders3D.LibraryCode(source, decls);
        var defines = intermediate ? "#define DUI_INTERMEDIATE\n#define DUI_POST" : "#define DUI_POST";
        return PostChainFs.Replace("//DUI_POST_BEGIN", defines)
            .Replace("//DUI_POST", SkslPrelude + "\n" + Shaders3D.GlslDeclarations(decls) + "\n" + code + "\n");
    }
}

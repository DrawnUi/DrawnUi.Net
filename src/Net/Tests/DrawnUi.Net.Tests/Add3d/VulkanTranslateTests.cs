using Xunit;
using System.Runtime.InteropServices;
using DrawnUi.Add3d;

namespace DrawnUi.Net.Tests.Add3d;

/// <summary>
/// The GL programs of the .NET renderer go through the Rust translator (drawnui-add3d-glsl) for Vulkan. The library is
/// shipped for Android only; on a dev machine the test loads a desktop build of it named by DRAWNUI_GLSL_LIB, and skips
/// without it.
/// </summary>
public class VulkanTranslateTests
{
    static bool HasMsl;

    static bool Loaded()
    {
        var path = Environment.GetEnvironmentVariable("DRAWNUI_GLSL_LIB");
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return false;
        var handle = NativeLibrary.Load(path);
        HasMsl = NativeLibrary.TryGetExport(handle, "dui_glsl_translate_msl", out _);
        NativeLibrary.SetDllImportResolver(typeof(Glsl3D).Assembly, (name, _, _) => name == Glsl3D.Library ? handle : IntPtr.Zero);
        return true;
    }

    static readonly Lazy<bool> Library = new(Loaded);

    [Fact]
    public void Post_chain_keeps_named_inputs_live_and_recycles_only_expired_levels()
    {
        var chain = new PostChain3D(
            new("edges", "a"), new("blurX", "b", 2), new("blurY", "c", 2),
            new("next", "d", 2), new("finish", "e", Input: "edges"));
        Assert.Equal(new[] { 1, 2, 2 }, chain.Scales);
        Assert.Equal(new[] { 0, 1, 2, 1 }, chain.Slots);
        Assert.Equal(chain.Slots[0], chain.Inputs[^1]);
        Assert.NotEqual(chain.Slots[^1], chain.Inputs[^1]);
    }

    [Fact]
    public void Metal_post_passes_translate_depth_named_inputs_and_user_uniforms()
    {
        const string source = """
            uniform float uSweep;
            uniform float2 iResolution;
            half4 post(float2 uv, half4 color) {
                float mask = step(dui_depth(uv), uSweep);
                return mix(color, dui_input(uv) + dui_previous(uv + 1.0 / iResolution), mask);
            }
            """;
        foreach (bool intermediate in new[] { true, false })
        {
            var fs = Programs3D.PostFragment(source, intermediate, new());
            Assert.Equal(intermediate, fs.Contains("#define DUI_INTERMEDIATE"));
            Assert.DoesNotContain("//DUI_POST", fs);
            if (!Library.Value || !HasMsl) continue;
            var shader = Glsl3D.TranslateMsl(Programs3D.PostVs, fs, null);
            foreach (var name in new[] { "uSweep", "iResolution", "u_dof_inverse", "u_dof_ba" })
                Assert.True(shader.Declares(name), name);
            foreach (var name in new[] { "u_input", "u_previous", "u_dof_depth" })
                Assert.Contains(shader.Textures, t => t.Name == name);
        }
        if (!Library.Value || !HasMsl) return;
        var gather = Glsl3D.TranslateMsl(Programs3D.PostVs, Programs3D.PostDofFs, null);
        Assert.True(gather.Declares("u_dof"));
        var finish = Glsl3D.TranslateMsl(Programs3D.PostVs, Programs3D.PostChainFs, null);
        Assert.Contains(finish.Textures, t => t.Name == "u_dofed");
    }

    [Fact]
    public void Every_kind_of_program_translates()
    {
        if (!Library.Value)
            return;
        const string color = "half4 main(float2 p) { return half4(1, 0, 0, 1); }";
        foreach (var slots in new[]
                 {
                     Slots.Empty,
                     Slots.Empty.WithCut(true),
                     Slots.Empty.WithLit(true),
                     Slots.Empty.WithLit(true).WithCut(true),
                     Slots.Empty.Set(Slot.Color, color),
                     Slots.Empty.Set(Slot.Alpha, "half4 main(float2 p) { return half4(0.5); }").WithCut(true),
                     // the variants: skinned meshes, one and two shadow maps read
                     Slots.Empty.Variant(true, 0),
                     Slots.Empty.WithLit(true).Variant(false, 1),
                     Slots.Empty.WithLit(true).Variant(true, 2),
                     Slots.Empty.Set(Slot.Color, color).Variant(true, 1),
                     // the shadow filters: 1, 4, 9 and 16 samples built into the program
                     Slots.Empty.WithLit(true).Variant(false, 1, 1),
                     Slots.Empty.WithLit(true).Variant(false, 1, 2),
                     Slots.Empty.WithLit(true).Variant(false, 2, 3),
                     Slots.Empty.WithLit(true).Variant(true, 1, 4),
                     // clear coat and brushing, then thin glass
                     Slots.Empty.WithLit(true).WithFinish(),
                     Slots.Empty.WithLit(true).WithFinish(glass: true).Variant(true, 2),
                 })
        {
            var (vs, fs, _) = Programs3D.SlotTexts(slots);
            var program = Glsl3D.Translate(vs, fs, null);
            Assert.NotEmpty(program.Vs);
            Assert.NotEmpty(program.Fs);
            // what each surface sets: the draw block, once, read by both stages
            Assert.True(program.Blocks[Glsl3D.Draw].TryGet("u_model", out _));
            Assert.True(program.Blocks[Glsl3D.Draw].TryGet("u_color", out _));
            Assert.False(program.Blocks[Glsl3D.FsBlock].TryGet("u_color", out _));
            Assert.True(program.Blocks[Glsl3D.VsBlock].TryGet("u_view_proj", out _));
            Assert.Contains(program.Textures, t => t.Name == "u_texture");
            // only the glass program reads what is behind the surface
            Assert.Equal(slots.Finish == 2, program.Textures.Any(t => t.Name == "u_transmit_map"));
        }
    }

    [Fact]
    public void Animated_shapes_move_the_vertices_on_Vulkan_and_Metal()
    {
        foreach (var slots in new[] { Slots.Empty, Slots.Empty.WithLit(true).Variant(true, 2).WithFinish(glass: true) })
        {
            Assert.DoesNotContain("DUI_MORPH", Programs3D.SlotTexts(slots).Vs);
            var (vs, fs, _) = Programs3D.SlotTexts(slots.WithMorph());
            // needs no translator: the define is there and so is the code it turns on
            Assert.Contains("#define DUI_MORPH\n", vs);
            Assert.Contains("dui_p += weight * dui_delta(idx);", vs);
            if (!Library.Value)
                continue;
            var programs = new List<Glsl3D.Program> { Glsl3D.Translate(vs, fs, null) };
            if (HasMsl)
                programs.Add(Glsl3D.TranslateMsl(vs, fs, null));
            foreach (var p in programs)
            {
                Assert.Contains(p.Textures, t => t.Name == "u_morph_data");
                Assert.True(p.Blocks[Glsl3D.VsBlock].TryGet("u_morph_count", out _));
                // the weights as two vectors: a float[8] is placed differently in the two languages
                Assert.True(p.Blocks[Glsl3D.VsBlock].TryGet("u_morph_weights", out var w));
                Assert.Equal((4u, 2u, 16u), (w.Rows, w.Count, w.Stride));
            }
        }
    }

    [Fact]
    public void The_field_and_instancing_are_found_in_the_draw_block()
    {
        // As the translator lays them out: what each surface sets in the draw block only, nothing of it in the stages.
        static Glsl3D.Block Block(params string[] names)
        {
            var b = new Glsl3D.Block();
            foreach (var n in names)
                b.Members[n] = new Glsl3D.Member(0, false, 4, 4, 1, 64);
            return b;
        }
        var instanced = new Glsl3D.Program { Blocks = new[] { Block("u_view_proj"), Block("u_look"), Block(), Block("u_model", "u_field_one", "u_instanced") } };
        Assert.Equal("u_field_one", instanced.FieldName);
        Assert.True(instanced.Instances);
        var plain = new Glsl3D.Program { Blocks = new[] { Block("u_view_proj"), Block(), Block(), Block("u_model", "u_field") } };
        Assert.Equal("u_field", plain.FieldName);
        Assert.False(plain.Instances);

        if (!Library.Value)
            return;
        // the real translator: the plain program is instanced, its field and flag in the draw block
        var (vs, fs, _) = Programs3D.SlotTexts(Slots.Empty);
        var program = Glsl3D.Translate(vs, fs, null);
        Assert.True(program.Blocks[Glsl3D.Draw].TryGet("u_field_one", out _));
        Assert.True(program.Blocks[Glsl3D.Draw].TryGet("u_instanced", out _));
        Assert.Equal("u_field_one", program.FieldName);
        Assert.True(program.Instances);
    }

    [Fact]
    public void Metal_skips_mirror_clipping_only_for_scenes_without_reflections()
    {
        var slots = Slots.Empty.Variant(false, 1).WithCut(true);
        var regular = Programs3D.MetalTexts(slots);
        var reflected = Programs3D.MetalTexts(slots, mirror: true);
        Assert.Equal(regular.Vs, reflected.Vs);
        const string clip = "if (u_mirror_fade.x > 0.0)";
        Assert.Contains(clip, reflected.Fs);
        Assert.DoesNotContain(clip, regular.Fs);
        Assert.Equal(reflected.Fs.Replace(clip, "if (false)"), regular.Fs);
        Assert.Contains("#define DUI_CUT", regular.Fs);
        Assert.Contains("if (c.a < u_cut) discard;", regular.Fs);
    }

    [Fact]
    public void Metal_surface_shaders_enable_instancing_in_both_stages()
    {
        foreach (var slots in new[] { Slots.Empty, Slots.Empty.Variant(false, 1), Slots.Empty.Variant(true, 2) })
        {
            var (vs, fs, _) = Programs3D.MetalTexts(slots);
            Assert.StartsWith("#version 300 es\n#define DUI_INSTANCING\n", vs);
            Assert.StartsWith("#version 300 es\n#define DUI_INSTANCING\n", fs);
            var flag = vs.IndexOf("uniform bool u_instanced;", StringComparison.Ordinal);
            Assert.True(flag >= 0 && flag < vs.IndexOf("#define u_field ", StringComparison.Ordinal));
            Assert.Contains("layout(location=6) flat out vec3 v_ifield;", vs);
            Assert.Contains("layout(location=7) flat in vec4 v_icolor;", fs);
            if (!Library.Value || !HasMsl)
                continue;
            var program = Glsl3D.TranslateMsl(Programs3D.WithJoints(vs, Programs3D.MaxJoints), fs, null);
            Assert.True(program.Instances);
            Assert.Equal("u_field_one", program.FieldName);
            Assert.Contains("a_i_row0", program.VsMsl);
        }
    }

    [Fact]
    public void Metal_shadow_pairs_preserve_the_layout_of_slot_uniforms()
    {
        if (!Library.Value || !HasMsl)
            return;
        var glow = Slots.Empty.Set(Slot.Glow, "uniform float2 iResolution;\nhalf4 main(float2 p) { return half4(p / iResolution, 0.0, 1.0); }");
        var (vs, fs, _) = Programs3D.MetalTexts(glow);
        var program = Glsl3D.TranslateMsl(Programs3D.WithJoints(vs, Programs3D.MaxJoints), fs, null);
        Assert.True(program.Blocks[Glsl3D.FsBlock].TryGet("iResolution", out _));
        CheckShadowPairs(program);
        CheckShadowPairs(Glsl3D.TranslateMsl(Programs3D.GroundVs, Programs3D.GroundFs, null));
    }

    [Fact]
    public void Shadow_floor_translates_with_every_filter()
    {
        if (!Library.Value)
            return;
        for (var grid = 0; grid <= 4; grid++)
        {
            var program = Glsl3D.Translate(Programs3D.GroundVs, Programs3D.GroundFsOf(grid), null);
            Assert.NotEmpty(program.Fs);
            if (HasMsl)
                Assert.NotEmpty(Glsl3D.TranslateMsl(Programs3D.GroundVs, Programs3D.GroundFsOf(grid), null).FsMsl);
        }
    }

    static void CheckShadowPairs(Glsl3D.Program program)
    {
        var block = program.Blocks[Glsl3D.FsBlock];
        Assert.True(block.TryGet("u_shadow_light", out var light));
        Assert.True(block.TryGet("u_shadow_bias", out var bias));
        Assert.Equal((true, 2u, 1u), (light.Int, light.Rows, light.Count));
        Assert.Equal((false, 2u, 1u), (bias.Int, bias.Rows, bias.Count));
        Assert.Equal(light.Offset + 8, bias.Offset);
        Assert.Contains("int2 u_shadow_light;", program.FsMsl);
        Assert.Contains("float2 u_shadow_bias;", program.FsMsl);
    }

    [Fact]
    public void A_broken_slot_answers_the_compiler()
    {
        if (!Library.Value)
            return;
        var (vs, fs, _) = Programs3D.SlotTexts(Slots.Empty.Set(Slot.Color, "half4 main(float2 p) { return nope; }"));
        var e = Assert.Throws<InvalidOperationException>(() => Glsl3D.Translate(vs, fs, null));
        Assert.False(string.IsNullOrWhiteSpace(e.Message));
    }

    [Fact]
    public void Values_land_where_the_block_says()
    {
        var block = new byte[64];
        // a mat2 (2 rows x 2 columns, columns 16 bytes apart) at 0, an int at 32
        Glsl3D.Write(block, new Glsl3D.Member(0, false, 2, 2, 1, 32), new float[] { 1, 2, 3, 4 });
        Glsl3D.Write(block, new Glsl3D.Member(32, true, 1, 1, 1, 4), new float[] { 7 });
        Assert.Equal(1f, BitConverter.ToSingle(block, 0));
        Assert.Equal(2f, BitConverter.ToSingle(block, 4));
        Assert.Equal(3f, BitConverter.ToSingle(block, 16));
        Assert.Equal(4f, BitConverter.ToSingle(block, 20));
        Assert.Equal(7, BitConverter.ToInt32(block, 32));
    }
}

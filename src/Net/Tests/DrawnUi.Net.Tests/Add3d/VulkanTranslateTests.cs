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
    static bool Loaded()
    {
        var path = Environment.GetEnvironmentVariable("DRAWNUI_GLSL_LIB");
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return false;
        NativeLibrary.SetDllImportResolver(typeof(Glsl3D).Assembly, (name, _, _) => name == Glsl3D.Library ? NativeLibrary.Load(path) : IntPtr.Zero);
        return true;
    }

    static readonly Lazy<bool> Library = new(Loaded);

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

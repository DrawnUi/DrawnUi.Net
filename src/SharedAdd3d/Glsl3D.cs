#nullable disable
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace DrawnUi.Add3d;

/// <summary>
/// The GL ES programs of <see cref="Renderer3D"/> (with their slots, lights and cut) as Vulkan SPIR-V (Android) or
/// Metal MSL (iOS, Mac Catalyst), through the native translator of DrawnUI for Rust (<c>drawnui-add3d-glsl</c>: its
/// <c>vk_glsl</c> text pass and naga), so every backend of both engines draws the same text. Shipped prebuilt with
/// the package: a shared library on Android, a static xcframework on Apple.
/// </summary>
internal static unsafe class Glsl3D
{
#if IOS || MACCATALYST || MACOS
    public const string Library = "__Internal";
#elif ADD3D_ONE_LIBRARY

    // Android packages: the library World3D is in translates for the model viewer too.
    public const string Library = "drawnui_add3d";

#else
    public const string Library = "drawnui_add3d_glsl";
#endif

    /// <summary>Metal: the buffer index of the vertex block, the fragment block, the joints and the draw block in both
    /// stages (the vertex streams take buffers 0 to 6); a texture at binding b is texture and sampler b / 2.</summary>
    public static readonly int[] MslBuffers = { 8, 9, 10, 11 };

    /// <summary>
    /// The vertex block, the fragment block, the joints and the draw block: set 0, dynamic uniform buffers at these
    /// bindings. A program drawn once per object (it reads <c>u_model</c>) keeps what each surface sets in the draw
    /// block; a translator older than the draw block leaves it empty and those values in the stage blocks.
    /// </summary>
    public const int VsBlock = 0, FsBlock = 1, Joints = 2, Draw = 3;

    /// <summary>
    /// Where a uniform sits in its block: <c>Rows</c> x <c>Columns</c> values per element (columns 16 bytes apart),
    /// <c>Count</c> elements <c>Stride</c> bytes apart; <c>Int</c> = written as 32-bit integers.
    /// </summary>
    public readonly record struct Member(uint Offset, bool Int, uint Rows, uint Columns, uint Count, uint Stride);

    public sealed class Block
    {
        public uint Size;
        public readonly Dictionary<string, Member> Members = new();

        /// <summary>
        /// The member a GL uniform became (a GL <c>bool</c> is <c>&lt;name&gt;_b</c>, kept under both names). Asked per uniform
        /// per program every frame: no allocation.
        /// </summary>
        public bool TryGet(string name, out Member m) => Members.TryGetValue(name, out m);
    }

    /// <summary>A texture of set 1: the image at <c>Binding</c>, its sampler at the next binding.</summary>
    public readonly record struct Texture(string Name, uint Binding, bool Shadow);

    public sealed class Program
    {
        public uint[] Vs, Fs;
        /// <summary>Metal: both stages' MSL and their functions' names (<see cref="TranslateMsl"/>).</summary>
        public string VsMsl, FsMsl, VsEntry, FsEntry;
        public Block[] Blocks;
        public Texture[] Textures;

        /// <summary>A block of the program declares the uniform: a stage's or the draw block (where the translator puts
        /// what each surface sets, <c>u_field_one</c> and <c>u_instanced</c> among them).</summary>
        public bool Declares(string name)
        {
            foreach (var b in Blocks)
                if (b != null && b.TryGet(name, out _))
                    return true;
            return false;
        }

        /// <summary>Where the field's turn goes: <c>u_field_one</c> in instanced programs (<c>u_field</c> is per copy
        /// there), else <c>u_field</c>.</summary>
        public string FieldName => Declares("u_field_one") ? "u_field_one" : "u_field";

        /// <summary>Equal surfaces of several objects can go in one instanced draw (asked per surface: looked up once).</summary>
        public bool Instances => _instances ??= Declares("u_instanced");

        bool? _instances;
    }

    [DllImport(Library)]
    static extern int dui_glsl_translate(byte* vs, nuint vsLen, byte* fs, nuint fsLen, byte* cache, nuint cacheLen, byte** output, nuint* outputLen);

    [DllImport(Library)]
    static extern void dui_glsl_free(byte* p, nuint len);

#if IOS || MACCATALYST || MACOS || ADD3D_TESTS
    [DllImport(Library)]
    static extern int dui_glsl_translate_msl(byte* vs, nuint vsLen, byte* fs, nuint fsLen, byte* cache, nuint cacheLen, byte** output, nuint* outputLen);

    /// <summary>The program of these two texts in MSL, as <see cref="Translate"/>.</summary>
    public static Program TranslateMsl(string vs, string fs, string cacheDir)
    {
        // std140 gives each scalar array element a 16-byte stride. The MSL writer
        // emits packed arrays instead, shifting every later uniform by 48 bytes.
        // Both shadow pairs support the same [s] indexing as two-lane vectors.
        fs = fs.Replace("int u_shadow_light[2]", "ivec2 u_shadow_light")
               .Replace("float u_shadow_bias[2]", "vec2 u_shadow_bias");
        // GL ES names the vertex's index gl_VertexID, the translator (Vulkan GLSL) gl_VertexIndex: the full-frame
        // triangle of the post passes (bloom, shafts, AO) is made from it.
        vs = vs.Replace("gl_VertexID", "gl_VertexIndex");
        // Naga emits tightly packed float[8] and float2[8] in Metal, while reflection
        // reserves 16 bytes per element. Keep the CPU input widths and pad only on GPU.
        var padded = new Dictionary<string, uint>();
        fs = PadLightArrays(fs, padded);
        var program = Call(vs, fs, cacheDir, true);
        var block = program.Blocks[FsBlock];
        foreach (var (name, rows) in padded)
            if (block.TryGet(name, out var member))
                block.Members[name] = member with { Rows = rows };
        return program;
    }

    internal static string PadLightArrays(string fs, Dictionary<string, uint> padded)
    {
        if (!fs.Contains("iLight"))
            return fs;
        // Match declarations separately so a literal index is also a valid read.
        return Regex.Replace(fs,
            @"\b(?:(?<type>float2|float|vec2)\s+)?(?<name>iLightKind|iLightRange|iLightCone)\s*\[[^\]]+\]",
            match =>
            {
                var name = match.Groups["name"].Value;
                var type = match.Groups["type"];
                if (type.Success)
                {
                    padded[name] = type.Value == "float" ? 1u : 2u;
                    return "vec4" + match.Value.Substring(type.Length);
                }
                return padded.TryGetValue(name, out var rows)
                    ? match.Value + (rows == 1 ? ".x" : ".xy")
                    : match.Value;
            });
    }
#endif

    /// <summary>
    /// The program of these two texts; <paramref name="cacheDir"/> keeps translated programs between launches (null =
    /// none). Throws with the compiler's message when the text does not compile.
    /// </summary>
    public static Program Translate(string vs, string fs, string cacheDir) => Call(vs, fs, cacheDir, false);

    static Program Call(string vs, string fs, string cacheDir, bool msl)
    {
        // The translator gives locations to plain "in" and "out" lines: these two bring their own, past all of them.
        for (var i = 0; i < 2; i++)
        {
            vs = vs.Replace($"centroid out highp vec4 v_shadow{i};", $"layout(location={12 + i}) centroid out highp vec4 v_shadow{i};");
            fs = fs.Replace($"centroid in highp vec4 v_shadow{i};", $"layout(location={12 + i}) centroid in highp vec4 v_shadow{i};");
        }
        var v = Encoding.UTF8.GetBytes(vs);
        var f = Encoding.UTF8.GetBytes(fs);
        var c = cacheDir == null ? null : Encoding.UTF8.GetBytes(cacheDir);
        byte* output;
        nuint length;
        int code;
        fixed (byte* pv = v, pf = f, pc = c)
        {
#if IOS || MACCATALYST || MACOS || ADD3D_TESTS
            if (msl)
                code = dui_glsl_translate_msl(pv, (nuint)v.Length, pf, (nuint)f.Length, pc, (nuint)(c?.Length ?? 0), &output, &length);
            else
#endif
                code = dui_glsl_translate(pv, (nuint)v.Length, pf, (nuint)f.Length, pc, (nuint)(c?.Length ?? 0), &output, &length);
        }
        try
        {
            var bytes = new ReadOnlySpan<byte>(output, (int)length);
            if (code != 0)
                throw new InvalidOperationException(Encoding.UTF8.GetString(bytes));
            return Decode(bytes) ?? throw new InvalidOperationException("the translator answered an unknown format");
        }
        finally
        {
            dui_glsl_free(output, length);
        }
    }

    /// <summary>The translator's answer (its cache format, <c>vk_glsl.rs</c> <c>Translated::encode</c> or
    /// <c>TranslatedMsl::encode</c>); null when it does not read.</summary>
    public static Program Decode(ReadOnlySpan<byte> bytes)
    {
        var at = 0;
        var ok = true;
        uint U(ReadOnlySpan<byte> b)
        {
            if (at + 4 > b.Length)
            {
                ok = false;
                return 0;
            }
            var value = BitConverter.ToUInt32(b.Slice(at, 4));
            at += 4;
            return value;
        }
        uint[] Words(ReadOnlySpan<byte> b)
        {
            var n = U(b);
            if (!ok || n > (b.Length - at) / 4)
            {
                ok = false;
                return null;
            }
            var words = new uint[n];
            for (var i = 0; i < n; i++)
                words[i] = U(b);
            return words;
        }
        string Text(ReadOnlySpan<byte> b)
        {
            var n = U(b);
            if (!ok || n > b.Length - at)
            {
                ok = false;
                return null;
            }
            var text = Encoding.UTF8.GetString(b.Slice(at, (int)n));
            at += (int)n;
            return text;
        }

        // "DUI4" / "DUM4": four blocks; "DUIV" / "DUIM": three, from a translator older than the draw block.
        var magic = U(bytes);
        Program program;
        if (magic is 0x3449_5544 or 0x5649_5544)
            program = new Program { Vs = Words(bytes), Fs = Words(bytes) };
        else if (magic is 0x344d_5544 or 0x4d49_5544)
            program = new Program { VsMsl = Text(bytes), FsMsl = Text(bytes), VsEntry = Text(bytes), FsEntry = Text(bytes) };
        else
            return null;
        var count = magic is 0x3449_5544 or 0x344d_5544 ? 4 : 3;
        program.Blocks = new[] { new Block(), new Block(), new Block(), new Block() };
        for (var k = 0; k < count && ok; k++)
        {
            var block = program.Blocks[k] = new Block { Size = U(bytes) };
            var members = U(bytes);
            for (var i = 0; i < members && ok; i++)
            {
                var name = Text(bytes);
                var m = new Member(U(bytes), U(bytes) != 0, U(bytes), U(bytes), U(bytes), U(bytes));
                if (ok)
                {
                    block.Members[name] = m;
                    if (name.EndsWith("_b", StringComparison.Ordinal))
                        block.Members.TryAdd(name[..^2], m);
                }
            }
        }
        var textures = U(bytes);
        var list = new List<Texture>();
        for (var i = 0; i < textures && ok; i++)
        {
            var name = Text(bytes);
            var binding = U(bytes);
            var shadow = U(bytes) != 0;
            list.Add(new Texture(name, binding, shadow));
        }
        program.Textures = list.ToArray();
        return ok && at == bytes.Length ? program : null;
    }

    /// <summary>
    /// Writes GL-style values (as <c>glUniform*v</c>: column-major matrices, packed arrays, integers as floats) into a
    /// block's bytes, as <c>vk_glsl::write</c>.
    /// </summary>
    public static void Write(Span<byte> block, in Member m, ReadOnlySpan<float> values)
    {
        var per = (int)Math.Max(1, m.Rows * m.Columns);
        if (!m.Int && m.Rows > 0)
        {
            // Floats: each column (a scalar, a vector, a matrix column) is one copy of Rows floats.
            var rows = (int)m.Rows;
            var dst = MemoryMarshal.Cast<byte, float>(block);
            for (int i = 0, e = 0; i < values.Length && e < m.Count; e++)
                for (var c = 0; c < Math.Max(1, (int)m.Columns) && i < values.Length; c++, i += rows)
                {
                    var at = (int)(m.Offset + e * m.Stride) + c * 16;
                    var n = Math.Min(rows, values.Length - i);
                    if (at + n * 4 <= block.Length && (at & 3) == 0)
                        values.Slice(i, n).CopyTo(dst.Slice(at >> 2, n));
                }
            return;
        }
        for (var i = 0; i < values.Length; i++)
        {
            uint e = (uint)(i / per), k = (uint)(i % per);
            if (e >= m.Count)
                break;
            var at = (int)(m.Offset + e * m.Stride + k / m.Rows * 16 + k % m.Rows * 4);
            if (at + 4 > block.Length)
                continue;
            if (m.Int)
                BitConverter.TryWriteBytes(block.Slice(at, 4), (int)values[i]);
            else
                BitConverter.TryWriteBytes(block.Slice(at, 4), values[i]);
        }
    }
}

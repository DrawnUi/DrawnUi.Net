#nullable disable
using System.Runtime.InteropServices;
using System.Text;

namespace DrawnUi.Add3d;

/// <summary>
/// The GL ES programs of <see cref="Renderer3D"/> (with their slots, lights and cut) as Vulkan SPIR-V, through the
/// native translator of DrawnUI for Rust (<c>drawnui-add3d-glsl</c>: its <c>vk_glsl</c> text pass and naga), so both
/// engines turn the same text into the same program. Shipped prebuilt with the Android package.
/// </summary>
internal static unsafe class Glsl3D
{
    public const string Library = "drawnui_add3d_glsl";

    /// <summary>The vertex block, the fragment block and the joints: set 0, dynamic uniform buffers at these bindings.</summary>
    public const int VsBlock = 0, FsBlock = 1, Joints = 2;

    /// <summary>
    /// Where a uniform sits in its block: <c>Rows</c> x <c>Columns</c> values per element (columns 16 bytes apart),
    /// <c>Count</c> elements <c>Stride</c> bytes apart; <c>Int</c> = written as 32-bit integers.
    /// </summary>
    public readonly record struct Member(uint Offset, bool Int, uint Rows, uint Columns, uint Count, uint Stride);

    public sealed class Block
    {
        public uint Size;
        public readonly Dictionary<string, Member> Members = new();

        /// <summary>The member a GL uniform became (a GL <c>bool</c> is <c>&lt;name&gt;_b</c>).</summary>
        public bool TryGet(string name, out Member m) => Members.TryGetValue(name, out m) || Members.TryGetValue(name + "_b", out m);
    }

    /// <summary>A texture of set 1: the image at <c>Binding</c>, its sampler at the next binding.</summary>
    public readonly record struct Texture(string Name, uint Binding, bool Shadow);

    public sealed class Program
    {
        public uint[] Vs, Fs;
        public Block[] Blocks;
        public Texture[] Textures;
    }

    [DllImport(Library)]
    static extern int dui_glsl_translate(byte* vs, nuint vsLen, byte* fs, nuint fsLen, byte* cache, nuint cacheLen, byte** output, nuint* outputLen);

    [DllImport(Library)]
    static extern void dui_glsl_free(byte* p, nuint len);

    /// <summary>
    /// The program of these two texts; <paramref name="cacheDir"/> keeps translated programs between launches (null =
    /// none). Throws with the compiler's message when the text does not compile.
    /// </summary>
    public static Program Translate(string vs, string fs, string cacheDir)
    {
        var v = Encoding.UTF8.GetBytes(vs);
        var f = Encoding.UTF8.GetBytes(fs);
        var c = cacheDir == null ? null : Encoding.UTF8.GetBytes(cacheDir);
        byte* output;
        nuint length;
        int code;
        fixed (byte* pv = v, pf = f, pc = c)
            code = dui_glsl_translate(pv, (nuint)v.Length, pf, (nuint)f.Length, pc, (nuint)(c?.Length ?? 0), &output, &length);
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

    /// <summary>The translator's answer (its cache format, <c>vk_glsl.rs</c> <c>Translated::encode</c>); null when it does not read.</summary>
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

        if (U(bytes) != 0x5649_5544) // "DUIV"
            return null;
        var program = new Program { Vs = Words(bytes), Fs = Words(bytes), Blocks = new Block[3] };
        for (var k = 0; k < 3 && ok; k++)
        {
            var block = program.Blocks[k] = new Block { Size = U(bytes) };
            var members = U(bytes);
            for (var i = 0; i < members && ok; i++)
            {
                var name = Text(bytes);
                var m = new Member(U(bytes), U(bytes) != 0, U(bytes), U(bytes), U(bytes), U(bytes));
                if (ok)
                    block.Members[name] = m;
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

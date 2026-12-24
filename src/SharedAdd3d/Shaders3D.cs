#nullable disable
using System.Text;
using DrawnUi.Draw;

namespace DrawnUi.Add3d;

/// <summary>A material slot that takes SkSL, in the order of <see cref="Slots"/>.</summary>
internal enum Slot
{
    Glow,
    Color,
    Normal,
    Movement,
    Alpha,
}

/// <summary>
/// The SkSL text of each slot (null = the plain surface for that slot), and whether the surfaces are lit by the app's
/// lights. Compared by content: one GPU program per distinct set. Same as DrawnUI for Rust's <c>shaders::Slots</c>.
/// </summary>
internal sealed class Slots : IEquatable<Slots>
{
    public static readonly Slots Empty = new();

    public readonly string[] Texts = new string[5];
    public bool Lit;
    /// <summary>The program that cuts surfaces away (<c>discard</c> under <c>u_cut</c>); see <c>Shaders3D.CutOf</c>.</summary>
    public bool Cut;
    /// <summary>A material's slots that replace the control's instead of going over them (snow and rain keep their own look).</summary>
    public bool Alone;
    /// <summary>The program variant for skinned meshes (<c>DUI_SKINNED</c>): unskinned ones keep the registers skinning takes.</summary>
    public bool Skinned;
    /// <summary>Vulkan and Metal: 0 the short program, 1 with clear coat and brushing in it, 2 with thin glass too. Each surface takes the shortest that shows it.</summary>
    public byte Finish;
    /// <summary>Vulkan and Metal: the program variant for surfaces with animated shapes (<c>DUI_MORPH</c>).</summary>
    public bool Morph;
    /// <summary>Vulkan and Metal: the program variant for surfaces with vertex colors or maps with texture coordinates of their own (<c>DUI_MAP_UV</c>).</summary>
    public bool OwnStreams;
    /// <summary>The shadow maps the program reads, 0 to 2 (<c>DUI_SHADOWS</c>): fixed per program, as in DrawnUI for Rust.</summary>
    public byte Shadows;
    /// <summary>
    /// Shadow-map taps per side (<c>DUI_SHADOW_GRID</c>): 1 to 4 = 1, 4, 9 or 16 samples, built into the program; 0 = the
    /// renderer's default. Only programs that read shadow maps carry it.
    /// </summary>
    public byte ShadowGrid;

    public string this[Slot slot] => Texts[(int)slot];

    public bool IsEmpty => !Lit && !Cut && !Skinned && !Morph && !OwnStreams && Finish == 0 && Shadows == 0 && ShadowGrid == 0 && Texts.All(t => t == null);

    /// <summary>These slots with the ones <paramref name="over"/> sets in their place (a material's over its model's).</summary>
    public Slots With(Slots over)
    {
        if (over == null || over.IsEmpty)
            return this;
        // Asked per surface per frame: every answer is kept (slots never change once made), so objects with
        // different materials in one frame (a scene, particle sets) never make new slots.
        _with ??= new List<(Slots Over, Slots Result)>(2);
        foreach (var (o, r) in _with)
            if (o == over)
                return r;
        var s = new Slots { Lit = Lit, Cut = Cut, Skinned = Skinned, Finish = Finish, Shadows = Shadows, ShadowGrid = ShadowGrid };
        for (var i = 0; i < 5; i++)
            s.Texts[i] = over.Alone ? over.Texts[i] : over.Texts[i] ?? Texts[i];
        // slots made anew every frame by an app would grow it: past 32 answers it starts over
        if (_with.Count >= 32)
            _with.Clear();
        _with.Add((over, s));
        return s;
    }

    List<(Slots Over, Slots Result)> _with;
    int _hash;

    public Slots Set(Slot slot, string sksl)
    {
        var s = new Slots { Lit = Lit, Cut = Cut, Alone = Alone, Skinned = Skinned, Finish = Finish, Shadows = Shadows, ShadowGrid = ShadowGrid };
        Texts.CopyTo(s.Texts, 0);
        s.Texts[(int)slot] = string.IsNullOrEmpty(sksl) ? null : sksl;
        return s;
    }

    public Slots WithLit(bool lit)
    {
        if (lit == Lit)
            return this;
        var s = new Slots { Lit = lit, Cut = Cut, Skinned = Skinned, Finish = Finish, Shadows = Shadows, ShadowGrid = ShadowGrid };
        Texts.CopyTo(s.Texts, 0);
        return s;
    }

    /// <summary>These slots in the program that cuts, or the one that never does (asked per surface: kept).</summary>
    public Slots WithCut(bool cut)
    {
        if (cut == Cut)
            return this;
        if (_other == null)
        {
            _other = new Slots { Lit = Lit, Cut = cut, Skinned = Skinned, Finish = Finish, Shadows = Shadows, ShadowGrid = ShadowGrid, _other = this };
            Texts.CopyTo(_other.Texts, 0);
        }
        return _other;
    }

    Slots _other;

    /// <summary>These slots in the program with clear coat and brushing, or with <paramref name="glass"/> too (asked per surface: kept).</summary>
    public Slots WithFinish(bool glass = false)
    {
        var finish = (byte)(glass ? 2 : 1);
        if (Finish >= finish)
            return this;

        ref var made = ref glass ? ref _glass : ref _finish;
        if (made == null)
        {
            var s = new Slots { Lit = Lit, Cut = Cut, Alone = Alone, Skinned = Skinned, Finish = finish, Shadows = Shadows, ShadowGrid = ShadowGrid };
            Texts.CopyTo(s.Texts, 0);
            made = s;
        }

        return made;
    }

    Slots _finish, _glass;

    /// <summary>These slots in the program that moves a surface's animated shapes, asked last, after the other variants (asked per surface: kept).</summary>
    public Slots WithMorph()
    {
        if (Morph)
            return this;

        if (_morph == null)
        {
            var s = new Slots { Lit = Lit, Cut = Cut, Alone = Alone, Skinned = Skinned, Finish = Finish, Morph = true, OwnStreams = OwnStreams, Shadows = Shadows, ShadowGrid = ShadowGrid };
            Texts.CopyTo(s.Texts, 0);
            _morph = s;
        }

        return _morph;
    }

    Slots _morph;

    /// <summary>These slots in the program that reads vertex colors and the maps' own texture coordinates, asked after the other variants and before <see cref="WithMorph"/> (asked per surface: kept).</summary>
    public Slots WithOwnStreams()
    {
        if (OwnStreams)
            return this;

        if (_own == null)
        {
            var s = new Slots { Lit = Lit, Cut = Cut, Alone = Alone, Skinned = Skinned, Finish = Finish, OwnStreams = true, Shadows = Shadows, ShadowGrid = ShadowGrid };
            Texts.CopyTo(s.Texts, 0);
            _own = s;
        }

        return _own;
    }

    Slots _own;

    /// <summary>
    /// These slots in the program variant drawing skinned meshes or not, reading <paramref name="shadows"/> maps (0 to 2)
    /// with <paramref name="grid"/> taps per side (0 = the renderer's default; ignored without maps).
    /// Asked per surface per frame: each variant is made once and kept.
    /// </summary>
    public Slots Variant(bool skinned, int shadows, int grid = 0)
    {
        shadows = Math.Clamp(shadows, 0, 2);
        grid = shadows == 0 ? 0 : Math.Clamp(grid, 0, 4);
        if (skinned == Skinned && shadows == Shadows && grid == ShadowGrid)
            return this;
        var root = _base ?? this;
        var i = ((skinned ? 3 : 0) + shadows) * 5 + grid;
        var made = root._variants ??= new Slots[30];
        if (made[i] == null)
        {
            var s = new Slots { Lit = root.Lit, Cut = root.Cut, Alone = root.Alone, Skinned = skinned, Finish = root.Finish, Shadows = (byte)shadows, ShadowGrid = (byte)grid, _base = root };
            root.Texts.CopyTo(s.Texts, 0);
            made[i] = s;
        }
        return made[i];
    }

    Slots _base;
    Slots[] _variants;

    /// <summary>A slot uses <paramref name="name"/>. Asked per object every frame: no allocation.</summary>
    public bool Reads(string name)
    {
        foreach (var t in Texts)
            if (t != null && t.Contains(name, StringComparison.Ordinal))
                return true;
        return false;
    }

    public bool Equals(Slots other) => ReferenceEquals(this, other) || other != null && Lit == other.Lit && Cut == other.Cut && Alone == other.Alone
        && Skinned == other.Skinned && Finish == other.Finish && Morph == other.Morph && OwnStreams == other.OwnStreams && Shadows == other.Shadows && ShadowGrid == other.ShadowGrid && Texts.AsSpan().SequenceEqual(other.Texts);

    public override bool Equals(object obj) => obj is Slots s && Equals(s);

    public override int GetHashCode()
    {
        if (_hash != 0)
            return _hash;
        var h = new HashCode();
        h.Add(Lit);
        h.Add(Cut);
        h.Add(Alone);
        h.Add(Skinned);
        h.Add(Finish);
        h.Add(Morph);
        h.Add(OwnStreams);
        h.Add(Shadows);
        h.Add(ShadowGrid);
        foreach (var t in Texts)
            h.Add(t);
        return _hash = h.ToHashCode() | 1;
    }
}

/// <summary>A uniform an SkSL slot declares, hoisted out of its text: declared once for all slots.</summary>
internal readonly record struct Decl(string Type, string Name, string Array);

/// <summary>
/// The SkSL of a slot made ready for GLSL: its uniforms taken out, its own top-level names renamed around it with
/// <c>#define</c>s so several slots live in one shader, <c>child.eval(p)</c> made <c>dui_eval(child, p)</c>. The same
/// text pass as DrawnUI for Rust's <c>shaders.rs</c>.
/// </summary>
internal static class Shaders3D
{
    static readonly string[] SlotNames = { "glow", "color", "normal", "movement", "alpha" };

    public static string Name(this Slot slot) => SlotNames[(int)slot];

    /// <summary>
    /// The alpha under which a surface's fragments are cut away (<c>discard</c>): its glTF MASK cutoff, 0.02 where a
    /// fragment can come out (nearly) transparent, 0 where none can. Surfaces at 0 draw through programs without
    /// <c>discard</c>, which keep the GPU's early depth test: on tiled mobile GPUs a <c>discard</c> anywhere in a program
    /// turns it off for all its pixels. Errs toward cutting. Same as DrawnUI for Rust's <c>render::cut_of</c>.
    /// </summary>
    internal static float CutOf(Material3D material, in MaterialOverride changed, Scene3D scene, Slots slots)
    {
        const float low = 0.02f;
        if (material != null && material.Mask >= 0)
            return material.Mask;
        if ((material?.Blend ?? false) || slots[Slot.Color] != null || slots[Slot.Alpha] != null)
            return low;
        var alpha = changed.HasColor ? changed.Color.W : material?.Color.W ?? 1;
        var texel = changed.Image != null ? changed.Image.Pixels.MinAlpha
            : material != null && material.Texture >= 0 && material.Texture < scene.Images.Length ? scene.Images[material.Texture].MinAlpha : 255;
        return alpha * texel / 255f < low ? low : 0;
    }


    /// <summary>Swaps y and z: from a model's axes (y up, z toward the front) to the lights' (y toward the front, z up), and back.</summary>
    public static readonly System.Numerics.Matrix4x4 SwapYZ = new(1, 0, 0, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 1);

    /// <summary>The 3D inputs: declared as uniforms in a slot's text, the surface point's own values in 3D.</summary>
    public static readonly string[] Inputs = { "iPosition", "iNormal", "iViewDirection" };

    public static string SlotCode(Slot slot, string sksl, List<Decl> decls) => Glsl(slot, sksl, decls);

    /// <summary>A library's SkSL (<see cref="Lights.Sksl"/>): its uniforms taken out, its names kept.</summary>
    public static string LibraryCode(string sksl, List<Decl> decls) => Glsl(null, sksl, decls);

    static string Glsl(Slot? slot, string sksl, List<Decl> decls)
    {
        var src = sksl;
        var output = src.ToCharArray();
        var names = new List<string>();
        var children = new List<string>();
        int i = 0, depth = 0, start = 0;
        var clean = new StringBuilder();
        while (i < src.Length)
        {
            var c = src[i];
            if (c == '/' && i + 1 < src.Length && src[i + 1] == '/')
            {
                while (i < src.Length && src[i] != '\n')
                    i++;
                continue;
            }
            if (c == '/' && i + 1 < src.Length && src[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < src.Length && !(src[i] == '*' && src[i + 1] == '/'))
                    i++;
                i += 2;
                continue;
            }
            if (c == '#' && depth == 0 && string.IsNullOrWhiteSpace(clean.ToString()))
            {
                // A preprocessor line stays as it is.
                while (i < src.Length && src[i] != '\n')
                    i++;
                start = i;
                continue;
            }
            if (depth == 0)
                clean.Append(c);
            if (c == '{')
                depth++;
            else if (c == '}')
            {
                depth--;
                if (depth == 0)
                {
                    Item(clean.ToString(), start, i + 1, output, names, children, decls);
                    clean.Clear();
                    start = i + 1;
                }
            }
            else if (c == ';' && depth == 0)
            {
                Item(clean.ToString(), start, i + 1, output, names, children, decls);
                clean.Clear();
                start = i + 1;
            }
            i++;
        }
        var body = new string(output);
        foreach (var child in children)
            body = body.Replace(child + ".eval(", "dui_eval(" + child + ", ");
        if (slot == null)
            return $"#line 1 9\n{body}\n";
        var prefix = "dui_" + slot.Value.Name();
        var code = new StringBuilder();
        foreach (var name in names)
            code.Append("#define ").Append(name).Append(' ').Append(name == "main" ? prefix : prefix + "_" + name).Append('\n');
        code.Append("#line 1 ").Append((int)slot.Value + 1).Append('\n').Append(body).Append('\n');
        foreach (var name in names)
            code.Append("#undef ").Append(name).Append('\n');
        return code.ToString();
    }

    static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>One top-level item: a uniform is taken out, a function, constant or struct gives its name.</summary>
    static void Item(string cleanText, int start, int end, char[] output, List<string> names, List<string> children, List<Decl> decls)
    {
        var text = cleanText.Trim();
        var words = SplitWords(text);
        void Add(string name)
        {
            if (!string.IsNullOrEmpty(name) && !names.Contains(name))
                names.Add(name);
        }
        if (words.Count == 0)
            return;
        switch (words[0])
        {
            case "uniform":
                {
                    var rest = text.Substring("uniform".Length).Trim().TrimEnd(';');
                    var cut = rest.IndexOfAny(new[] { ' ', '\t', '\r', '\n' });
                    var type = cut < 0 ? rest : rest[..cut];
                    var list = cut < 0 ? "" : rest[(cut + 1)..];
                    foreach (var part in list.Split(','))
                    {
                        var one = new string(part.Where(ch => !char.IsWhiteSpace(ch)).ToArray());
                        var at = one.IndexOf('[');
                        var (name, array) = at >= 0 ? (one[..at], one[at..]) : (one, "");
                        if (name.Length == 0)
                            continue;
                        if (type == "shader" && !children.Contains(name))
                            children.Add(name);
                        if (!decls.Any(d => d.Name == name))
                            decls.Add(new Decl(type, name, array));
                    }
                    // Blanked, lines kept: errors still point at the line written.
                    for (var k = start; k < end; k++)
                        if (output[k] != '\n')
                            output[k] = ' ';
                    break;
                }
            case "struct":
                Add(words.Count > 1 ? words[1] : "");
                break;
            default:
                {
                    // A function: the name before its `(`; a constant or variable: the name before its `=`, `[` or `;`.
                    var paren = text.IndexOf('(');
                    var assign = text.IndexOfAny(new[] { '=', '[', ';' });
                    var cutAt = paren >= 0 && assign >= 0 ? (assign < paren ? assign : paren) : paren >= 0 ? paren : assign >= 0 ? assign : text.Length;
                    var head = text[..cutAt].TrimEnd();
                    var k = head.Length;
                    while (k > 0 && IsWord(head[k - 1]))
                        k--;
                    Add(head[k..]);
                    break;
                }
        }
    }

    static List<string> SplitWords(string text)
    {
        var words = new List<string>();
        var w = new StringBuilder();
        foreach (var c in text)
        {
            if (IsWord(c))
                w.Append(c);
            else if (w.Length > 0)
            {
                words.Add(w.ToString());
                w.Clear();
            }
        }
        if (w.Length > 0)
            words.Add(w.ToString());
        return words;
    }

    /// <summary><c>uniform</c> lines for <paramref name="decls"/>, SkSL children as GLSL samplers; the 3D inputs left out.</summary>
    public static string GlslDeclarations(IEnumerable<Decl> decls)
    {
        var sb = new StringBuilder();
        foreach (var d in decls)
        {
            if (Inputs.Contains(d.Name))
                continue;
            sb.Append("uniform ").Append(d.Type == "shader" ? "sampler2D" : d.Type).Append(' ').Append(d.Name).Append(d.Array).Append(";\n");
        }
        return sb.ToString();
    }

    /// <summary>
    /// How the values of a hoisted uniform are written: float components per element (-n for an n x n matrix), ints when
    /// true; null = not written from the app (a child, a struct).
    /// </summary>
    public static (int Components, bool Ints)? Kind(string type) => type switch
    {
        "float" or "half" => (1, false),
        "float2" or "half2" or "vec2" => (2, false),
        "float3" or "half3" or "vec3" => (3, false),
        "float4" or "half4" or "vec4" => (4, false),
        "float2x2" or "half2x2" or "mat2" => (-2, false),
        "float3x3" or "half3x3" or "mat3" => (-3, false),
        "float4x4" or "half4x4" or "mat4" => (-4, false),
        "int" or "bool" => (1, true),
        "int2" or "ivec2" => (2, true),
        "int3" or "ivec3" => (3, true),
        "int4" or "ivec4" => (4, true),
        _ => null,
    };
}

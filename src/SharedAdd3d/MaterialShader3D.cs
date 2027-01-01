#if WORLD3D_METAL
#define WORLD_METAL
#endif
#if OPENTK || BROWSER || WPF || WINUI || WINDOWS || WORLD_METAL || ANDROID
#nullable enable
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;

namespace DrawnUi.Add3d;

/// <summary>
/// The look of a World3D material in SkSL: one text for OpenGL, WebGL2, Vulkan and Metal. Light, shadows, fog,
/// reflections and depth stay the library's work, the text holds only what is different:
/// <c>void surface(inout Surface3D s)</c> changes color, normal or roughness before light; <c>light</c>, <c>mirror</c>,
/// <c>added</c> and <c>finish</c> follow the light to the picture; <c>vertex</c> and <c>place</c> move points, shadows with
/// them. <see cref="World3DGl.SetMaterialShader"/> gives it to a material. Functions, inputs and helpers are listed in
/// World3D-native.md, section "Materials in SkSL".
/// </summary>
public sealed unsafe class MaterialShader3D
{
    readonly List<string> _records = new();
    bool _checked;

    /// <summary>
    /// The texts are read as one: they share helper functions and uniforms. Only the hooks may repeat, and run in this
    /// order.
    /// </summary>
    public MaterialShader3D(params string[] texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        foreach (var text in texts)
            With(text);
    }

    /// <summary>One more text, after the ones before.</summary>
    public MaterialShader3D With(string sksl) => Add('T', "", sksl);

    /// <summary>
    /// One more text that is there only while the material has this picture (<see cref="World3DGl.SetMap(int, string, Texture3D, bool)"/>):
    /// without it, neither its code nor its reads are in the program.
    /// </summary>
    public MaterialShader3D When(string picture, string sksl)
    {
        ArgumentException.ThrowIfNullOrEmpty(picture);
        return Add('W', picture, sksl);
    }

    /// <summary>
    /// Gives <c>const bool NAME = false;</c> of the texts another value: what it turns off is not in the program. One text
    /// can then serve several materials.
    /// </summary>
    public MaterialShader3D Fixed(string name, bool value) => Add('B', name, value ? "1" : "0");

    /// <inheritdoc cref="Fixed(string, bool)"/>
    public MaterialShader3D Fixed(string name, int value) => Add('I', name, value.ToString(CultureInfo.InvariantCulture));

    /// <inheritdoc cref="Fixed(string, bool)"/>
    public MaterialShader3D Fixed(string name, float value) => Add('F', name, value.ToString("R", CultureInfo.InvariantCulture));

    /// <summary>
    /// An unlit material's color and alpha go out exactly as <c>surface</c> sets them: no haze, no display encoding, no
    /// multiplying by alpha.
    /// </summary>
    public MaterialShader3D Raw() => Add('R', "", "");

    MaterialShader3D Add(char kind, string name, string value)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(value);
        if (name.AsSpan().IndexOfAny('\t', '\0') >= 0 || value.Contains('\0'))
            throw new ArgumentException("A shader text or name holds a zero character or a tab in its name.");

        _records.Add($"{kind}{name}\t{value}");
        _checked = false;
        return this;
    }

    /// <summary>
    /// Compiles the texts as Skia compiles a 2D effect, and throws with the number of the text (from 1) and its line when
    /// one is wrong. <see cref="World3DGl.SetMaterialShader"/> does it the first time.
    /// </summary>
    public void Check()
    {
        var native = Make();
        try
        {
            Check(native);
        }
        finally
        {
            dui_material_shader_free_v1(native);
        }
    }

    /// <summary>The native shader, its texts checked once. The caller frees it.</summary>
    internal nint Use()
    {
        var native = Make();
        try
        {
            if (!_checked)
                Check(native);
        }
        catch
        {
            dui_material_shader_free_v1(native);
            throw;
        }

        return native;
    }

    internal static void Free(nint native) => dui_material_shader_free_v1(native);

    nint Make()
    {
        var bytes = Encoding.UTF8.GetBytes(string.Join('\0', _records));
        fixed (byte* p = bytes)
        {
            var native = _records.Count == 0 ? 0 : dui_material_shader_v1(p, (uint)bytes.Length);
            return native != 0 ? native : throw new ArgumentException("A material shader needs at least one SkSL text.");
        }
    }

    void Check(nint native)
    {
        // With every picture, and with none: a text of When is checked alone with the others.
        foreach (var all in new[] { 1u, 0u })
        {
            var length = dui_material_shader_text_v1(native, all, out var at);
            using var effect = SKRuntimeEffect.CreateShader(Encoding.UTF8.GetString(at, (int)length), out var errors);
            if (effect == null)
                Wrong(native, all, string.IsNullOrEmpty(errors) ? "the SkSL does not compile" : errors);
        }

        Wrong(native, 0, "");
        _checked = true;
    }

    /// <summary>Throws what the library says about Skia's <paramref name="log"/>, or without one about the texts.</summary>
    static void Wrong(nint native, uint all, string log)
    {
        var bytes = Encoding.UTF8.GetBytes(log);
        fixed (byte* p = bytes)
        {
            var length = dui_material_shader_check_v1(native, all, p, (uint)bytes.Length, out var at);
            if (length > 0)
                throw new ArgumentException($"Material SkSL: {Encoding.UTF8.GetString(at, (int)length)}");
        }
    }

    const string Dll = World3DGl.Dll;

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    static extern nint dui_material_shader_v1(byte* records, uint length);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    static extern uint dui_material_shader_text_v1(nint shader, uint all, out byte* text);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    static extern uint dui_material_shader_check_v1(nint shader, uint all, byte* log, uint length, out byte* text);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    static extern void dui_material_shader_free_v1(nint shader);
}

public sealed unsafe partial class World3DGl
{
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    static extern uint dui_world_material_shader_v1(ulong id, uint index, nint shader);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    static extern uint dui_world_values_v1(ulong id, uint index, byte* name, uint nameLength, float* values, uint parts, uint count);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    static extern uint dui_world_named_map_v1(ulong id, uint index, byte* name, uint nameLength, int width, int height, byte* rgba, uint repeat);

    /// <summary>
    /// Gives a material a look written in SkSL, the same text on every graphics system; null restores the library's own.
    /// Its uniforms come from <see cref="SetUniform(int, string, ReadOnlySpan{float})"/> and <see cref="SetSceneUniform(string, ReadOnlySpan{float})"/>, its
    /// pictures from <see cref="SetMap(int, string, Texture3D, bool)"/>. Throws with text and line when the SkSL is wrong.
    /// To change it while the world is drawn without a frame waiting for the new program, see <see cref="PrepareState"/>.
    /// </summary>
    public void SetMaterialShader(int index, MaterialShader3D? shader)
    {
        Check();
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        var native = shader?.Use() ?? 0;
        try
        {
            if (dui_world_material_shader_v1(_id, (uint)index, native) == 0)
                throw new ArgumentException("Expected a renderable material group.", nameof(index));
        }
        finally
        {
            if (native != 0)
                MaterialShader3D.Free(native);
        }

        _hasHooks |= shader != null;
    }

    /// <summary>Sets an array of a material's SkSL: <c>uniform float4 lamps[16];</c>, up to 1024 vectors.</summary>
    public void SetUniform(int index, string name, ReadOnlySpan<Vector4> values)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        SetValues((uint)index, name, MemoryMarshal.Cast<Vector4, float>(values), 4);
    }

    /// <summary>Sets a <c>float4x4</c> of a material's SkSL.</summary>
    public void SetUniform(int index, string name, in Matrix4x4 value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        SetValues((uint)index, name, MemoryMarshal.Cast<Matrix4x4, float>(new ReadOnlySpan<Matrix4x4>(in value)), 16);
    }

    /// <summary>Sets a value of 1 to 4 floats for the SkSL of every material in this world that declares it.</summary>
    public void SetSceneUniform(string name, params ReadOnlySpan<float> values) => SetValues(uint.MaxValue, name, values, values.Length);

    /// <summary>Sets an array for the SkSL of every material in this world that declares it, up to 1024 vectors.</summary>
    public void SetSceneUniform(string name, ReadOnlySpan<Vector4> values) => SetValues(uint.MaxValue, name, MemoryMarshal.Cast<Vector4, float>(values), 4);

    /// <summary>Sets a <c>float4x4</c> for the SkSL of every material in this world that declares it.</summary>
    public void SetSceneUniform(string name, in Matrix4x4 value) =>
        SetValues(uint.MaxValue, name, MemoryMarshal.Cast<Matrix4x4, float>(new ReadOnlySpan<Matrix4x4>(in value)), 16);

    void SetValues(uint index, string name, ReadOnlySpan<float> values, int parts)
    {
        Check();
        ArgumentException.ThrowIfNullOrEmpty(name);
        // Called per frame: the name goes over without a garbage-collected array.
        Span<byte> utf8 = stackalloc byte[Math.Min(name.Length * 3, 768)];
        if (!Encoding.UTF8.TryGetBytes(name, utf8, out var length))
            throw new ArgumentException("The name is too long.", nameof(name));

        fixed (byte* n = utf8)
        fixed (float* v = values)
            if (parts == 0 || dui_world_values_v1(_id, index, n, (uint)length, v, (uint)parts, (uint)(values.Length / parts)) == 0)
                throw new ArgumentException("Invalid group, or not 1 to 4 finite values, a matrix or up to 1024 vectors.");
    }

    /// <summary>
    /// Gives a material a picture its SkSL reads by this name (<c>uniform shader moss;</c>), or one of the library's own
    /// (<c>baseMap</c>...). Six pictures per material. A replacement keeps size and wrapping.
    /// </summary>
    public void SetMap(int index, string name, Texture3D texture, bool repeat = true)
    {
        CheckLive();
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(texture);
        var utf8 = Encoding.UTF8.GetBytes(name);
        fixed (byte* n = utf8)
        fixed (byte* p = texture.Pixels.Rgba)
            if (dui_world_named_map_v1(_id, (uint)index, n, (uint)utf8.Length, texture.Width, texture.Height, p, repeat ? 1u : 0u) == 0)
                throw new ArgumentException("Invalid group, name or incompatible texture.");
        GC.KeepAlive(texture);
    }
}
#endif

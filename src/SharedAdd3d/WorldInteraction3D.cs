#if MACOS || WORLD3D_METAL
#define WORLD_METAL
#endif
#if OPENTK || BROWSER || WPF || WINUI || WINDOWS || WORLD_METAL || ANDROID
#nullable enable
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.IO;

namespace DrawnUi.Add3d;

/// <summary>Index is a transform slot. Null material identifies a transform group. Parts and copies
/// with the same MaterialId share the material: SetMaterial or SetSurface on one shows on all.</summary>
public sealed record ImportedPart3D(int Index, string Name, string? Material, Matrix4x4 Local)
{
    public int? MaterialId { get; init; }
}

public sealed record ImportedModel3D(int Root, IReadOnlyList<ImportedPart3D> Parts, IReadOnlyList<string> Warnings)
{
    /// <summary>Lowest and highest corner of the model as the file poses it, in the space of Root.</summary>
    public (Vector3 Min, Vector3 Max) Bounds { get; init; }

    /// <summary>The file's animations, in its order.</summary>
    public IReadOnlyList<Clip3D> Clips { get; init; } = [];

    /// <summary>Plays Clips on this copy; null when the file has none.</summary>
    public Animator3D? Animator { get; init; }
}

/// <summary>Distance along ray from near plane. UV origin is top left.</summary>
public readonly record struct WorldHit3D(int Index, int Triangle, Vector3 Point, Vector2 UV, float Distance);

public sealed unsafe partial class World3DGl
{
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_import_glb_copies_v2(ulong id, byte* data, uint length, uint copies, out byte* result);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_pick_v1(ulong id, float x, float y, float aspect, uint* ids, float* values);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_animate_v1(ulong id, float seconds);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_animator_v1(ulong id, uint animator, uint op, uint clip, float value, Animator3D.State* state);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_glass_v1(ulong id, uint index, uint on);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_transform_v1(ulong id, uint index, Matrix4x4* result);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_material_v1(ulong id, uint index, float* values);

    List<ImportedPart3D>? _imported;

    /// <summary>One frame of time for every clip, before the frame is drawn. Animated models stand
    /// still without it.</summary>
    public void AdvanceAnimations(float seconds)
    {
        if (!float.IsFinite(seconds))
            throw new ArgumentOutOfRangeException(nameof(seconds));

        CheckLive();
        if (dui_world_animate_v1(_id, seconds) == 0)
            throw new InvalidOperationException("Animations require a live world on its render thread.");
    }

    internal Animator3D.State RunAnimator(uint animator, uint op, uint clip, float value)
    {
        CheckLive();
        Animator3D.State state;
        if (dui_world_animator_v1(_id, animator, op, clip, value, &state) == 0)
            throw new InvalidOperationException("The clip player's world is not live on this thread.");

        return state;
    }

    /// <summary>Thin glass, for windows and lamp covers: the alpha of the material's color and base map
    /// dims only the tint and what is seen through. Sun and lamp highlights, sky reflection
    /// (SetSurface reflection) and clear coat keep full strength, stronger at grazing angles. The
    /// tint's alpha still fades the whole pane. One blended draw, no refraction. Call after
    /// SetSurface. ImportGlb sets it for KHR_materials_transmission.</summary>
    public void SetGlass(int index, bool on = true)
    {
        Check();
        if (index < 0 || dui_world_glass_v1(_id, (uint)index, on ? 1u : 0u) == 0)
            throw new ArgumentException("Expected a drawn slot.", nameof(index));
    }

    /// <summary>Where a slot is in the world, its parents included, as the last frame placed it.</summary>
    public Matrix4x4 WorldTransform(int index)
    {
        CheckLive();
        if ((uint)index >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(index));

        Matrix4x4 result;
        if (dui_world_transform_v1(_id, (uint)index, &result) == 0)
            throw new InvalidOperationException("World3D rejected the transform request.");

        return result;
    }

    /// <summary>Take a slot out of its parent, its children with it: a bumper that comes off a car.
    /// Store the result in Transforms[index] to leave it where it is, and move it from there.</summary>
    public Matrix4x4 Detach(int index)
    {
        var place = WorldTransform(index);
        SetParent(index, null);
        return place;
    }

    /// <summary>Change the material a slot draws with, for every slot that shares it. Color is linear
    /// RGB and alpha, a texture multiplies it. Null keeps a value. Use SetTint for one copy only.</summary>
    public void SetMaterial(int index, Vector4? color = null, float? metallic = null, float? roughness = null)
    {
        Check();
        float* values = stackalloc float[6];
        var c = color ?? new Vector4(float.NaN);
        for (int i = 0; i < 4; i++)
            values[i] = c[i];

        values[4] = metallic ?? float.NaN;
        values[5] = roughness ?? float.NaN;
        if (index < 0 || dui_world_material_v1(_id, (uint)index, values) == 0)
            throw new ArgumentException("Expected a drawn slot and finite values from zero up.");
    }


    /// <summary>Register a GLB during Build: solid, cut-out and see-through materials, skins and
    /// animations (Animator). Root moves the whole asset. Each named primitive has a slot for SetTint
    /// or SetVisible. Resources live with this world.</summary>
    public ImportedModel3D ImportGlb(ReadOnlySpan<byte> glb) => ImportGlbCopies(glb, 1)[0];

    /// <summary>Import once with independent transforms, tints, poses and clip times for each copy.
    /// Copies share geometry, textures and materials within this call.</summary>
    public ImportedModel3D[] ImportGlbCopies(ReadOnlySpan<byte> glb, int copies)
    {
        if (copies < 1 || copies > 1_000_000) throw new ArgumentOutOfRangeException(nameof(copies));
        CheckLive();
        if (glb.IsEmpty) throw new InvalidDataException("Cannot import GLB: file is empty.");
        UseKtx2();
        byte* result;
        uint length;
        fixed (byte* bytes = glb)
            length = dui_world_import_glb_copies_v2(_id, bytes, (uint)glb.Length, (uint)copies, out result);
        return Imported(result, length, copies);
    }

    ImportedModel3D[] Imported(byte* result, uint length, int copies)
    {
        if (length == 0) throw new InvalidOperationException("GLB import requires a live world on its render thread.");
        using var stream = new UnmanagedMemoryStream(result, length);
        using var reader = new BinaryReader(stream);
        string Text() => Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32()));
        float F() => reader.ReadSingle();
        if (!reader.ReadBoolean()) throw new InvalidDataException(Text());
        int root = Count;
        var parts = new ImportedPart3D[reader.ReadInt32()];
        for (int i = 0; i < parts.Length; ++i)
        {
            string name = Text();
            string? material = reader.ReadBoolean() ? Text() : null;
            int materialId = reader.ReadInt32();
            var local = new Matrix4x4(F(), F(), F(), F(), F(), F(), F(), F(),
                                      F(), F(), F(), F(), F(), F(), F(), F());
            parts[i] = new(root + i + 1, name, material, local) { MaterialId = materialId < 0 ? null : materialId };
        }
        var bounds = (new Vector3(F(), F(), F()), new Vector3(F(), F(), F()));
        int animator = reader.ReadInt32();
        var list = new Clip3D[reader.ReadInt32()];
        for (int i = 0; i < list.Length; ++i)
            list[i] = new(Text(), F());
        var clips = Array.AsReadOnly(list);
        var warnings = new string[reader.ReadInt32()];
        for (int i = 0; i < warnings.Length; ++i) warnings[i] = Text();
        var models = new ImportedModel3D[copies];
        var notes = Array.AsReadOnly(warnings);
        for (int i = 0; i < copies; i++)
        {
            var slots = i == 0 ? parts : new ImportedPart3D[parts.Length];
            if (i > 0)
                for (int j = 0; j < parts.Length; j++)
                    slots[j] = parts[j] with { Index = Count + j + 1 };
            (_imported ??= new()).AddRange(slots);
            models[i] = new(Count, Array.AsReadOnly(slots), notes)
            {
                Bounds = bounds,
                Clips = clips,
                Animator = animator < 0 ? null : new(this, (uint)(animator + i), clips),
            };
            Count += parts.Length + 1;
        }
        return models;
    }

    /// <summary>Initial pose for direct Render users. SkiaWorld3D does this automatically.</summary>
    public void InitializeTransforms(Span<Matrix4x4> transforms)
    {
        if (transforms.Length != Count) throw new ArgumentException("Provide one transform per slot.");
        transforms.Fill(Matrix4x4.Identity);
        if (_imported != null)
            foreach (var part in _imported) transforms[part.Index] = part.Local;
    }

    /// <summary>Pick opaque triangles from most recently submitted world pose on render thread.
    /// Use normalized coordinates from top left and viewport width/height. Excludes blended,
    /// cutout, billboard and custom vertex draws. No GPU readback.</summary>
    public WorldHit3D? Pick(float x, float y, float aspect)
    {
        CheckLive();
        if (!float.IsFinite(aspect) || aspect <= 0) throw new ArgumentOutOfRangeException(nameof(aspect));
        uint* ids = stackalloc uint[2];
        float* data = stackalloc float[6];
        uint status = dui_world_pick_v1(_id, x, y, aspect, ids, data);
        if (status == 0) throw new InvalidOperationException("Picking requires a live world on its render thread.");
        if (status == 1) return null;
        return new WorldHit3D((int)ids[0], (int)ids[1], new(data[0], data[1], data[2]),
                              new(data[3], data[4]), data[5]);
    }
}
#endif

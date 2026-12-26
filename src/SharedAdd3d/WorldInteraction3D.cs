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

/// <summary>Index is a transform slot. Null material identifies a transform group.</summary>
public sealed record ImportedPart3D(int Index, string Name, string? Material, Matrix4x4 Local);
public sealed record ImportedModel3D(int Root, IReadOnlyList<ImportedPart3D> Parts, IReadOnlyList<string> Warnings);
/// <summary>Distance along ray from near plane. UV origin is top left.</summary>
public readonly record struct WorldHit3D(int Index, int Triangle, Vector3 Point, Vector2 UV, float Distance);

public sealed unsafe partial class World3DGl
{
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_import_glb_copies_v1(ulong id, byte* data, uint length, uint copies, out byte* result);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_pick_v1(ulong id, float x, float y, float aspect, uint* ids, float* values);

    List<ImportedPart3D>? _imported;

    /// <summary>Register an opaque static GLB during Build. Root moves the whole asset.
    /// Each named primitive has a slot for SetTint or SetVisible. Resources live with this world.</summary>
    public ImportedModel3D ImportGlb(ReadOnlySpan<byte> glb) => ImportGlbCopies(glb, 1)[0];

    /// <summary>Import once with independent transforms and tints for each copy.
    /// Copies share geometry, textures and materials within this call.</summary>
    public ImportedModel3D[] ImportGlbCopies(ReadOnlySpan<byte> glb, int copies)
    {
        if (copies < 1 || copies > 1_000_000) throw new ArgumentOutOfRangeException(nameof(copies));
        CheckLive();
        if (glb.IsEmpty) throw new InvalidDataException("Cannot import GLB: file is empty.");
        byte* result;
        uint length;
        fixed (byte* bytes = glb)
            length = dui_world_import_glb_copies_v1(_id, bytes, (uint)glb.Length, (uint)copies, out result);
        if (length == 0) throw new InvalidOperationException("GLB import requires a live world on its render thread.");
        using var stream = new UnmanagedMemoryStream(result, length);
        using var reader = new BinaryReader(stream);
        string Text() => Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32()));
        if (!reader.ReadBoolean()) throw new InvalidDataException(Text());
        int root = Count;
        var parts = new ImportedPart3D[reader.ReadInt32()];
        for (int i = 0; i < parts.Length; ++i)
        {
            string name = Text();
            string? material = reader.ReadBoolean() ? Text() : null;
            float F() => reader.ReadSingle();
            var local = new Matrix4x4(F(), F(), F(), F(), F(), F(), F(), F(),
                                      F(), F(), F(), F(), F(), F(), F(), F());
            parts[i] = new(root + i + 1, name, material, local);
        }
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
            models[i] = new(Count, Array.AsReadOnly(slots), notes);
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

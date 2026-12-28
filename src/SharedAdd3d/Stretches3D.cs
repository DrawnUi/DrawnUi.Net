#if MACOS || WORLD3D_METAL
#define WORLD_METAL
#endif

#if OPENTK || BROWSER || WPF || WINUI || WINDOWS || WORLD_METAL || ANDROID
#nullable enable
using System.Numerics;
using System.Runtime.InteropServices;

namespace DrawnUi.Add3d;

/// <summary>How <see cref="World3DGl.AddStretches"/> cuts a surface. Lengths are in the surface's own units.</summary>
/// <param name="Size">Side of one stretch on the ground (X and Z). Infinity: one stretch.</param>
/// <param name="Far">Distance from the camera to the nearest point of a stretch at which it turns simple.
/// Infinity: no simple versions.</param>
/// <param name="Error">How far the simple version may leave the true surface. About one pixel at Far stays unseen:
/// Far * 2 * tan(field of view / 2) / picture height.</param>
/// <param name="FarMaterial">Index of an object whose material the simple versions take, one that reads fewer
/// pictures; hide that object with SetVisible. Null keeps the material.</param>
public readonly record struct Stretches3D(float Size = 128, float Far = 250, float Error = .4f, int? FarMaterial = null)
{
    public Stretches3D() : this(Size: 128)
    {
    }
}

public sealed unsafe partial class World3DGl
{
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_stretches_v1(ulong id, int count, Vector3* positions, Vector3* normals, Vector2* uvs,
        uint* indices, int indexCount, float* material, float* cut, int farMaterial);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_distant_range_v1(ulong id, int index, float near, float far);

    /// <summary>
    /// Adds a big surface that never bends (terrain, road, walls) in stretches of ground: only the stretches in view
    /// are drawn, and far ones as a simple version that meets the full ones without a gap. It is one object like any
    /// other: one transform, and SetMap, SetSurface, SetWetness, SetTint, SetVisible and PlaceMark work on all of it.
    /// Call it in Build, the simple versions are made in the call. SetDistantRange moves the distance later.
    /// </summary>
    public int AddStretches(Mesh3D mesh, Vector3 linearRgb, in Stretches3D cut, float metallic = 0, float roughness = .5f,
        float coat = 0, float coatRoughness = .1f, float reflection = 0)
    {
        CheckLive();
        ArgumentNullException.ThrowIfNull(mesh);
        if (!(cut.Size > 0 && cut.Far > 0 && cut.Error >= 0 && float.IsFinite(cut.Error)))
            throw new ArgumentException("Stretches need a size and a distance above 0 and a finite error.", nameof(cut));

        if (cut.FarMaterial is { } far && (uint)far >= (uint)Count)
            throw new ArgumentException("FarMaterial is not an object of this world.", nameof(cut));

        // An older native library draws the surface whole.
        if (IsMissing(nameof(AddStretches)))
            return Add(mesh, linearRgb, 1, metallic, roughness, coat, coatRoughness, reflection);

        if (Count >= 1_000_000)
            throw new InvalidOperationException("Too many copies.");

        int n = mesh.Positions.Count;
        if (n != mesh.Normals.Count || (mesh.Uvs.Count != 0 && mesh.Uvs.Count != n))
            throw new ArgumentException("Mismatched mesh streams.", nameof(mesh));

        float* material = stackalloc float[] { linearRgb.X, linearRgb.Y, linearRgb.Z, metallic, roughness, coat, coatRoughness, reflection };
        float* lengths = stackalloc float[] { cut.Size, cut.Far, cut.Error };
        try
        {
            fixed (Vector3* positions = CollectionsMarshal.AsSpan(mesh.Positions), normals = CollectionsMarshal.AsSpan(mesh.Normals))
            fixed (Vector2* uvs = CollectionsMarshal.AsSpan(mesh.Uvs))
            fixed (uint* indices = CollectionsMarshal.AsSpan(mesh.Indices))
                if (dui_world_stretches_v1(_id, n, positions, normals, uvs, indices, mesh.Indices.Count, material, lengths, cut.FarMaterial ?? -1) == 0)
                    throw new ArgumentException("Invalid mesh or material, or FarMaterial is a group.");
        }
        catch (EntryPointNotFoundException)
        {
            Missing(nameof(AddStretches));
            return Add(mesh, linearRgb, 1, metallic, roughness, coat, coatRoughness, reflection);
        }

        return Count++;
    }

    /// <summary>
    /// Moves the distances of the far version an object has (<see cref="SetDistantLod"/>, <see cref="AddStretches"/>),
    /// for a quality setting: beyond <paramref name="far"/> the simple one, back to the full one inside
    /// <paramref name="near"/>. Infinity for both: always the full one. Nothing on an object without a far version.
    /// </summary>
    public void SetDistantRange(int index, float near, float far)
    {
        Check();
        if ((uint)index >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(index));

        if (!(near > 0 && near <= far))
            throw new ArgumentException("Require 0 < near <= far.");

        if (IsMissing(nameof(SetDistantRange)))
            return;

        try
        {
            dui_world_distant_range_v1(_id, index, near, far);
        }
        catch (EntryPointNotFoundException)
        {
            Missing(nameof(SetDistantRange));
        }
    }
}
#endif

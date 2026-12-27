#if MACOS || WORLD3D_METAL
#define WORLD_METAL
#endif

#if OPENTK || BROWSER || WPF || WINUI || WINDOWS || WORLD_METAL || ANDROID
#nullable enable
using System.Numerics;
using System.Runtime.InteropServices;

namespace DrawnUi.Add3d;

/// <summary>One projected mark (dirt, a crack, paint, grime): a picture thrown like a slide onto the surfaces inside
/// its box. Position is the middle of the box in the world; Direction the way the picture is thrown, into the
/// surface: down for a road; Up where the top of the picture points: along the road, up on a wall. Depth is how far
/// the box reaches along Direction, half of it to either side: more for bumpy ground, less near a second surface
/// behind the first.</summary>
public readonly record struct Mark3D(Vector3 Position, Vector3 Direction, Vector3 Up, float Width, float Height, float Depth = 1)
{
    /// <summary>Multiplies the picture; alpha is the strength of the mark.</summary>
    public Vector4 Color { get; init; } = Vector4.One;

    /// <summary>The part of the picture to use, for several marks on one picture: left, top, width and height as
    /// shares of it.</summary>
    public Vector4 Cell { get; init; } = new(0, 0, 1, 1);
}

public sealed unsafe partial class World3DGl
{
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_marks_v1(ulong id, uint triangles, float* settings);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_mark_v1(ulong id, uint index, int* on, uint count, float* values);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_mark_opacity_v1(ulong id, uint index, uint mark, float opacity);

    /// <summary>
    /// Room for projected marks that share one material, <paramref name="triangles"/> in all: one draw for all of them.
    /// Call it in Build; place marks whenever you like. It takes one transform like any object: identity for the
    /// ground, or give it a parent (<see cref="SetParent"/>), the body of a car, for dirt on that car. Set its picture
    /// with <see cref="SetMap"/> (Map.Base, straight alpha, transparent edges; Map.Normal works too) and its exposure
    /// with <see cref="SetSurface"/>.
    /// </summary>
    public int AddMarks(int triangles, float metallic = 0, float roughness = .8f)
    {
        CheckLive();
        if (triangles < 1 || triangles > 1_000_000)
            throw new ArgumentOutOfRangeException(nameof(triangles));

        if (Count >= 1_000_000)
            throw new InvalidOperationException("Too many copies.");

        float* values = stackalloc float[] { 1, 1, 1, metallic, roughness };
        if (dui_world_marks_v1(_id, (uint)triangles, values) == 0)
            throw new ArgumentException("Invalid material of marks.");

        return Count++;
    }

    /// <summary>
    /// Puts a mark on the objects <paramref name="on"/> and everything under them, where they stand at the next
    /// frame; nothing else takes it, so a car on the road stays clean. Returns its number for
    /// <see cref="SetMarkOpacity"/> and <see cref="RemoveMark"/>. When the room is used up the oldest marks go, an
    /// eighth of the room at a time. A mark that reaches no surface shows nothing. Receivers are opaque meshes without a skeleton.
    /// </summary>
    public int PlaceMark(int marks, in Mark3D mark, params ReadOnlySpan<int> on)
    {
        CheckLive();
        if (marks < 0)
            throw new ArgumentOutOfRangeException(nameof(marks));

        var (p, d, u, c, r) = (mark.Position, mark.Direction, mark.Up, mark.Color, mark.Cell);
        float* values = stackalloc float[] { p.X, p.Y, p.Z, d.X, d.Y, d.Z, u.X, u.Y, u.Z, mark.Width, mark.Height, mark.Depth,
            c.X, c.Y, c.Z, c.W, r.X, r.Y, r.Z, r.W };
        fixed (int* nodes = on)
        {
            uint number = dui_world_mark_v1(_id, (uint)marks, nodes, (uint)on.Length, values);
            if (number == 0)
                throw new ArgumentException("A mark needs marks of AddMarks, objects to lie on, a direction and a size above 0.");

            return (int)number;
        }
    }

    /// <summary>Strength of one mark, 0 to 1. False when it is gone.</summary>
    public bool SetMarkOpacity(int marks, int mark, float opacity)
    {
        if (!(opacity is >= 0 and <= 1))
            throw new ArgumentOutOfRangeException(nameof(opacity));

        if (mark < 1)
            throw new ArgumentOutOfRangeException(nameof(mark));

        return ChangeMark(marks, mark, opacity);
    }

    /// <summary>False when it is gone already.</summary>
    public bool RemoveMark(int marks, int mark)
    {
        if (mark < 1)
            throw new ArgumentOutOfRangeException(nameof(mark));

        return ChangeMark(marks, mark, -1);
    }

    /// <summary>Removes all marks of a group.</summary>
    public void ClearMarks(int marks) => ChangeMark(marks, 0, -1);

    bool ChangeMark(int marks, int mark, float opacity)
    {
        CheckLive();
        uint answer = dui_world_mark_opacity_v1(_id, (uint)marks, (uint)mark, opacity);
        if (answer == 0)
            throw new ArgumentException("Not marks of AddMarks.", nameof(marks));

        return answer == 1;
    }
}
#endif

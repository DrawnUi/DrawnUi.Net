#if MACOS || WORLD3D_METAL
#define WORLD_METAL
#endif

#if OPENTK || BROWSER || WPF || WINUI || WINDOWS || WORLD_METAL || ANDROID
#nullable enable
using System.Numerics;
using System.Runtime.InteropServices;

namespace DrawnUi.Add3d;

/// <summary>Color look applied while materials draw, without a pass of its own: for phones and for worlds
/// without PostProcessing3D. The same numbers look the same in both. While a finishing pass runs (bloom, lens
/// blur, volumetric fog) that pass applies the look instead, and the look takes the place of the grading of
/// PostProcessing3D, so colors are graded once. Exposure is in stops, Balance (white
/// balance) a factor for red, green and blue.</summary>
public readonly record struct ColorLook3D(float Exposure = 0, float Contrast = 1, float Saturation = 1, Vector3? Balance = null)
{
    public ColorLook3D() : this(Exposure: 0)
    {
    }

    /// <summary>Color table applied last, a handle of World3DGl.AddPicture, 0 = none: a PNG strip of N tiles,
    /// N x N pixels each (256 x 16, 1024 x 32), red across a tile, green down, blue from tile to tile.</summary>
    public int Table { get; init; }
}

public sealed unsafe partial class World3DGl
{
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_look_v1(ulong id, float* settings, uint picture);

    /// <summary>Sets the color look, null for none. When it comes later, set new ColorLook3D() in Build: the
    /// shaders are then ready for it and its numbers change freely.</summary>
    public void SetColorLook(ColorLook3D? look)
    {
        Check();
        if (look is not { } l)
        {
            dui_world_look_v1(_id, null, 0);
            return;
        }

        var b = l.Balance ?? Vector3.One;
        float* values = stackalloc float[] { l.Exposure, l.Contrast, l.Saturation, b.X, b.Y, b.Z };
        if (l.Table < 0 || l.Table > _pictures || dui_world_look_v1(_id, values, (uint)l.Table) == 0)
            throw new ArgumentException("A color look needs finite numbers and, for Table, a picture of N tiles, N x N pixels each.");
    }
}
#endif

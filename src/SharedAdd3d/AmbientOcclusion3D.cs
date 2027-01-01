#if WORLD3D_METAL
#define WORLD_METAL
#endif

#if OPENTK || BROWSER || WPF || WINUI || WINDOWS || WORLD_METAL || ANDROID
#nullable enable
using System.Runtime.InteropServices;

namespace DrawnUi.Add3d;

/// <summary>Soft shade in corners, under and between objects. It dims the light from all around (sky and ground
/// light, SetSky), never sun, lamps or reflections. Radius is how far a surface shades the surfaces around it, in
/// world units; Intensity how dark, up to about 3. For desktop quality levels: it draws the opaque scene once more,
/// at half size.</summary>
public readonly record struct AmbientOcclusion3D(float Radius = .6f, float Intensity = 1)
{
    public AmbientOcclusion3D() : this(Radius: .6f)
    {
    }
}

public sealed unsafe partial class World3DGl
{
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_occlusion_v1(ulong id, float radius, float intensity);

    /// <summary>Turns ambient occlusion on, null for off. Set it in Build, before the shaders warm up, and switch it
    /// at run time with DisabledFeatures. To switch it on while the world is drawn without a frame waiting for its shaders, see
    /// <see cref="PrepareState"/>. On every platform.</summary>
    public void SetAmbientOcclusion(AmbientOcclusion3D? settings)
    {
        Check();
        var a = settings ?? new(0, 0);
        if (dui_world_occlusion_v1(_id, a.Radius, a.Intensity) == 0)
            throw new ArgumentException("Ambient occlusion needs a radius and an intensity of 0 or more.");
    }
}
#endif

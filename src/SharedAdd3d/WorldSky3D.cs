#if MACOS || WORLD3D_METAL
#define WORLD_METAL
#endif

#if OPENTK || BROWSER || WPF || WINUI || WINDOWS || WORLD_METAL || ANDROID
#nullable enable
using System.Runtime.InteropServices;

namespace DrawnUi.Add3d;

public sealed unsafe partial class World3DGl
{
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_sky_image_v1(ulong id, byte* bytes, uint length, uint maxWidth);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_sky_v1(ulong id, uint image, float intensity, float rotation, float fade);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_sky_state_v1(ulong id);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_occlusion_uv_v1(ulong id, uint index, System.Numerics.Vector2* uv, uint count);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_srgb_v1(ulong id, uint index, uint on);

    bool _skyBusy;

    /// <summary>Read a Radiance .hdr panorama for SetSky, off the frame. Add every sky of a level while
    /// it loads. Width decides how sharp mirrors are: 1024 gives a cube of 256. Lives with this world.</summary>
    public int AddSky(byte[] hdr, int maxWidth = 1024)
    {
        ArgumentNullException.ThrowIfNull(hdr);
        if (maxWidth is < 64 or > 8192)
            throw new ArgumentOutOfRangeException(nameof(maxWidth));

        CheckLive();
        fixed (byte* p = hdr)
        {
            uint sky = dui_world_sky_image_v1(_id, p, (uint)hdr.Length, (uint)maxWidth);
            if (sky == 0)
                throw new System.IO.InvalidDataException("Expected a Radiance .hdr panorama.");

            return (int)sky;
        }
    }

    /// <summary>Light the world from one sky picture: reflections, blurred by roughness, and daylight fill
    /// in place of the sky and ground colors of SetLighting. The change starts when the picture is
    /// read and takes fadeSeconds; a sky set during a fade goes on from the light of that moment. Null goes back to the
    /// world without a sky. Set the first one before shader warm-up. The sun of SetLighting stays as
    /// set: choose one that fits the picture. Rotation turns the picture around the up axis, degrees.</summary>
    public void SetSky(int? sky, float fadeSeconds = 0, float intensity = 1, float rotation = 0)
    {
        if (!(fadeSeconds >= 0 && float.IsFinite(fadeSeconds)))
            throw new ArgumentOutOfRangeException(nameof(fadeSeconds));

        if (!(intensity >= 0 && float.IsFinite(intensity)))
            throw new ArgumentOutOfRangeException(nameof(intensity));

        if (!float.IsFinite(rotation))
            throw new ArgumentOutOfRangeException(nameof(rotation));

        CheckLive();
        if (sky < 1 || dui_world_sky_v1(_id, (uint)(sky ?? 0), intensity, rotation, fadeSeconds) == 0)
            throw new ArgumentException("Expected a sky of AddSky.", nameof(sky));

        _skyBusy = true;
    }

    /// <summary>A sky is being read, made or faded in. SkiaWorld3D draws on by itself until it is done.</summary>
    public bool IsSkyBusy
    {
        get
        {
            Check();
            if (_skyBusy)
                _skyBusy = dui_world_sky_state_v1(_id) == 2;

            return _skyBusy;
        }
    }

    /// <summary>A second set of texture coordinates for the AmbientOcclusion map, one per vertex of the
    /// mesh, for a baked shadow map: it dims fill light only, never the sun. Every other map keeps the
    /// first set. Shared by all copies. ImportGlb reads it from the file.</summary>
    public void SetOcclusionUv(int index, ReadOnlySpan<System.Numerics.Vector2> uv)
    {
        CheckLive();
        fixed (System.Numerics.Vector2* p = uv)
            if (index < 0 || dui_world_occlusion_uv_v1(_id, (uint)index, p, (uint)uv.Length) == 0)
                throw new ArgumentException("Expected a drawn slot and one finite pair per vertex.");
    }

    /// <summary>Base and Emissive maps hold sRGB colors, as image files do: decode them before lighting.
    /// ImportGlb sets it.</summary>
    public void SetSrgbMaps(int index, bool on = true)
    {
        Check();
        if (index < 0 || dui_world_srgb_v1(_id, (uint)index, on ? 1u : 0u) == 0)
            throw new ArgumentException("Expected a drawn slot.", nameof(index));
    }
}
#endif

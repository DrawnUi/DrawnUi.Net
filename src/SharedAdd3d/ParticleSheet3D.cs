#if MACOS || WORLD3D_METAL
#define WORLD_METAL
#endif

#if OPENTK || BROWSER || WPF || WINUI || WINDOWS || WORLD_METAL || ANDROID
#nullable enable
using System.Runtime.InteropServices;

namespace DrawnUi.Add3d;

/// <summary>Pictures for particles: smoke, fire, dust or debris, one picture or the frames of an animation on
/// a sheet, first frame top left, row by row. Picture is the handle of World3DGl.AddPicture; emitters can
/// share one. Straight alpha; the color of the emitter multiplies the picture, so a white or gray sheet
/// takes any tint.</summary>
public readonly record struct ParticleSheet3D(int Picture, int Columns, int Rows)
{
    /// <summary>Frames in use, 0 = every cell. Each blends into the next one.</summary>
    public int Frames { get; init; }

    /// <summary>Times through the frames in one life. At 1 the last frame stays until the end.</summary>
    public float Loops { get; init; } = 1;

    /// <summary>Each particle starts at a frame of its own and goes around.</summary>
    public bool RandomStart { get; init; }

    /// <summary>Largest random turn at the start, degrees either way; 180 = any direction.</summary>
    public float Rotation { get; init; }

    /// <summary>Fastest random spin, degrees per second either way.</summary>
    public float Spin { get; init; }

    /// <summary>Share of the life spent fading in, 0 to 1.</summary>
    public float FadeIn { get; init; } = .05f;

    /// <summary>Share of the life spent fading out, 0 to 1.</summary>
    public float FadeOut { get; init; } = .3f;
}

public sealed unsafe partial class World3DGl
{
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_picture_v1(ulong id, byte* file, uint length);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_particle_sheet_v1(ulong id, uint index, uint* counts, float* values);

    int _pictures;

    /// <summary>A picture for ParticleSheet3D from an image file: PNG, WebP or JPEG, or KTX2 with the package
    /// DrawnUi.Add3d.Ktx2. Returns its handle; call it in Build.</summary>
    public int AddPicture(byte[] file)
    {
        CheckLive();
        ArgumentNullException.ThrowIfNull(file);
        UseKtx2();
        fixed (byte* p = file)
        {
            uint picture = dui_world_picture_v1(_id, p, (uint)file.Length);
            if (picture == 0)
                throw new System.IO.InvalidDataException(IsKtx2(file) && !NativeCodecs.Ktx2 ? NativeCodecs.NoKtx2 : "Not a picture this build reads.");

            return _pictures = (int)picture;
        }
    }

    void CheckSheet(in ParticleSheet3D s)
    {
        long cells = (long)s.Columns * s.Rows;
        if (s.Picture < 1 || s.Picture > _pictures || s.Columns < 1 || s.Rows < 1 || cells > 4096 || s.Frames < 0 || s.Frames > cells
            || !(s.Loops >= 0 && float.IsFinite(s.Loops)) || !float.IsFinite(s.Rotation) || !float.IsFinite(s.Spin)
            || !(s.FadeIn is >= 0 and <= 1) || !(s.FadeOut is >= 0 and <= 1))
            throw new ArgumentException("Invalid particle sheet.");
    }

    void SetParticleSheet(int index, in ParticleSheet3D s)
    {
        uint* counts = stackalloc uint[] { (uint)s.Picture, (uint)s.Columns, (uint)s.Rows, (uint)s.Frames, s.RandomStart ? 1u : 0u };
        float* values = stackalloc float[] { s.Loops, float.DegreesToRadians(s.Rotation), float.DegreesToRadians(s.Spin), s.FadeIn, s.FadeOut };
        if (dui_world_particle_sheet_v1(_id, (uint)index, counts, values) == 0)
            throw new ArgumentException("Invalid particle sheet.");
    }
}
#endif

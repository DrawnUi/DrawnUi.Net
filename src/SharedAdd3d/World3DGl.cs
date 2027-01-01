#if WORLD3D_METAL
#define WORLD_METAL
#endif
#if OPENTK || BROWSER || WPF || WINUI || WINDOWS || WORLD_METAL || ANDROID
#nullable enable
using System.Numerics;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace DrawnUi.Add3d;

/// <summary>World3D render exclusions. Combine flags with |. None preserves configured effects.</summary>
[System.Flags]
public enum WorldFeatures3D : uint
{
    None = 0,
    Atmosphere = 1u << 0,
    Shafts = 1u << 1,
    VolumetricFog = 1u << 2,
    Clearcoat = 1u << 3,
    Ssr = 1u << 4,
    Planar = 1u << 5,
    Probes = 1u << 6,
    ObjectMotion = 1u << 7,
    PostProcessing = 1u << 8,
    Bloom = 1u << 9,
    DepthOfField = 1u << 10,
    Grading = 1u << 11,
    PointLights = 1u << 12,
    Glow = 1u << 13,
    Particles = 1u << 14,
    Rain = 1u << 15,
    Wetness = 1u << 16,
    Smaa = 1u << 17,
    SeaMirror = 1u << 18,
    AmbientOcclusion = 1u << 19,
    Hdr = 1u << 20,
    NearShadows = 1u << 21,
    All = (1u << 22) - 1
}

/// <summary>Continuous pressure and recovery delays in milliseconds. Both must be finite and positive.</summary>
public readonly record struct AdaptiveTiming3D(float DownshiftMs, float UpshiftMs)
{
    public AdaptiveTiming3D() : this(250f, 6000f) { }
    internal void Validate()
    {
        if (!float.IsFinite(DownshiftMs) || DownshiftMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(DownshiftMs));
        if (!float.IsFinite(UpshiftMs) || UpshiftMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(UpshiftMs));
    }
}

/// <summary>How screen reflections search the picture: ray steps (4 to 64), ray distance and surface thickness in world units.
/// Fewer steps over a shorter distance cost less.</summary>
public readonly record struct ScreenReflections3D(int Steps, float Distance = 25f, float Thickness = .35f)
{
    public ScreenReflections3D() : this(24) { }

    internal void Validate()
    {
        if (Steps is < 4 or > 64)
            throw new ArgumentOutOfRangeException(nameof(Steps));
        if (!float.IsFinite(Distance) || Distance <= 0)
            throw new ArgumentOutOfRangeException(nameof(Distance));
        if (!float.IsFinite(Thickness) || Thickness <= 0)
            throw new ArgumentOutOfRangeException(nameof(Thickness));
    }
}

/// <summary>Initial 3D pixels per logical point and adaptive recovery budget in scene pixels.</summary>
public readonly record struct Density3D(float PixelsPerPoint, int PixelBudget);

/// <summary>World3D programs only. Texture upload and host composition can still require first draw.</summary>
public readonly record struct WorldShaderWarmup(int Ready,int Total,bool Parallel,bool Complete);

/// <summary>World-space point source. Color is linear. Radius is finite and positive.</summary>
[StructLayout(LayoutKind.Sequential, Pack=4)]
public readonly record struct PointLight3D(Vector3 Position, Vector3 Color, float Intensity, float Radius);

/// <summary>
/// Cone light with a finite range, for <see cref="World3DGl.SetSpotLights"/>. World space, linear color. The light fades
/// from full at <paramref name="InnerAngle"/> to none at <paramref name="OuterAngle"/>.
/// </summary>
/// <param name="Position">Where the lamp is.</param>
/// <param name="Direction">Where it points, any length. Zero skips the light.</param>
/// <param name="Color">Linear RGB.</param>
/// <param name="Intensity">Multiplies the color, as for point lights.</param>
/// <param name="Range">Distance where the light ends, in world units, above zero.</param>
/// <param name="InnerAngle">Half-angle of the full light, in degrees from the direction.</param>
/// <param name="OuterAngle">Half-angle where the light ends, in degrees from the direction, 0.1 to 89.9.</param>
/// <param name="FogScatter">
/// How strongly volumetric fog shows the cone: 1 = physical, higher makes only the shaft in the air brighter (surfaces
/// unchanged), 0 = no shaft. It scales with the fog's density: near 1 a cone barely shows in thin fog, 16 gives a clear
/// shaft in moderate fog, a searchlight in a light street mist takes 64 to 128. No upper limit.
/// </param>
[StructLayout(LayoutKind.Sequential, Pack=4)]
public readonly record struct SpotLight3D(Vector3 Position, Vector3 Direction, Vector3 Color, float Intensity=1,
    float Range=10, float InnerAngle=20, float OuterAngle=30, float FogScatter=1)
{
    /// <summary>White, pointing down, range 10, half-angles 20 and 30 degrees.</summary>
    public SpotLight3D() : this(Vector3.Zero, -Vector3.UnitY, Vector3.One) { }
}

/// <summary>Depth-tested additive billboard. Direction is parent-local, zero is omnidirectional.</summary>
public readonly record struct Glow3D(Vector3 Color, float Intensity=1, float Size=1,
    float MinPixels=0, float FadeStart=100, float MaxDistance=150, Vector3 Direction=default, float Power=1)
{
    public Glow3D() : this(Vector3.One) { }
}

/// <summary>Animated perspective fog. World units, linear light colors and wind in units/second.</summary>
public readonly record struct VolumetricFog3D(float Density=.028f,float BaseHeight=0,float HeightFalloff=.24f,
    float Start=4,float Strength=1,Vector3? Color=null,Vector3? SunColor=null,Vector3 Offset=default,
    Vector3? Wind=null,float Scale=22,float Variation=.86f,float Distance=140,int Steps=12,int Divisor=2,
    float LightScatter=.55f)
{
    public VolumetricFog3D():this(Density:.028f){}
}

/// <summary>Opt-in World3D finish. Bloom threshold in display RGB, focus in world units, blur in pixels, exposure in stops.</summary>
public readonly record struct PostProcessing3D(float Bloom=0, float Threshold=.8f, float FocusDistance=10,
    float FocusRange=4, float BlurPixels=0, float Exposure=0, float Contrast=1, float Saturation=1,
    Vector3? Balance=null)
{
    public PostProcessing3D():this(Bloom:0) {}
}

/// <summary>GPU rain above horizontal impact plane. Distances are world units, wind is XZ velocity.</summary>
public readonly record struct Rain3D(int Count=5600,uint Seed=37,float HalfWidth=18,float HalfDepth=22,
    float Height=12,Vector2? Wind=null,float FallSpeed=12,float Shutter=.016f,float Width=.014f,
    float RippleRadius=.14f,Vector4? Color=null)
{
    public Rain3D():this(Count:5600){}
}

/// <summary>Local-space repeating GPU emitter. Extent and Spread are half-ranges. Aspect is height/width.</summary>
public readonly record struct ParticleSystem3D(int Count,Vector3 Extent,Vector3 Velocity,Vector3 Spread,
    Vector3 Acceleration,float Lifetime,float StartSize,float EndSize,Vector4 Color,
    float Aspect=1,uint Seed=1,bool Additive=false)
{
    /// <summary>
    /// Soft edges where particles cut into walls and ground: they fade out over this many world units in front of the
    /// opaque surface. 0 (the default) = off; steam reads well at 0.3 to 0.5. Change it later with
    /// <see cref="World3DGl.SetParticleDepthFade"/>. Leave it off on phones, where reading the depth costs most.
    /// </summary>
    public float DepthFade { get; init; }

    /// <summary>Pictures in place of soft round dots.</summary>
    public ParticleSheet3D? Sheet { get; init; }

    /// <summary>
    /// Particles stay where they were born while the emitter moves on: tire smoke, dust, exhaust. Between two frames
    /// births are spread along the way of the emitter; a sudden jump (a respawn) leaves no line. The acceleration is
    /// along the world's axes, and the opacity of <see cref="World3DGl.SetParticleState"/> is the strength of what is
    /// born from now on: at 0 the emitter stops and what is in the air lives on. The air is empty at the start.
    /// </summary>
    public bool WorldSpace { get; init; }

    /// <summary>
    /// How much of the scene's light the particles take, 0 to 1: the fill of the sky, the sun and the point and spot
    /// lights in reach, as on a soft ball, brighter on the side of the light. Shadows are not read.
    /// 0 (the default) = the plain color, for flames and sparks.
    /// </summary>
    public float Lit { get; init; }

    /// <summary>Tone mapping of lit particles, as the exposure of <see cref="World3DGl.SetSurface"/>: take the value of the ground.</summary>
    public float Exposure { get; init; }
}

/// <summary>Two-sided luminous rectangle seen only in reflections. HalfU and HalfV run from center to edge midpoints,
/// perpendicular and nonzero. Radiance is linear RGB and may exceed 1.</summary>
public readonly record struct ReflectedStrip3D(Vector3 Center, Vector3 HalfU, Vector3 HalfV, Vector3 Radiance);

/// <summary>Axis-aligned reflection zone for built-in metallic-roughness materials with reflectivity above zero.
/// Fade is world units inside each face, positive and no larger than the smallest half size. Ground and Sky are
/// linear reflected radiances. Analytic only: no diffuse light, occlusion or captured objects.</summary>
public readonly record struct LocalEnvironment3D(Vector3 Center, Vector3 HalfSize, float Fade, Vector3 Ground,
    Vector3 Sky, ReflectedStrip3D? Strip0=null, ReflectedStrip3D? Strip1=null);

/// <summary>World3D bridge for OpenGL, WebGL2, Vulkan and Metal. Create, draw and dispose on the render thread
/// with same context current. Dispose before tearing down context. Requires native World3D v1.</summary>
public sealed unsafe partial class World3DGl : IDisposable
{
#if IOS || MACCATALYST || MACOS
    internal const string Dll = "__Internal";
#else
    internal const string Dll = "drawnui_add3d";
#endif
#if !ANDROID
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
#if WORLD_METAL
    static extern ulong dui_world_create_metal_v1(nint device, nint queue);
#elif WPF || WINUI || (WINDOWS && !OPENTK)
    static extern ulong dui_world_create_angle_v1();
#else
    static extern ulong dui_world_create_v1();
#endif
#if OPENTK
    // The OpenTK window draws through ANGLE on Windows by default (DrawnUiWindow.Backend), desktop OpenGL otherwise.
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern ulong dui_world_create_angle_v1();
#endif
#endif
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_warmup_v1(ulong id, uint flags, uint* progress);

    /// <summary>Advance shader preparation on render thread. Android uses default preview camera and MSAA here. Use frame overload for actual scene visibility. Call once per paint until complete, before rendering.</summary>
    public WorldShaderWarmup PollShaderWarmup(bool screenReflections=false, bool msaa=true)
    {
        CheckLive();
        SendSettings();
#if ANDROID
        var poses = new Matrix4x4[Count];
        Array.Fill(poses, Matrix4x4.Identity);
        return PollShaderWarmup(512,512,new Camera3D(new(0,0,6),Vector3.Zero,50,.05f,500),poses,0,msaa,screenReflections);
#else
        return PollPrograms((screenReflections?2u:0u) | WarmupSamples(msaa));
#endif
    }

    // bit 4 = one sample, bit 8 = two; the backends that do not prepare for a sample count ignore both
    uint WarmupSamples(bool msaa) => !msaa ? 4u : MsaaSamples == 2 ? 8u : 0u;

    WorldShaderWarmup PollPrograms(uint flags)
    {
        uint* p=stackalloc uint[3];
        uint state=dui_world_warmup_v1(_id,flags,p);
        if(state==0)throw new InvalidOperationException("World3D shader warm-up failed. Check GPU context and shader log.");
        return new((int)p[0],(int)p[1],p[2]!=0,state==2);
    }

    /// <summary>Cancel pending preparation on owning render thread. Completed programs remain cached.</summary>
    public void CancelShaderWarmup()
    {
        CheckLive();
#if ANDROID
        if(dui_world_cancel_vulkan_v1(_id)==0)throw new World3DDeviceException("World3D canvas unavailable.");
#else
        if(dui_world_warmup_v1(_id,1,null)==0)throw new World3DDeviceException("World3D context unavailable.");
#endif
    }
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_free_v1(ulong id);
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_mesh_v1(ulong id, int n, Vector3* p, Vector3* normals, Vector2* uv,
        uint* indices, int count, float* parameters, int copies);
#if !ANDROID
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
#if WORLD_METAL
    static extern nint dui_world_frame_metal_v1(ulong id, int width, int height, Matrix4x4* transforms, int count, float* frame);
#else
    static extern uint dui_world_frame_v1(ulong id, int width, int height, Matrix4x4* transforms, int count, float* frame);
#endif
#endif

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_light_v1(ulong id, float* input, int size, int steps);
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_capture_v1(ulong id, int kind, int* indices, int count, float* input, int size, int budget);
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_receiver_v1(ulong id, int index, int planar, float probe);
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_stats_v1(ulong id, ulong* output);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_map_v1(ulong id,int index,int slot,int width,int height,byte* rgba,int length,int repeat);
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_wet_v1(ulong id,int index,float* parameters);

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_panorama_v1(ulong id, int width, int height, float* pixels, byte* rgba,
        int side, float exposure, float peak);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_surface_v1(ulong id, int index, float reflection, float exposure, float cutoff, uint flags);

    /// <summary>Set reflection cube from 2:1 Radiance panorama. Returns matching display texture
    /// for optional unlit sky. Peak limits reflected radiance before shared-range packing.</summary>
    public Texture3D SetEnvironmentHdr(byte[] hdr, float exposure = 1, int side = 256, float peak = 8)
    {
        CheckLive();
        var (at, w, h) = EnvReader.Header(hdr);
        if (h < 8 || h > 2048 || w != 2*h) throw new ArgumentException("Expected 2:1 HDR, maximum 4096 x 2048.");
        var rgb = new float[w*h*3];
        for (int y = 0; y < h; y++) at = EnvReader.Scanline(hdr, at, w, rgb, y*w*3);
        var picture = new Image3D(w, h);
        fixed (float* src = rgb)
        fixed (byte* dst = picture.Rgba)
            if (dui_world_panorama_v1(_id,w,h,src,dst,side,exposure,peak) == 0)
                throw new ArgumentException("Invalid cube side (16..512), exposure or peak (1..64).");
        return new Texture3D(picture);
    }

    /// <summary>Configure whole material group. Environment reflection is independent of screen reflections.
    /// Positive exposure enables filmic tone mapping.</summary>
    public void SetSurface(int index, float reflection = 0, float exposure = 0, float alphaCutoff = 0,
        bool doubleSided = false, bool unlit = false, bool receivesShadow = true, bool castsShadow = true, bool alphaBlend = false)
    {
        Check();
        uint flags = (doubleSided?1u:0) | (unlit?2u:0) | (receivesShadow?4u:0) | (castsShadow?8u:0) | (alphaBlend?16u:0);
        if (dui_world_surface_v1(_id,index,reflection,exposure,alphaCutoff,flags)==0)
            throw new ArgumentException("Invalid group, reflectivity, exposure or alpha cutoff.");
    }

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_density_v1(ulong id, float hz, float milliseconds, float minimum, float maximum,
        int width, int height, float renderingScale, float pixelsPerPoint, int pixelBudget);

    /// <summary>Pass physical viewport size before adaptation. Zero ms reseeds from density.
    /// Scale both dimensions once. Minimum wins if budget cannot accommodate it.</summary>
    public float SampleDensityResolution(float refreshHz, float frameMilliseconds, int width, int height,
        float renderingScale, Density3D density, float minimum = .25f, float maximum = 1f)
    {
        Check();
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        if (!float.IsFinite(renderingScale) || renderingScale <= 0) throw new ArgumentOutOfRangeException(nameof(renderingScale));
        if (!float.IsFinite(density.PixelsPerPoint) || density.PixelsPerPoint <= 0 || density.PixelBudget <= 0)
            throw new ArgumentOutOfRangeException(nameof(density));
        ValidateSampling(refreshHz, frameMilliseconds, minimum, maximum);
        uint result = dui_world_density_v1(_id, refreshHz, frameMilliseconds, minimum, maximum, width, height,
            renderingScale, density.PixelsPerPoint, density.PixelBudget);
        if (result == 0) throw new World3DDeviceException("World3D density controller unavailable.");
        return BitConverter.UInt32BitsToSingle(result);
    }

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_adaptive_timing_v1(ulong id, float downshiftMs, float upshiftMs);
    AdaptiveTiming3D _adaptiveTiming = new();

    /// <summary>Use on render thread. Changing delays clears timing history while preserving scale.</summary>
    public AdaptiveTiming3D AdaptiveTiming
    {
        get => _adaptiveTiming;
        set
        {
            Check();
            value.Validate();
            if (_adaptiveTiming == value) return;
            if (dui_world_adaptive_timing_v1(_id, value.DownshiftMs, value.UpshiftMs) == 0)
                throw new World3DDeviceException("World3D adaptive timing update failed.");
            _adaptiveTiming = value;
        }
    }

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_adaptive_v1(ulong id,float hz,float milliseconds,float minimum,float maximum);

    static void ValidateSampling(float refreshHz, float frameMilliseconds, float minimum, float maximum)
    {
        if (!float.IsFinite(refreshHz) || refreshHz <= 0) throw new ArgumentOutOfRangeException(nameof(refreshHz));
        if (!float.IsFinite(frameMilliseconds) || frameMilliseconds < 0) throw new ArgumentOutOfRangeException(nameof(frameMilliseconds));
        if (!(minimum >= .25f && minimum <= 1)) throw new ArgumentOutOfRangeException(nameof(minimum));
        if (!(maximum >= minimum && maximum <= 1)) throw new ArgumentOutOfRangeException(nameof(maximum));
    }

    /// <summary>Feed one frame interval to Rust Auto. Zero resets to maximum.
    /// Multiply render dimensions by returned scale once. Target is half display Hz.</summary>
    public float SampleResolution(float refreshHz, float frameMilliseconds, float minimum = .55f, float maximum = 1f)
    {
        Check();
        ValidateSampling(refreshHz, frameMilliseconds, minimum, maximum);
        uint result = dui_world_adaptive_v1(_id,refreshHz,frameMilliseconds,minimum,maximum);
        if (result == 0) throw new World3DDeviceException("World3D adaptive controller unavailable.");
        return BitConverter.UInt32BitsToSingle(result);
    }

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_visibility_v1(ulong id, float distance);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_ortho_height_v1(ulong id, float height);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_smaa_v1(ulong id, uint on);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_sharpen_v1(ulong id, float amount);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_specialized_shaders_v1(ulong id, uint on);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern void dui_add3d_log_enabled_v1(int on);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern void dui_world_log_v1(delegate* unmanaged[Cdecl]<byte*, uint, void> log);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_disabled_features_v1(ulong id, uint mask);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_mirror_v1(ulong id, uint enabled, float height);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_mirror_divisor_v1(ulong id, uint divisor);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_screen_reflections_v1(ulong id, uint steps, float distance, float thickness);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_reflected_v1(ulong id, nuint index, uint reflected);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_mirror_batches_v1(ulong id);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_prepare_begin_v1(ulong id);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern ulong dui_world_prepare_end_v1(ulong id, uint msaa, uint screenReflections);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_state_ready_v1(ulong id, ulong state);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_state_free_v1(ulong id, ulong state);

    float? _mirrorY;
    /// <summary>World-space horizontal capture plane. Null removes it. Use SeaMirror exclusion for temporary occlusion.</summary>
    public float? MirrorY
    {
        get => _mirrorY;
        set
        {
            Check();
            if (value is float height && !float.IsFinite(height))
                throw new ArgumentOutOfRangeException(nameof(value));
            if (_mirrorY == value) return;
            if (dui_world_mirror_v1(_id, value.HasValue ? 1u : 0u, value ?? 0) == 0)
                throw new World3DDeviceException("World3D mirror update failed.");
            _mirrorY = value;
        }
    }

    int _mirrorDivisor = 3;
    /// <summary>Size of the horizontal capture: the picture's divided by this, 1 to 255. 1 is the sharpest, 10 a soft blur for choppy water. 3 by default.</summary>
    public int MirrorDivisor
    {
        get => _mirrorDivisor;
        set
        {
            Check();
            if (value is < 1 or > 255)
                throw new ArgumentOutOfRangeException(nameof(value));
            if (_mirrorDivisor == value) return;
            if (dui_world_mirror_divisor_v1(_id, (uint)value) == 0)
                throw new World3DDeviceException("World3D mirror update failed.");
            _mirrorDivisor = value;
        }
    }

    ScreenReflections3D _reflections = new();
    /// <summary>What frames with screen reflections draw them with.</summary>
    public ScreenReflections3D ScreenReflectionSettings
    {
        get => _reflections;
        set
        {
            Check();
            value.Validate();
            if (_reflections == value) return;
            if (dui_world_screen_reflections_v1(_id, (uint)value.Steps, value.Distance, value.Thickness) == 0)
                throw new World3DDeviceException("World3D screen reflections update failed.");
            _reflections = value;
        }
    }

    /// <summary>Include opaque material in horizontal capture. Applies to all instances sharing it.</summary>
    public void SetReflected(int index, bool reflected = true)
    {
        Check();
        if (index < 0 || dui_world_reflected_v1(_id, (nuint)index, reflected ? 1u : 0u) == 0)
            throw new ArgumentOutOfRangeException(nameof(index));
    }

    /// <summary>Horizontal mirror batches submitted last frame, excluding selective planar and probe passes.</summary>
    public uint MirrorBatches
    {
        get { Check(); return dui_world_mirror_batches_v1(_id); }
    }

    WorldFeatures3D _disabledFeatures;

    /// <summary>Exclude effects on render thread without rewriting scene or material settings.</summary>
    public WorldFeatures3D DisabledFeatures
    {
        get => _disabledFeatures;
        set
        {
            Check();
            if ((value & ~WorldFeatures3D.All) != 0)
                throw new ArgumentOutOfRangeException(nameof(value));
            if (_disabledFeatures == value) return;
            if (dui_world_disabled_features_v1(_id, (uint)value) == 0)
                throw new World3DDeviceException("World3D effect selection failed.");
            _disabledFeatures = value;
        }
    }

    // what the native world has: it starts with SMAA off, the usual shaders and a silent log
    uint _smaaSent;
    float _sharpenSent;
    bool _specializedSent;
    static bool _logSent, _logTaken;

    /// <summary>The native library's lines (a refused shader, in every build) go where the app's own do, from any thread.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    static void WriteLog(byte* text, uint length)
    {
        try
        {
            DrawnUi.Draw.Super.Log(System.Text.Encoding.UTF8.GetString(text, (int)length));
        }
        catch
        {
            // An exception never goes into native code.
        }
    }

    /// <summary>SMAA edge antialiasing on the finished image, after post-processing. Use it with MSAA off:
    /// over an MSAA picture it only softens. Off by default:
    /// null and false both leave it out.</summary>
    public bool? Smaa { get; set; }

    /// <summary>Sharpens the finished picture, 0 (default, no such pass) to 1. For a world drawn below the screen's
    /// resolution, which looks soft once scaled up. Contrast adaptive: soft detail gains most, an edge that is strong
    /// already gains little and gets no halo. One pass over the picture after post-processing and SMAA; what the lens
    /// blur softens stays soft. OpenGL, WebGL2, Vulkan and Metal. Set it before the shaders warm up; changing the amount
    /// is free. Not a number, infinite and negative count as 0, above 1 as 1.</summary>
    public float Sharpen { get; set; }

    /// <summary>While the world draws, smaller shaders are made in the background for each material, with only what the
    /// material uses; each one takes over when it is ready. The picture stays the same. Off by default. Vulkan, Metal and
    /// OpenGL; OpenGL without parallel shader compile, such as some phone browsers, makes them in the warm-up instead
    /// (longer loading) and never while drawing. Set it before the shaders warm up.</summary>
    public bool SpecializedShaders { get; set; }

    /// <summary>Hands the settings changed since the last call to the native world, before it draws or warms up.</summary>
    void SendSettings()
    {
        var smaa = Smaa switch
        {
            true => 1u,
            _ => 0u,
        };
        if (smaa != _smaaSent)
        {
            if (dui_world_smaa_v1(_id, smaa) == 0)
                throw new World3DDeviceException("World3D SMAA update failed.");
            _smaaSent = smaa;
        }

        var sharpen = float.IsFinite(Sharpen) ? Math.Clamp(Sharpen, 0, 1) : 0;
        if (sharpen != _sharpenSent && !IsMissing(nameof(Sharpen)))
        {
            try
            {
                if (dui_world_sharpen_v1(_id, sharpen) == 0)
                    throw new World3DDeviceException("World3D sharpening update failed.");
                _sharpenSent = sharpen;
            }
            catch (EntryPointNotFoundException) { Missing(nameof(Sharpen)); }
        }

        if (SpecializedShaders != _specializedSent)
        {
            if (dui_world_specialized_shaders_v1(_id, SpecializedShaders ? 1u : 0u) == 0)
                throw new World3DDeviceException("World3D specialized shaders update failed.");
            _specializedSent = SpecializedShaders;
        }

        if (!_logTaken)
        {
            dui_world_log_v1(&WriteLog);
            _logTaken = true;
        }

        if (Add3dSettings.LogEnabled != _logSent)
        {
            dui_add3d_log_enabled_v1(Add3dSettings.LogEnabled ? 1 : 0);
            _logSent = Add3dSettings.LogEnabled;
        }
    }

    /// <summary>Between the begin and the end of <see cref="PrepareState"/>: setters go to a copy of the world.</summary>
    bool _preparing;

    /// <summary>States disposed on any thread, freed on the render thread.</summary>
    readonly System.Collections.Concurrent.ConcurrentQueue<ulong> _statesToFree = new();

    /// <summary>
    /// Makes a coming state of the scene ready while the current one keeps drawing, so the change itself does not pause
    /// (weather, time of day, a quality level). The change runs at once on a copy of the world: this world keeps what it
    /// has. When <see cref="IsStateReady"/> says so, make the same change on this world. Render thread.
    /// <para>The change can set visibility, lighting, fog, effects, material values and uniforms, <see cref="Smaa"/>, <see cref="Sharpen"/>,
    /// <see cref="MsaaSamples"/> and the other settings of this world. It cannot add objects or upload pictures: do that
    /// before. For a fade prepare both its middle and its end, one state per frame.</para>
    /// <para>Vulkan, Metal and OpenGL with parallel shader compile (most drivers and browsers) prepare in the background.
    /// OpenGL without it makes one program per frame on the render thread, and a large one can hold a frame: prepare there
    /// behind a loading screen.</para>
    /// Same as DrawnUI for Rust's <c>World3D::prepare_state</c>.
    /// </summary>
    /// <param name="change">What the state changes, made on the world it gets.</param>
    /// <param name="msaa">MSAA the state will be drawn with.</param>
    /// <param name="screenReflections">Screen reflections the state will be drawn with.</param>
    /// <returns>The state to ask <see cref="IsStateReady"/> about. Dispose it once the change is made.</returns>
    public PreparedState3D PrepareState(Action<World3DGl> change, bool msaa = true, bool screenReflections = false)
    {
        CheckLive();
        ArgumentNullException.ThrowIfNull(change);
        SendSettings();
        FreeStates();

        // the native setters change the copy, so what this side knows of the live world comes back afterwards
        var live = (_mirrorY, _mirrorDivisor, _reflections, _disabledFeatures, _smaaSent, _sharpenSent, _specializedSent, _visibilityDistance, _orthoHeight, _shadowSamples,
            shutter, Smaa, Sharpen, SpecializedShaders, MsaaSamples);

        if (dui_world_prepare_begin_v1(_id) == 0)
            throw new World3DDeviceException("World3D could not begin a prepared state.");

        ulong state = 0;
        var changed = false;
        _preparing = true;
        try
        {
            change(this);
            SendSettings();
            changed = true;
        }
        finally
        {
            state = dui_world_prepare_end_v1(_id, (uint)FrameSamples(msaa), screenReflections ? 1u : 0u);
            _preparing = false;
            (_mirrorY, _mirrorDivisor, _reflections, _disabledFeatures, _smaaSent, _sharpenSent, _specializedSent, _visibilityDistance, _orthoHeight, _shadowSamples,
                shutter, Smaa, Sharpen, SpecializedShaders, MsaaSamples) = live;

            if (!changed && state != 0)
                dui_world_state_free_v1(_id, state);
        }

        if (state == 0)
            throw new World3DDeviceException("World3D could not prepare the state.");

        return new PreparedState3D(this, state);
    }

    /// <summary>
    /// The state can be drawn without a pause. Ask once per frame while the world keeps drawing: preparation moves on with
    /// its frames. True as well for a disposed state, for a state of another world, and when preparing took too long.
    /// Render thread.
    /// </summary>
    public bool IsStateReady(PreparedState3D state)
    {
        CheckLive();
        ArgumentNullException.ThrowIfNull(state);
        FreeStates();
        return !state.BelongsTo(this) || dui_world_state_ready_v1(_id, state.Id) != 0;
    }

    /// <summary>A disposed state: any thread.</summary>
    internal void Free(PreparedState3D state) => _statesToFree.Enqueue(state.Id);

    void FreeStates()
    {
        while (_statesToFree.TryDequeue(out var state))
            dui_world_state_free_v1(_id, state);
    }

    /// <summary>For what needs the drawn world itself: frames, new objects, uploads.</summary>
    void CheckLive([System.Runtime.CompilerServices.CallerMemberName] string member = "")
    {
        Check();
        if (_preparing)
            throw new InvalidOperationException($"World3D: {member} cannot be used inside PrepareState. Call it before.");
    }

    float? _visibilityDistance;
    /// <summary>Cap view depth for main and reflected scenery. Null restores camera range.</summary>
    public float? VisibilityDistance
    {
        get => _visibilityDistance;
        set
        {
            Check();
            if (value is float d && (!float.IsFinite(d) || d <= 0))
                throw new ArgumentOutOfRangeException(nameof(value));
            if (value == _visibilityDistance) return;
            if (dui_world_visibility_v1(_id, value ?? 0) == 0)
                throw new World3DDeviceException("World3D visibility update failed.");
            _visibilityDistance = value;
        }
    }

    float? _orthoHeight;

    /// <summary>
    /// World units the picture covers from top to bottom, without perspective: things keep their size at any distance
    /// (isometric views, plans). The camera's field of view is not used then. Null (default) = perspective.
    /// Same as DrawnUI for Rust's <c>ortho_height</c>.
    /// </summary>
    public float? OrthoHeight
    {
        get => _orthoHeight;
        set
        {
            Check();
            if (value is float h && (!float.IsFinite(h) || h <= 0))
                throw new ArgumentOutOfRangeException(nameof(value));
            if (value == _orthoHeight)
                return;
            if (dui_world_ortho_height_v1(_id, value ?? 0) == 0)
                throw new World3DDeviceException("World3D orthographic camera update failed.");
            _orthoHeight = value;
        }
    }

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_shadow_samples_v1(ulong id, uint samples);

    int? _shadowSamples;
    /// <summary>
    /// Compared shadow-map taps per pixel: 1 (hard edge), 4, 9 or 16 (softest); other values snap to the nearest one.
    /// Null keeps the default, 4 (0 to the native side). Fewer taps cost less on every lit pixel that receives shadows. Same as DrawnUI for
    /// Rust's World3D <c>shadow_samples</c>.
    /// </summary>
    public int? ShadowSamples
    {
        get => _shadowSamples;
        set
        {
            Check();
            var snapped = value is int n ? Add3dSettings.SnapShadowSamples(n) : (int?)null;
            if (snapped == _shadowSamples) return;
            if (dui_world_shadow_samples_v1(_id, (uint)(snapped ?? 0)) == 0)
                throw new World3DDeviceException("World3D shadow samples update failed.");
            _shadowSamples = snapped;
        }
    }


    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_spots_v1(ulong id, SpotLight3D* lights, uint count);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_depth_fade_v1(ulong id, uint index, float units);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_particle_fade_v1(ulong id, uint index, float units);

    static readonly HashSet<string> missing = new();

    /// <summary>The native library is older than this feature: said once, then the world draws without it.</summary>
    static void Missing(string feature)
    {
        lock (missing)
            if (!missing.Add(feature))
                return;
        DrawnUi.Draw.Super.Log($"[World3D] {feature} needs a newer native drawnui_add3d library: ignored.");
    }

    /// <summary>Asked before each call, so a call made every frame does not throw and catch every frame.</summary>
    static bool IsMissing(string feature)
    {
        lock (missing)
            return missing.Contains(feature);
    }

    static void CheckUnits(float value, string name)
    {
        if (!float.IsFinite(value) || value < 0)
            throw new ArgumentOutOfRangeException(name);
    }

    bool _spots;

    /// <summary>
    /// Replaces the spot lights; an empty span clears them. Spots and point lights share 12 slots and spots take theirs
    /// first; lights over 12 are left out, and the log says so once. They light metallic-roughness surfaces and show their
    /// cones in volumetric fog (<see cref="SpotLight3D.FogScatter"/>).
    /// They cast no shadows; only the sun does. Set spots before the scene's warm-up: the first spot in a world switches
    /// its shaders to the spot variants, which a running scene would build on the frame it appears.
    /// </summary>
    public void SetSpotLights(ReadOnlySpan<SpotLight3D> lights)
    {
        Check();
        if (lights.IsEmpty && !_spots || IsMissing(nameof(SetSpotLights)))
            return;
        try
        {
            fixed (SpotLight3D* data = lights)
                if (dui_world_spots_v1(_id, data, (uint)lights.Length) == 0)
                    throw new ArgumentException("Nonfinite spot light, or negative fog scatter.", nameof(lights));
            _spots = !lights.IsEmpty;
        }
        catch (EntryPointNotFoundException) { Missing(nameof(SetSpotLights)); }
    }

    /// <summary>
    /// Soft edges where a blended surface (<c>alphaBlend</c> in <see cref="SetSurface"/>) meets the scene behind it: it
    /// fades out over <paramref name="units"/> world units in front of the opaque surface, so smoke, beams and water show no
    /// hard line where they cut into walls and ground. 0 = off, as without this call; opaque surfaces ignore it. For all
    /// instances sharing this material.
    /// </summary>
    public void SetDepthFade(int index, float units)
    {
        Check();
        if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
        CheckUnits(units, nameof(units));
        if (IsMissing(nameof(SetDepthFade))) return;
        try
        {
            if (dui_world_depth_fade_v1(_id, (uint)index, units) == 0)
                throw new ArgumentException("Expected a renderable material group.", nameof(index));
        }
        catch (EntryPointNotFoundException) { Missing(nameof(SetDepthFade)); }
    }

    /// <summary>
    /// <see cref="ParticleSystem3D.DepthFade"/> of a running emitter; <paramref name="index"/> is what
    /// <see cref="AddParticles"/> returned. 0 = off.
    /// </summary>
    public void SetParticleDepthFade(int index, float units)
    {
        Check();
        if (index < 0) throw new ArgumentOutOfRangeException(nameof(index));
        CheckUnits(units, nameof(units));
        if (IsMissing(nameof(ParticleSystem3D.DepthFade))) return;
        try
        {
            if (dui_world_particle_fade_v1(_id, (uint)index, units) == 0)
                throw new ArgumentException("Unknown particle emitter.", nameof(index));
        }
        catch (EntryPointNotFoundException) { Missing(nameof(ParticleSystem3D.DepthFade)); }
    }

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_points_v1(ulong id, PointLight3D* lights, int count);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_glow_v1(ulong id, int parent, float* settings);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_glow_tints_v1(ulong id, int first, Vector4* colors, int count);

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_finish_v1(ulong id, float* settings);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_tint_v1(ulong id, int index, float* rgba);

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_particles_v1(ulong id,int parent,int count,uint seed,float* settings);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_particle_state_v1(ulong id,int index,float* settings);

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_rain_v1(ulong id,int count,uint seed,float* parameters);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_rain_state_v1(ulong id,int index,float* parameters);

    public int AddRain(Vector3 center,in Rain3D rain)
    {
        CheckLive();
        var c=rain.Color??new Vector4(.78f,.87f,1,.42f);
        var wind=rain.Wind??new Vector2(1.6f,.35f);
        float* data=stackalloc float[]{center.X,center.Y,center.Z,rain.HalfWidth,rain.HalfDepth,
            rain.Height,wind.X,wind.Y,rain.FallSpeed,rain.Shutter,rain.Width,rain.RippleRadius,c.X,c.Y,c.Z,c.W};
        uint handle=dui_world_rain_v1(_id,rain.Count,rain.Seed,data);
        if(handle==0)throw new ArgumentException("Invalid rain settings.");
        return (int)handle-1;
    }

    /// <summary>Scroll along +Z and supply its speed to align streaks. Intensity zero disables drawing.</summary>
    public void SetRainState(int index,Vector3 center,float seconds,float intensity=1,float scroll=0,float speed=0)
    {
        Check();
        float* data=stackalloc float[]{center.X,center.Y,center.Z,seconds,intensity,scroll,speed};
        if(dui_world_rain_state_v1(_id,index,data)==0)throw new ArgumentException("Invalid rain state.");
    }

    public int AddParticles(Vector3 origin,in ParticleSystem3D p,int? parent=null)
    {
        CheckLive();
        CheckUnits(p.DepthFade,nameof(p));
        CheckUnits(p.Exposure,nameof(p));
        if(!(p.Lit is >=0 and <=1))throw new ArgumentOutOfRangeException(nameof(p),"Lit goes from 0 to 1.");
        if(p.Sheet is {} given)CheckSheet(given);
        var e=p.Extent;var v=p.Velocity;var s=p.Spread;var a=p.Acceleration;var c=p.Color;
        float* data=stackalloc float[]{origin.X,origin.Y,origin.Z,e.X,e.Y,e.Z,v.X,v.Y,v.Z,s.X,s.Y,s.Z,
            a.X,a.Y,a.Z,p.Lifetime,p.StartSize,p.EndSize,p.Aspect,c.X,c.Y,c.Z,c.W,p.Additive?1:0};
        if(parent.HasValue && (uint)parent.Value>=(uint)Count)throw new ArgumentOutOfRangeException(nameof(parent));
        uint handle=dui_world_particles_v1(_id,parent??-1,p.Count,p.Seed,data);
        if(handle==0)throw new ArgumentException("Invalid particle settings.");
        if(p.Sheet is {} sheet)SetParticleSheet((int)handle-1,sheet);
        if(p.DepthFade>0)SetParticleDepthFade((int)handle-1,p.DepthFade);
        if(p.WorldSpace || p.Lit>0)SetParticleSpace((int)handle-1,p);
        return (int)handle-1;
    }

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_particle_space_v1(ulong id,uint index,float* values);

    void SetParticleSpace(int index,in ParticleSystem3D p)
    {
        float* values=stackalloc float[]{p.WorldSpace?1:0,p.Lit,p.Exposure};
        if(dui_world_particle_space_v1(_id,(uint)index,values)==0)throw new ArgumentException("Invalid particle settings.");
    }

    /// <summary>Use simulation time to freeze during pause. Negative time follows renderer clock.
    /// With <see cref="ParticleSystem3D.WorldSpace"/> the opacity counts for particles born from now on.</summary>
    public void SetParticleState(int index,Vector3 origin,float seconds,float opacity=1)
    {
        Check();
        float* data=stackalloc float[]{origin.X,origin.Y,origin.Z,seconds,opacity};
        if(dui_world_particle_state_v1(_id,index,data)==0)throw new ArgumentException("Invalid particle state.");
    }

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_ambient_v1(ulong id,float* settings);

    /// <summary>Call after SetLighting. Scale environment reflections and tint any active atmosphere.</summary>
    public void SetEnvironmentLight(float intensity,Vector3 haze,Vector3 sunHaze)
    {
        Check();
        float* data=stackalloc float[]{intensity,haze.X,haze.Y,haze.Z,sunHaze.X,sunHaze.Y,sunHaze.Z};
        if(dui_world_ambient_v1(_id,data)==0)throw new ArgumentException("Invalid environment light.");
    }

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_object_motion_v1(ulong id,int index,int enabled);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_shutter_v1(ulong id,float seconds,int reset);

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_lod_v1(ulong id,int index,int template,float near,float far);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_planar_mesh_v1(ulong id, int index, int template);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_visible_v1(ulong id,int index,uint enabled);

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_parent_v1(ulong id,int index,int parent);

    /// <summary>Attach copy to an earlier copy, or pass null to detach. Child keeps its
    /// local matrix and inherits parent transform and visibility. Call on render thread.</summary>
    public void SetParent(int index,int? parent)
    {
        Check();
        if((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
        if(parent.HasValue && (uint)parent.Value >= (uint)index)
            throw new ArgumentOutOfRangeException(nameof(parent),"Register parent before child.");
        if(dui_world_parent_v1(_id,index,parent??-1)==0)
            throw new InvalidOperationException("World3D rejected parent change.");
    }

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_group_v1(ulong id);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_ribbon_v1(ulong id,int capacity,float* parameters);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_ribbon_update_v1(ulong id,int index,Vector3* points,int count,float* args);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_local_environment_v1(ulong id,float* zone,float* strips,uint mask);

    /// <summary>Add a transform-only node with its own matrix slot. Parent copies to it with SetParent
    /// to move, turn or hide them together. Returns its index.</summary>
    public int AddGroup()
    {
        CheckLive();
        if (Count >= 1_000_000) throw new InvalidOperationException("Too many copies.");
        if (dui_world_group_v1(_id)==0) throw new InvalidOperationException("World3D rejected group.");
        return Count++;
    }

    /// <summary>Add a dynamic strip for trails and thick lines, double-sided, holding up to capacity points.
    /// Its matrix slot places the strip. Feed points with UpdateRibbon. Returns its index.</summary>
    public int AddRibbon(int capacity, Vector3 linearRgb, float metallic = 0, float roughness = .5f,
        float coat = 0, float coatRoughness = .1f, float reflection = 0)
    {
        CheckLive();
        if (capacity < 2 || capacity > 1_000_000) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (Count >= 1_000_000) throw new InvalidOperationException("Too many copies.");
        float* args = stackalloc float[] {linearRgb.X,linearRgb.Y,linearRgb.Z,metallic,roughness,coat,coatRoughness,reflection};
        if (dui_world_ribbon_v1(_id,capacity,args)==0) throw new ArgumentException("Invalid ribbon material.");
        return Count++;
    }

    /// <summary>Rebuild a ribbon from local points, tail to head. Normal is the strip's facing: ground normal
    /// for tire marks, eye minus target in local space for camera-facing lines. Widths are full local widths,
    /// interpolated along length. Excess oldest points drop; fewer than 2 distinct points hide it.</summary>
    public void UpdateRibbon(int index, ReadOnlySpan<Vector3> points, Vector3 normal, float tailWidth, float headWidth)
    {
        CheckLive();
        if (!(tailWidth >= 0 && headWidth >= 0 && float.IsFinite(tailWidth) && float.IsFinite(headWidth)))
            throw new ArgumentOutOfRangeException(nameof(tailWidth));
        float* args = stackalloc float[] {normal.X,normal.Y,normal.Z,tailWidth,headWidth};
        fixed (Vector3* data=points)
            if (dui_world_ribbon_update_v1(_id,index,data,points.Length,args)==0)
                throw new ArgumentException("Not a ribbon, or non-finite points or zero normal.");
    }

    /// <summary>Enable a local reflection zone, or null to restore the original shader.</summary>
    public void SetLocalEnvironment(LocalEnvironment3D? environment)
    {
        CheckLive();
        if (environment is not { } e)
        {
            dui_world_local_environment_v1(_id,null,null,0);
            return;
        }
        float* zone = stackalloc float[] {e.Center.X,e.Center.Y,e.Center.Z,e.HalfSize.X,e.HalfSize.Y,e.HalfSize.Z,e.Fade,
            e.Ground.X,e.Ground.Y,e.Ground.Z,e.Sky.X,e.Sky.Y,e.Sky.Z};
        float* strips = stackalloc float[24];
        uint mask = 0;
        void Put(ReflectedStrip3D? strip, int i)
        {
            if (strip is not { } s) return;
            mask |= 1u << i;
            var o = strips + i * 12;
            o[0]=s.Center.X; o[1]=s.Center.Y; o[2]=s.Center.Z; o[3]=s.HalfU.X; o[4]=s.HalfU.Y; o[5]=s.HalfU.Z;
            o[6]=s.HalfV.X; o[7]=s.HalfV.Y; o[8]=s.HalfV.Z; o[9]=s.Radiance.X; o[10]=s.Radiance.Y; o[11]=s.Radiance.Z;
        }
        Put(e.Strip0,0);
        Put(e.Strip1,1);
        if (dui_world_local_environment_v1(_id,zone,strips,mask)==0)
            throw new ArgumentException("Expected positive fade within the box, nonnegative radiance and perpendicular strip axes.");
    }

    /// <summary>Hide or show one registered copy without changing its transform slot.</summary>
    public void SetVisible(int index,bool visible)
    {
        Check();
        if(dui_world_visible_v1(_id,index,visible?1u:0u)==0)
            throw new ArgumentOutOfRangeException(nameof(index));
    }

    /// <summary>Use template's base mesh and material beyond far, restore original inside near.
    /// Camera distances use world units. Hide dedicated templates with SetVisible. Both meshes need same local origin.</summary>
    public void SetDistantLod(int index,int template,float near,float far)
    {
        Check();
        if(template<0 || template>=Count || template==index) throw new ArgumentOutOfRangeException(nameof(template));
        if(!(near>0 && near<=far && float.IsFinite(far*far))) throw new ArgumentException("Require finite 0 < near <= far.");
        if(dui_world_lod_v1(_id,index,template,near,far)==0) throw new ArgumentOutOfRangeException(nameof(index));
    }

    public void ClearDistantLod(int index)
    {
        Check();
        if(dui_world_lod_v1(_id,index,-1,0,0)==0) throw new ArgumentOutOfRangeException(nameof(index));
    }

    /// <summary>
    /// The planar mirror (<see cref="SetPlane"/>) shows the base mesh and material of <paramref name="template"/> for
    /// this object, near or far. Its picture there is smaller and blurred, so a lighter mesh looks the same and costs
    /// less. Hide a dedicated template with SetVisible; both meshes need the same local origin. Null: what the camera sees.
    /// </summary>
    public void SetPlanarMesh(int index, int? template)
    {
        Check();
        if ((uint)index >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(index));

        if (template is { } t && ((uint)t >= (uint)Count || t == index))
            throw new ArgumentOutOfRangeException(nameof(template));

        if (IsMissing(nameof(SetPlanarMesh)))
            return;

        try
        {
            if (dui_world_planar_mesh_v1(_id, index, template ?? -1) == 0)
                throw new ArgumentException("A group or a surface in stretches has no mesh of its own.");
        }
        catch (EntryPointNotFoundException)
        {
            Missing(nameof(SetPlanarMesh));
        }
    }

    /// <summary>Mark moving opaque mesh instance. Uses projected velocity relative to camera.</summary>
    public void SetObjectMotion(int index,bool enabled=true)
    {
        Check();
        if(dui_world_object_motion_v1(_id,index,enabled?1:0)==0)
            throw new ArgumentOutOfRangeException(nameof(index));
    }

    float shutter;
    /// <summary>Exposure in seconds. Zero disables blur. Reset on cuts and teleports.</summary>
    public void SetShutter(float seconds,bool resetHistory=false)
    {
        Check();
        if(dui_world_shutter_v1(_id,seconds,resetHistory?1:0)==0)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        shutter=seconds;
    }
    public void ResetMotionHistory()=>SetShutter(shutter,true);

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_volume_v1(ulong id,float* parameters);

    /// <summary>Set null to disable. Independent of SetLighting analytical haze.</summary>
    public void SetVolumetricFog(VolumetricFog3D? settings)
    {
        Check();
        var f=settings.GetValueOrDefault();
        var c=f.Color??new Vector3(.4f,.5f,.59f);
        var sun=f.SunColor??new Vector3(.32f,.26f,.17f);
        var offset=f.Offset;
        var wind=f.Wind??new Vector3(1,0,.3f);
        float* data=stackalloc float[]{f.Density,f.BaseHeight,f.HeightFalloff,f.Start,f.Strength,
            c.X,c.Y,c.Z,sun.X,sun.Y,sun.Z,offset.X,offset.Y,offset.Z,wind.X,wind.Y,wind.Z,
            f.Scale,f.Variation,f.Distance,f.Steps,f.Divisor,f.LightScatter};
        if(dui_world_volume_v1(_id,settings.HasValue?data:null)==0)
            throw new ArgumentException("Nonfinite volumetric fog settings.");
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_hdr_v1(ulong id, uint on);

    /// <summary>Keeps light above white until the end of the frame: bloom, lens blur and exposure then tell a lamp from a
    /// white wall. Without them the picture stays the same. Off by default. Set it in Build, before the shaders warm up,
    /// and switch it at run time with DisabledFeatures. To switch it on while the world is drawn without a frame waiting
    /// for its shaders, see <see cref="PrepareState"/>. On every platform.</summary>
    public void SetHdr(bool on)
    {
        Check();
        if (dui_world_hdr_v1(_id, on ? 1u : 0u) == 0)
            throw new World3DDeviceException("World3D HDR update failed.");
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_near_shadows_v1(ulong id, float near, float middle);

    /// <summary>One or two sharper shadow maps near the camera: the width of each in world units, 0 = none (default).
    /// They follow the camera inside the shadow map of SetLighting, share its resolution and blend into it without a
    /// line. About a quarter of the next one each: 12 and 50 in a map of 200. Set them in Build, before the shaders warm
    /// up. They help where the camera is close to what it looks at: they cover only the first meters before it, so from far
    /// away the picture stays the same. To switch them on while the world is drawn without a frame waiting for their
    /// shaders, see <see cref="PrepareState"/>. On every platform.</summary>
    public void SetNearShadows(float near, float middle = 0)
    {
        Check();
        if (!float.IsFinite(near) || !float.IsFinite(middle) || near < 0 || middle < 0)
            throw new ArgumentException("Near shadow widths must be finite and 0 or more.");
        if (dui_world_near_shadows_v1(_id, near, middle) == 0)
            throw new World3DDeviceException("World3D near shadow update failed.");
    }

    public void SetPostProcessing(PostProcessing3D? settings)
    {
        Check();
        var f=settings.GetValueOrDefault();
        var b=f.Balance??Vector3.One;
        float* data=stackalloc float[] { f.Bloom,f.Threshold,f.FocusDistance,f.FocusRange,f.BlurPixels,
            f.Exposure,f.Contrast,f.Saturation,b.X,b.Y,b.Z };
        if(dui_world_finish_v1(_id,settings.HasValue?data:null)==0)
            throw new ArgumentException("Invalid post processing settings.");
    }

    /// <summary>Linear color multiplier on one mesh instance. For a see-through mesh (alpha below 1) also set
    /// <c>alphaBlend</c> in <see cref="SetSurface"/>.</summary>
    public void SetTint(int index,Vector4 rgba)
    {
        Check();
        if(dui_world_tint_v1(_id,index,(float*)&rgba)==0)
            throw new ArgumentException("Invalid tint or mesh index.");
    }

    /// <summary>Replace active list. First 12 valid lights contribute to metallic-roughness surfaces, spot lights first.
    /// Empty span clears all points. Submit world coordinates even for moving parents.</summary>
    public void SetPointLights(ReadOnlySpan<PointLight3D> lights)
    {
        Check();
        fixed (PointLight3D* data=lights)
            if (dui_world_points_v1(_id,data,lights.Length)==0)
                throw new InvalidOperationException("World3D point light update failed.");
    }

    /// <summary>Attach to mesh instance or world. Returned glow index is independent of Transforms.</summary>
    public int AddGlow(Vector3 position, in Glow3D glow, int? parent=null)
    {
        CheckLive();
        if (parent.HasValue && (uint)parent.Value >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(parent));
        var c=glow.Color;
        var d=glow.Direction;
        float* settings=stackalloc float[] {position.X,position.Y,position.Z,c.X,c.Y,c.Z,glow.Intensity,
            glow.Size,glow.MinPixels,glow.FadeStart,glow.MaxDistance,d.X,d.Y,d.Z,glow.Power};
        uint index=dui_world_glow_v1(_id,parent??-1,settings);
        if (index==0) throw new ArgumentException("Invalid glow settings or glow budget exceeded.");
        return (int)index-1;
    }

    /// <summary>Update consecutive glows in one call. RGB is linear, W is intensity. Zero intensity hides.</summary>
    public void SetGlowTints(int first, ReadOnlySpan<Vector4> tints)
    {
        Check();
        fixed (Vector4* data=tints)
            if (dui_world_glow_tints_v1(_id,first,data,tints.Length)==0)
                throw new ArgumentException("Invalid glow range or non-finite or negative tint.");
    }

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_emissive_v1(ulong id, nuint index, float r, float g, float b, float strength);

    /// <summary>Replace linear RGB emission for all instances sharing this material.
    /// Optional emissive map multiplies emission. Strength may exceed 1. Zero turns emission off.</summary>
    public void SetEmissive(int index, Vector3 color, float strength = 1f)
    {
        Check();
        if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
        if (!float.IsFinite(color.X) || !float.IsFinite(color.Y) || !float.IsFinite(color.Z)
            || color.X < 0 || color.Y < 0 || color.Z < 0)
            throw new ArgumentOutOfRangeException(nameof(color));
        if (!float.IsFinite(strength) || strength < 0
            || !float.IsFinite(MathF.Max(color.X, MathF.Max(color.Y, color.Z)) * strength))
            throw new ArgumentOutOfRangeException(nameof(strength));
        if (dui_world_emissive_v1(_id, (nuint)index, color.X, color.Y, color.Z, strength) == 0)
            throw new ArgumentException("Expected a renderable material group.", nameof(index));
    }

    /// <summary>Material image slots. Decal is drawn over the base color by its alpha, in the mesh's own UVs.</summary>
    public enum Map { Base, Normal, MetalRoughness, AmbientOcclusion, Emissive, Wear, Decal }

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_hooks_v1(ulong id, int index, byte* utf8, int length);

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_uniform_v1(ulong id, int index, byte* name, int nameLength, float* values, int count);

    /// <summary>
    /// GLSL hooks for one material group, placed before the standard fragment stage (DrawnUI for Rust: a material
    /// fragment built the same way). <c>#define MATERIAL_DECAL</c> with
    /// <c>vec4 materialDecal(vec2 uv, vec4 filtered)</c> changes the decal color before it is blended over the base;
    /// <c>#define MATERIAL_SURFACE</c> with
    /// <c>void materialSurface(vec3 pos, vec2 uv, vec4 attr, vec4 instance, inout vec3 albedo, inout vec3 n, inout vec3 coat)</c>
    /// changes color and normals before lighting. Declare the hooks' own uniforms there and set them with
    /// <see cref="SetUniform"/>. Null or empty restores the standard stage. Each distinct source is compiled once and kept.
    /// To change it while the world is drawn without a frame waiting for the new shader, see <see cref="PrepareState"/>.
    /// </summary>
    public void SetMaterialHooks(int index, string glsl)
    {
        Check();
        var bytes = string.IsNullOrEmpty(glsl) ? [] : System.Text.Encoding.UTF8.GetBytes(glsl);
        fixed (byte* p = bytes)
            if (dui_world_hooks_v1(_id, index, p, bytes.Length) == 0)
                throw new ArgumentException("Invalid group or hook source.");

        _hasHooks |= bytes.Length > 0;
    }

    /// <summary>The app put its own shader code into a material: it builds with the first frame that draws it.</summary>
    bool _hasHooks;

    /// <summary>Set a float, vec2, vec3 or vec4 uniform (1 to 4 values) declared by <see cref="SetMaterialHooks"/>.</summary>
    public void SetUniform(int index, string name, params ReadOnlySpan<float> values)
    {
        Check();
        ArgumentException.ThrowIfNullOrEmpty(name);
        var bytes = System.Text.Encoding.UTF8.GetBytes(name);
        fixed (byte* n = bytes)
        fixed (float* v = values)
            if (dui_world_uniform_v1(_id, index, n, bytes.Length, v, values.Length) == 0)
                throw new ArgumentException("Invalid group, name or 1 to 4 finite values.");
    }

    /// <summary>Copy RGBA once per material group. Replacements must preserve dimensions and wrapping.</summary>
    public void SetMap(int index, Map slot, Texture3D texture, bool repeat = true)
    {
        CheckLive();
        ArgumentNullException.ThrowIfNull(texture);
        var bytes = texture.Pixels.Rgba;
        fixed (byte* p = bytes)
            if (dui_world_map_v1(_id,index,(int)slot,texture.Width,texture.Height,p,bytes.Length,repeat ? 1 : 0) == 0)
                throw new ArgumentException("Invalid group, slot or incompatible texture.");
        GC.KeepAlive(texture);
    }

    /// <summary>Wear map alpha controls moisture. Strength zero restores dry material.</summary>
    public void SetWetness(int index, float strength, float roughness = .1f, float darkening = .3f,
        float flatten = .7f, Vector2? repeat = null)
    {
        Check();
        var tile = repeat ?? Vector2.One;
        float* p = stackalloc float[] {strength,roughness,darkening,flatten,tile.X,tile.Y};
        if (dui_world_wet_v1(_id,index,p) == 0) throw new ArgumentException("Expected wear map and finite parameters.");
    }

    /// <summary>What the last drawn frame took.</summary>
    /// <param name="Visible">Objects drawn: inside the camera's view and their distance limit.</param>
    /// <param name="Batches">Draw batches of the main picture.</param>
    /// <param name="ShadowBatches">Draw batches of the shadow maps.</param>
    /// <param name="ScreenBatches">Additional opaque batches drawn for screen reflections.</param>
    /// <param name="PlanarBatches">Draw batches of the mirror (<see cref="MirrorY"/>).</param>
    /// <param name="ProbeFaces">Cubemap faces refreshed for reflection probes.</param>
    /// <param name="ProbeBatches">Draw batches of those faces.</param>
    /// <param name="Triangles">Triangles of the main picture, every copy counted. Shadow maps and mirrors are not included.</param>
    public readonly record struct FrameStats(ulong Visible, ulong Batches, ulong ShadowBatches, ulong ScreenBatches,
        ulong PlanarBatches, ulong ProbeFaces, ulong ProbeBatches, ulong Triangles);

    /// <summary>Counts of the last drawn frame, for diagnostics. Call on the render thread. Does not read GPU pixels.</summary>
    public FrameStats Stats
    {
        get
        {
            Check();
            ulong* data = stackalloc ulong[8];
            if (dui_world_stats_v1(_id,data)==0) throw new InvalidOperationException();
            return new(data[0],data[1],data[2],data[3],data[4],data[5],data[6],data[7]);
        }
    }

    /// <summary>Lighting colors are linear. Zero shadow size or density disables respective effect.</summary>
    public void SetLighting(Vector3 sun, Vector3 radiance, Vector3 sky, Vector3 ground, Vector3 clear,
        int shadowSize=0, float span=10, Vector3 center=default, float density=0, float falloff=.018f,
        float shaftStrength=0, int shaftSamples=0)
    {
        SetLightingCore(in sun, in radiance, in sky, in ground, in clear, shadowSize, span, in center,
            density, falloff, shaftStrength, shaftSamples);
    }

    // iOS arm64 Mono AOT and LLVM disagree on stack-passed Vector3 padding. Keep the
    // stackalloc and native call behind a by-reference boundary so vectors stay intact.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private void SetLightingCore(in Vector3 sun, in Vector3 radiance, in Vector3 sky, in Vector3 ground,
        in Vector3 clear, int shadowSize, float span, in Vector3 center, float density, float falloff,
        float shaftStrength, int shaftSamples)
    {
        Check();
        if (shadowSize != 0 && (shadowSize < 64 || shadowSize > 4096 || !BitOperations.IsPow2(shadowSize)))
            throw new ArgumentOutOfRangeException(nameof(shadowSize), "Use 0 or power of 2 from 64 to 4096.");
        float* data = stackalloc float[] {sun.X,sun.Y,sun.Z,radiance.X,radiance.Y,radiance.Z,sky.X,sky.Y,sky.Z,
            ground.X,ground.Y,ground.Z,clear.X,clear.Y,clear.Z,span,center.X,center.Y,center.Z,density,falloff,shaftStrength};
        if (dui_world_light_v1(_id,data,shadowSize,shaftSamples)==0) throw new ArgumentException("Invalid lighting or shadow bounds.");
    }

    /// <summary>Applies to whole copy group sharing material. Set reflection above zero at registration for SSR.</summary>
    public void SetReceiver(int index, bool planar, float probe=0)
    {
        Check();
        if (!float.IsFinite(probe) || dui_world_receiver_v1(_id,index,planar ? 1 : 0,probe)==0)
            throw new ArgumentException("Invalid receiver index or strength.");
    }

    /// <summary>Choose reflected instance indices. Empty selection disables planar capture.</summary>
    public void SetPlane(ReadOnlySpan<int> indices, float y=0, int divisor=2)
    {
        CheckLive();
        float* data = stackalloc float[] {y,0,0,0};
        fixed(int* p=indices)
            if (dui_world_capture_v1(_id,0,p,indices.Length,data,divisor,0)==0)
                throw new ArgumentException("Invalid plane, selection or divisor.");
    }

    /// <summary>Replace local cubemap. Avoid changing selection each frame. Empty selection disables probe.</summary>
    public void SetProbe(ReadOnlySpan<int> indices, Vector3 center, float radius, int size=64, int facesPerFrame=2)
    {
        CheckLive();
        float* data = stackalloc float[] {center.X,center.Y,center.Z,radius};
        fixed(int* p=indices)
            if (dui_world_capture_v1(_id,1,p,indices.Length,data,size,facesPerFrame)==0)
                throw new ArgumentException("Invalid probe or selection.");
    }

    readonly GRContext _context;
    readonly int _thread = Environment.CurrentManagedThreadId;
    ulong _id;
    SKImage? _image;
#if ANDROID
    ulong _texture;
#else
    nuint _texture;
#endif
    int msaaSamples = 4;
    /// <summary>Main pass MSAA ceiling (2 or 4). Unsupported 2x falls back to 1x. Msaa off always wins.</summary>
    public int MsaaSamples
    {
        get => msaaSamples;
        set => msaaSamples = value is 2 or 4 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }
    int _lastSamples;
    // Frame ABI keeps legacy values 0 (off) and 1 (up to 4x).
    int FrameSamples(bool enabled) => !enabled ? 0 : MsaaSamples == 2 ? 2 : 1;
    public int Count { get; private set; }

#if ANDROID
    readonly DrawnUi.Views.SkiaVulkanTextureView? _view;
    readonly IDisposable? _lease;
    /// <summary>The canvas this world draws on where Vulkan is not available: OpenGL ES. Null on Vulkan.</summary>
    readonly DrawnUi.SkiaGLTexture? _glView;
    readonly uint _family;
    readonly IntPtr _device;

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern ulong dui_world_create_vulkan_v1(ulong instance,ulong physical,ulong device,ulong queue,uint family,uint anisotropy);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_cancel_vulkan_v1(ulong id);
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_frame_vulkan_v1(ulong id,int width,int height,Matrix4x4* transforms,int count,float* args,uint prepare,ulong* output);

    public World3DGl(DrawnUi.Views.SkiaVulkanTextureView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        _context=view.GRContext ?? throw new InvalidOperationException("Vulkan canvas is not ready.");
        _family=view.VkQueueFamily;
        _device=view.VkDevice;
        _view=view;
        _lease=view.OnVulkanRelease(ReleaseVulkan);
        _id=dui_world_create_vulkan_v1((ulong)view.VkInstance,(ulong)view.VkPhysicalDevice,
            (ulong)_device,(ulong)view.VkQueue,_family,view.VkSamplerAnisotropy?1u:0u);
        if(_id==0){ _lease.Dispose(); throw new World3DDeviceException("Cannot bind World3D to Vulkan canvas."); }
    }

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern ulong dui_world_create_gles_v1();
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_frame_gles_v1(ulong id,int width,int height,Matrix4x4* transforms,int count,float* args);

    /// <summary>A world on the OpenGL ES canvas a device without working Vulkan gets. Create it during paint.</summary>
    public World3DGl(DrawnUi.SkiaGLTexture view)
    {
        ArgumentNullException.ThrowIfNull(view);
        _context=view.GRContext ?? throw new InvalidOperationException("OpenGL canvas is not ready.");
        _glView=view;
        _id=dui_world_create_gles_v1();
        if(_id==0) throw new World3DDeviceException("World3D needs OpenGL ES 3 on this canvas.");
    }

    internal bool Owns(DrawnUi.SkiaGLTexture view) =>
        _id!=0 && view==_glView && _thread==Environment.CurrentManagedThreadId;

    /// <summary>On the thread that made this world: its native part lives there.</summary>
    void ReleaseGl(bool contextLost)
    {
        if(_id==0) return;
        if(!contextLost && !_context.IsAbandoned) _context.Flush();
        _image?.Dispose();
        _image=null;
        // without its context current nothing can be deleted: the GL objects went, or go, with the context
        if(contextLost || dui_world_free_v1(_id)==0) dui_world_abandon_v1(_id);
        else if(!_context.IsAbandoned) _context.ResetContext();
        _id=0;
    }
    internal bool Owns(DrawnUi.Views.SkiaVulkanTextureView view) =>
        _id!=0 && view==_view && view.VkDevice==_device && _thread==Environment.CurrentManagedThreadId;
    void ReleaseVulkan()
    {
        if(_id==0)return;
        if(!_context.IsAbandoned) _context.Flush();
        _image?.Dispose();
        _image=null;
        if(dui_world_free_v1(_id)==0) throw new InvalidOperationException("Vulkan owner thread mismatch.");
        _id=0;
    }

    public WorldShaderWarmup PollShaderWarmup(int width,int height,in Camera3D camera,ReadOnlySpan<Matrix4x4> transforms,float seconds,bool msaa,bool screenReflections)
    {
        CheckLive();
        if(transforms.Length!=Count || Count==0) throw new ArgumentException("Provide one transform per copy.");
        SendSettings();
        if(_glView!=null) return PollPrograms((screenReflections?2u:0u) | WarmupSamples(msaa));
        World3DChecks.Camera(camera,seconds);
        var eye=camera.Position;
        var aim=camera.LookAt;
        float* args=stackalloc float[]{eye.X,eye.Y,eye.Z,aim.X,aim.Y,aim.Z,camera.FovDeg,camera.Near,camera.Far,seconds,FrameSamples(msaa),screenReflections?1:0};
        ulong* p=stackalloc ulong[4];
        fixed(Matrix4x4* data=transforms)
        {
            uint state=dui_world_frame_vulkan_v1(_id,width,height,data,Count,args,1,p);
            if(state==0) throw FrameFailed(transforms);
            return new((int)p[0],(int)p[1],p[2]!=0,state==2);
        }
    }
#else
    /// <summary>Prepare shaders for next frame. Metal selects sample count. GL and WebGL2 prepare scene variants
    /// independently of camera and MSAA. Only screen reflections affect program selection.</summary>
    public WorldShaderWarmup PollShaderWarmup(int width,int height,in Camera3D camera,ReadOnlySpan<Matrix4x4> transforms,float seconds,bool msaa,bool screenReflections)
    {
        CheckLive();
        if(transforms.Length!=Count || Count==0) throw new ArgumentException("Provide one transform per copy.");
        SendSettings();
#if WORLD_METAL
        return PollPrograms((screenReflections?2u:0u) | WarmupSamples(msaa));
#else
        return PollShaderWarmup(screenReflections, msaa);
#endif
    }

#if WORLD_METAL
    /// Supply the Metal device and command queue that back the canvas GRContext.
    public World3DGl(GRContext context, nint device, nint queue)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Backend != GRBackend.Metal || device == 0 || queue == 0)
            throw new ArgumentException("World3D requires the canvas Metal device and queue.");
        _context = context;
        _id = dui_world_create_metal_v1(device, queue);
        if (_id == 0) throw new World3DDeviceException("Cannot create Metal renderer.");
    }
#else
    public World3DGl(GRContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if ((!OperatingSystem.IsWindows() && !OperatingSystem.IsBrowser() && !OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux()) || context.Backend != GRBackend.OpenGL)
            throw new PlatformNotSupportedException("World3DGl requires Windows, macOS or Linux OpenGL, or browser WebGL2.");
        _context = context;
#if WPF || WINUI || (WINDOWS && !OPENTK)
        _id = dui_world_create_angle_v1();
        if (_id == 0) throw new PlatformNotSupportedException("World3D requires current ANGLE ES 3 context.");
#else
        _id = dui_world_create_v1();
#if OPENTK
        if (_id == 0 && OperatingSystem.IsWindows())
            _id = dui_world_create_angle_v1();
#endif
#endif
        if (_id == 0) throw new World3DDeviceException("No current OpenGL context.");
    }

#endif
#endif

    void Check()
    {
        ObjectDisposedException.ThrowIf(_id == 0, this);
        if (_thread != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("Use World3DGl on its creating thread.");
    }

    /// <summary>Copy immutable indexed geometry once. Returns first matrix index for this group.</summary>
    public int Add(Mesh3D mesh, Vector3 linearRgb, int copies = 1, float metallic = 0, float roughness = .5f,
        float coat = 0, float coatRoughness = .1f, float reflection = 0)
    {
        CheckLive();
        ArgumentNullException.ThrowIfNull(mesh);
        if (copies < 1 || copies > 1_000_000 - Count) throw new ArgumentOutOfRangeException(nameof(copies));
        int n = mesh.Positions.Count;
        if (n != mesh.Normals.Count || (mesh.Uvs.Count != 0 && mesh.Uvs.Count != n))
            throw new ArgumentException("Mismatched mesh streams.", nameof(mesh));
        float* args = stackalloc float[] {linearRgb.X,linearRgb.Y,linearRgb.Z,metallic,roughness,coat,coatRoughness,reflection};
        fixed (Vector3* pos = CollectionsMarshal.AsSpan(mesh.Positions), norm = CollectionsMarshal.AsSpan(mesh.Normals))
        fixed (Vector2* uv = CollectionsMarshal.AsSpan(mesh.Uvs))
        fixed (uint* idx = CollectionsMarshal.AsSpan(mesh.Indices))
            if (dui_world_mesh_v1(_id,n,pos,norm,uv,idx,mesh.Indices.Count,args,copies) == 0)
                throw new ArgumentException("Invalid mesh, material or GPU context.");
        int first = Count;
        Count += copies;
        return first;
    }

    /// <summary>Why the native side refused a frame. The camera, the size and the count were checked before.</summary>
    Exception FrameFailed(ReadOnlySpan<Matrix4x4> transforms)
    {
        World3DChecks.Transforms(transforms);

#if !ANDROID
        // the app's own shader code can be the cause, and nothing tells it from a failing driver
        if (_hasHooks)
            return new InvalidOperationException("World3D frame failed. Check what was given to SetMaterialShader or SetMaterialHooks; without a mistake there, the GPU or its driver failed.");
#endif

        return new World3DDeviceException("World3D frame failed on this device: a shader did not build, or the GPU memory or the driver failed.");
    }

    /// <summary>Borrow GPU image until next Render or Dispose. Do not dispose or cache returned image.
    /// Matrices use System.Numerics row-vector layout in registration order.</summary>
    public SKImage Render(int width, int height, in Camera3D camera, ReadOnlySpan<Matrix4x4> transforms,
        float seconds = 0, bool msaa = true, bool screenReflections = false)
    {
        CheckLive();
        if (transforms.Length != Count || Count == 0) throw new ArgumentException("Provide one matrix per copy.");
        SendSettings();
        FreeStates();
        if (width <= 0 || height <= 0 || width > 16384 || height > 16384) throw new ArgumentOutOfRangeException(nameof(width));
        World3DChecks.Camera(camera, seconds);
        var eye = camera.Position;
        var aim = camera.LookAt;
        float* args = stackalloc float[] {eye.X,eye.Y,eye.Z,aim.X,aim.Y,aim.Z,camera.FovDeg,camera.Near,
            camera.Far,seconds,FrameSamples(msaa),screenReflections ? 1 : 0};
        _context.Flush();
        if (_image != null && (_image.Width != width || _image.Height != height || FrameSamples(msaa) != _lastSamples))
        {
            _image.Dispose();
            _image = null;
        }
#if ANDROID
        if(_glView!=null) return RenderGl(width,height,transforms,args,FrameSamples(msaa));
        ulong* info=stackalloc ulong[4];
        fixed(Matrix4x4* data=transforms)
            if(dui_world_frame_vulkan_v1(_id,width,height,data,Count,args,0,info)!=2)
                throw FrameFailed(transforms);
        if(_image==null || _texture!=info[0])
        {
            _image?.Dispose();
            var vk = new GRVkImageInfo {
                Image=info[0], Alloc=new GRVkAlloc {Memory=info[1], Size=info[2]},
                ImageLayout=5, Format=37, ImageUsageFlags=(uint)info[3],
                SampleCount=1, LevelCount=1, CurrentQueueFamily=_family
            };
            using var backend=new GRBackendTexture(width,height,vk);
            _image=SKImage.FromTexture(_context,backend,GRSurfaceOrigin.BottomLeft,SKColorType.Rgba8888,SKAlphaType.Premul)
                ?? throw new World3DDeviceException("Cannot wrap Vulkan resolve image.");
            _texture=info[0];
            _lastSamples=FrameSamples(msaa);
        }
#else
#if WORLD_METAL
        nuint tex;
        fixed (Matrix4x4* data = transforms)
            tex = (nuint)dui_world_frame_metal_v1(_id,width,height,data,Count,args);
#else
        uint tex;
        try
        {
            fixed (Matrix4x4* data = transforms)
                tex = dui_world_frame_v1(_id,width,height,data,Count,args);
        }
        finally { _context.ResetContext(); }
#endif
        if (tex == 0) throw FrameFailed(transforms);
        if (_image == null || tex != _texture)
        {
            _image?.Dispose();
#if WORLD_METAL
            using var backend = new GRBackendTexture(width,height,false,new GRMtlTextureInfo((nint)tex));
#else
            using var backend = new GRBackendTexture(width,height,false,new GRGlTextureInfo(0x0DE1,tex,0x8058));
#endif
            _image = SKImage.FromTexture(_context,backend,GRSurfaceOrigin.BottomLeft,SKColorType.Rgba8888,SKAlphaType.Opaque)
                ?? throw new World3DDeviceException("Cannot wrap World3D texture.");
            _texture = tex;
            _lastSamples = FrameSamples(msaa);
        }
#endif
        return _image;
    }

    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_abandon_v1(ulong id);

#if ANDROID
    SKImage RenderGl(int width,int height,ReadOnlySpan<Matrix4x4> transforms,float* args,int samples)
    {
        uint tex;
        try
        {
            fixed(Matrix4x4* data=transforms)
                tex=dui_world_frame_gles_v1(_id,width,height,data,Count,args);
        }
        finally { _context.ResetContext(); }
        if(tex==0) throw FrameFailed(transforms);
        if(_image==null || _texture!=tex)
        {
            _image?.Dispose();
            using var backend=new GRBackendTexture(width,height,false,new GRGlTextureInfo(0x0DE1,tex,0x8058));
            _image=SKImage.FromTexture(_context,backend,GRSurfaceOrigin.BottomLeft,SKColorType.Rgba8888,SKAlphaType.Opaque)
                ?? throw new World3DDeviceException("Cannot wrap World3D texture.");
            _texture=tex;
            _lastSamples=samples;
        }
        return _image;
    }

    /// <summary>The canvas has another GPU context: what this world had on the old one is gone.</summary>
    internal void Abandon()
    {
        if(_glView==null) Dispose();
        else if(_thread==Environment.CurrentManagedThreadId) ReleaseGl(contextLost:true);
        else _id=0; // a new render thread: the native part ended with the old one
    }

    /// <summary>Any thread: the canvas's render thread frees it.</summary>
    public void Dispose()
    {
        if(_glView==null) _lease!.Dispose();
        else if(_thread==Environment.CurrentManagedThreadId) ReleaseGl(contextLost:false);
        else if(_glView.Handle!=IntPtr.Zero) _glView.QueueEvent(() => ReleaseGl(contextLost:false));
    }
#else

    // Retire CPU state only after context loss. Never reuse GL names in replacement context.
    internal void Abandon()
    {
        if (_id == 0) return;
        Check();
        _image?.Dispose();
        _image = null;
        if (dui_world_abandon_v1(_id) == 0) throw new InvalidOperationException("Invalid World3D handle.");
        _id = 0;
    }

    public void Dispose()
    {
        if (_id == 0) return;
        Check();
        _context.Flush();
        _image?.Dispose();
        _image = null;
        if (dui_world_free_v1(_id) == 0) throw new InvalidOperationException("Restore original GPU context before disposal.");
        _id = 0;
#if !WORLD_METAL
        _context.ResetContext();
#endif
    }
#endif
}

#endif

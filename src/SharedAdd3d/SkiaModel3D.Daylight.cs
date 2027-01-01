#nullable disable
using System.Numerics;
using AppoMobi.Gestures;
using DrawnUi.Draw;
using SkiaSharp;

namespace DrawnUi.Add3d;

// The SkSL material slots, lights, shadows, tone mapping, fog and the app camera. Same names as DrawnUI for Rust's
// (glow_shader, lights, app_lights, shadows, tone_mapping, fog, camera).
public partial class SkiaModel3D
{
    Surface3D _surface;
    Camera3D? _camera;
    long _frameNanos;

    Surface3D Surface => _surface ??= new Surface3D(Changed);

    /// <summary>Taps and the pointer on the surfaces, picked on the GPU where a movement slot moved them (see Picker).</summary>
    readonly Picker<ModelHit> _picks = new();
    /// <summary>iMouse of the slots (fragCoord units): xy where the pointer is while pressed, zw where it went down.</summary>
    Vector4 _mouse;
    bool _pressed;

    /// <summary>A movement slot moves the surfaces and the control has drawn on a GPU: picks wait for it.</summary>
    bool PicksOnGpu => _gpuReady && _surface != null && _surface.Moves(_materials);

    /// <summary>What is under this point (points from the corner): asked of the GPU (PicksOnGpu) or the CPU ray now.</summary>
    void AskPick(PickKind kind, float x, float y)
    {
        var (w, h) = SizeInPoints();
        if (w <= 0 || h <= 0)
            return;
        if (PicksOnGpu)
            _picks.Ask(kind, x / w, y / h);
        else
            _picks.Answer(kind, kind == PickKind.Release ? null : HitTest(x, y), x / w, y / h);
        Changed();
    }

    /// <summary>The press, drag and release, for slots reading iMouse.</summary>
    void PointerForSlots(SkiaGesturesParameters args, GestureEventProcessingInfo apply)
    {
        if (_surface == null || Surface3D.Pointer(args.Type) is not { } kind || !_surface.ReadsMouse(_materials))
            return;
        var at = PointInside(apply);
        AskPick(kind, at.X, at.Y);
    }

    /// <summary>A tap for Tapped3D picked on the GPU after the next frame, where a movement slot drew the surfaces.</summary>
    bool TapOnGpu(SKPoint at)
    {
        if (Tapped3D == null || !PicksOnGpu)
            return false;
        AskPick(PickKind.Tap, at.X, at.Y);
        return true;
    }

    /// <summary>The picks answered since the last frame: taps to the app, the pointer into iMouse.</summary>
    void HandlePicks()
    {
        foreach (var (kind, hit) in _picks.Take())
        {
            var at = hit != null && _surface != null ? _surface.MouseAt(hit.Uv) : (Vector2?)null;
            switch (kind)
            {
                case PickKind.Tap when hit != null:
                    Tapped3D?.Invoke(this, hit);
                    break;
                case PickKind.Press when at is { } p:
                    _mouse = new Vector4(p.X, p.Y, p.X, p.Y);
                    _pressed = true;
                    break;
                case PickKind.Move when at is { } p && _pressed:
                    _mouse.X = p.X;
                    _mouse.Y = p.Y;
                    break;
                case PickKind.Release when _pressed:
                    _mouse.Z = _mouse.W = 0;
                    _pressed = false;
                    break;
            }
        }
    }

    /// <summary>After a render: what the GPU picked, or the CPU ray where this GPU does not pick.</summary>
    void AfterPick(PickRequest? pick, int w, int h) =>
        _picks.AfterDraw(pick != null, Renderer3D.Picks, w, h,
            p => new ModelHit(_scene.Nodes[p.Node].Name, _scene.MaterialOf(p.Node, p.Primitive), p.Point) { Normal = p.Normal, Uv = p.Uv },
            // No GPU pick here: the CPU ray, where the surfaces were before moving.
            (fx, fy) =>
            {
                var (pw, ph) = SizeInPoints();
                return HitTest(fx * pw, fy * ph);
            });

    /// <summary>
    /// SkSL added to every surface unshaded, as light it gives off (a 2D <see cref="SkiaShaderEffect"/>'s text:
    /// <c>half4 main(float2 fragCoord)</c>, fragCoord = uv * <see cref="ShaderWidth"/>, <see cref="ShaderHeight"/>);
    /// null = none. OpenGL, WebGL2, Vulkan and Metal.
    /// </summary>
    public string GlowShader { get => Surface.Shaders.Slots[Slot.Glow]; set => Surface.SetSlot(Slot.Glow, value); }

    /// <summary>SkSL giving the surfaces' base color (premultiplied sRGB, lit after); null = the material's own.</summary>
    public string ColorShader { get => Surface.Shaders.Slots[Slot.Color]; set => Surface.SetSlot(Slot.Color, value); }

    /// <summary>SkSL giving a tangent-space normal map (rgb, green up); null = the mesh's normals.</summary>
    public string NormalShader { get => Surface.Shaders.Slots[Slot.Normal]; set => Surface.SetSlot(Slot.Normal, value); }

    /// <summary>SkSL whose rgb moves each vertex, in model units, before skinning; null = none.</summary>
    public string MovementShader { get => Surface.Shaders.Slots[Slot.Movement]; set => Surface.SetSlot(Slot.Movement, value); }

    /// <summary>SkSL whose alpha multiplies the surfaces' (they are then blended); null = none.</summary>
    public string AlphaShader { get => Surface.Shaders.Slots[Slot.Alpha]; set => Surface.SetSlot(Slot.Alpha, value); }

    /// <summary>The slots' virtual width: fragCoord.x = u * this, iResolution.x (512 by default).</summary>
    public float ShaderWidth { get => Surface.Shaders.Size.X; set { Surface.Shaders.Size.X = MathF.Max(1, value); Update(); } }

    /// <summary>The slots' virtual height (512 by default).</summary>
    public float ShaderHeight { get => Surface.Shaders.Size.Y; set { Surface.Shaders.Size.Y = MathF.Max(1, value); Update(); } }

    /// <summary>Sets a uniform the slots declare (float, float2..4, matrices, ints, arrays: their values in order).</summary>
    public void SetShaderUniform(string name, params float[] values)
    {
        Surface.Shaders.SetUniform(name, values ?? Array.Empty<float>());
        Update();
    }

    /// <summary>The image a <c>uniform shader name;</c> child of the slots reads; null = none.</summary>
    public void SetShaderImage(string name, Texture3D image)
    {
        Surface.Shaders.SetImage(name, image);
        Update();
    }

    public bool SetMaterialGlowShader(string material, string sksl) => SetMaterialShader(material, Slot.Glow, sksl);
    public bool SetMaterialColorShader(string material, string sksl) => SetMaterialShader(material, Slot.Color, sksl);
    public bool SetMaterialNormalShader(string material, string sksl) => SetMaterialShader(material, Slot.Normal, sksl);
    public bool SetMaterialMovementShader(string material, string sksl) => SetMaterialShader(material, Slot.Movement, sksl);
    public bool SetMaterialAlphaShader(string material, string sksl) => SetMaterialShader(material, Slot.Alpha, sksl);

    /// <summary>One slot of one material, over the control's; null = the control's again. False when there is no such material.</summary>
    bool SetMaterialShader(string material, Slot slot, string sksl)
    {
        var i = _scene?.MaterialNamed(material) ?? -1;
        if (i < 0)
            return false;
        Surface3D.SetMaterialSlot(ref _materials[i], slot, sksl);
        Surface.Error = null;
        Changed();
        return true;
    }

    /// <summary>Why a slot did not compile, one line per program (a material's named); null = none. The surfaces draw plain.</summary>
    public string ShaderError => _surface?.Error;

    Particles3D _particles;
    /// <summary>Each set of <see cref="Particles"/> made ready, by its place (<see cref="Particles3D.And"/>).</summary>
    readonly Particles3D.Built[] _builtParticles = new Particles3D.Built[Particles3D.MaxKinds];

    /// <summary>Snow or rain over the model, in the model's own units (<see cref="Particles3D"/>); null (the default) = none.</summary>
    public Particles3D Particles
    {
        get => _particles;
        set
        {
            if (_particles == value)
                return;
            _particles = value;
            if (value == null)
                Array.Clear(_builtParticles);
            if (value is { OverMax: true } && Add3dSettings.LogEnabled)
                Super.Log($"add3d: particles of more than {Particles3D.MaxKinds} kinds on one control, {Particles3D.MaxKinds} are drawn");
            _ = Surface;
            Changed();
        }
    }

    /// <summary>
    /// The lights on the model, in its own space (x right, y toward its front, z up, the model's center at 0 and its
    /// framed sphere of radius 1); empty (the default) = the look's own light.
    /// </summary>
    public IReadOnlyList<Light> Lights { get => Surface.Own; set => Surface.SetLights(value); }

    /// <summary>Lit by the canvas's lights (<see cref="DrawnUi.Views.DrawnView.SetLights"/>) instead of <see cref="Lights"/>.</summary>
    public bool UseAppLights { get => _surface?.UseAppLights ?? false; set => Surface.SetUseAppLights(value); }

    /// <summary>The model shadows itself, from the look's light or the first sun and the first spot of its lights. OpenGL, WebGL2, Vulkan and Metal.</summary>
    public bool Shadows { get => _surface?.Shadows.On ?? false; set { Surface.Shadows.On = value; Update(); } }

    /// <summary>A floor under the model showing only its shadows, this dark (0.35 by default, 0 = none).</summary>
    public float GroundShadow { get => _surface?.Shadows.Ground ?? 0.35f; set { Surface.Shadows.Ground = Math.Clamp(value, 0, 1); Update(); } }

    /// <summary>
    /// Shadow-map samples per pixel: 1 (hard edges), 4, 9 or 16 (softest); other values snap to the nearest. Null (the
    /// default) follows <see cref="Add3dSettings.ShadowSamples"/>, then the renderer's default: 4 on
    /// Metal (iPhone, iPad, Mac Catalyst) and on Android, 16 on OpenGL elsewhere.
    /// More samples give softer shadow edges and cost more on every shaded pixel. 4 and 9 are built ahead, so switching
    /// between them never waits for a shader.
    /// </summary>
    public int? ShadowSamples { get => _surface?.Shadows.Samples; set { Surface.Shadows.Samples = value is int n ? Add3dSettings.SnapShadowSamples(n) : null; Update(); } }

    /// <summary>The shadows' edges, 0 hard to 1 very soft (0.5 by default).</summary>
    public float ShadowSoftness { get => _surface?.Shadows.Soft ?? 0.5f; set { Surface.Shadows.Soft = Math.Clamp(value, 0, 1); Update(); } }

    /// <summary>
    /// How far from the camera the sun's shadows go, in the model's units (0, the default = the whole model). For a big
    /// world seen from inside (a town, a landscape): the sun's shadow map covers only what the camera sees up to this
    /// distance, so those shadows are sharper and the shadow pass skips the parts of the model past it. Farther surfaces
    /// show no sun shadow. Same as DrawnUI for Rust's <c>shadow_reach</c>.
    /// </summary>
    public float ShadowReach { get => _surface?.Shadows.Reach ?? 0; set { Surface.Shadows.Reach = MathF.Max(value, 0); Update(); } }

    /// <summary>Film-like highlights and contrast for bright scenes (<see cref="Add3d.ToneMapping.AcesFilmic"/>); None by default.</summary>
    public ToneMapping ToneMapping { get => _surface?.Tone ?? ToneMapping.None; set { Surface.Tone = value; Update(); } }

    /// <summary>Light multiplier before tone mapping (1 by default).</summary>
    public float Exposure { get => _surface?.Exposure ?? 1; set { Surface.Exposure = MathF.Max(0, value); Update(); } }

    /// <summary>Far surfaces fade into the air's color, after tone mapping (<see cref="Add3d.Fog.None"/> by default).</summary>
    public Fog Fog { get => _surface?.Fog ?? default; set { Surface.Fog = value; Update(); } }

    /// <summary>A glow around the bright parts (emissive materials, lamps, fire); null = none (the default). Drawn on GL, Vulkan and Metal.</summary>
    public Bloom? Bloom { get => _surface?.Bloom; set { Surface.Bloom = value; Update(); } }

    /// <summary>Motion blur on what moves between frames; null = none (the default). Drawn on GL, Vulkan and Metal. On Windows
    /// through ANGLE (MAUI, WPF, browsers) the first frame with it takes longer: switch it on while the scene loads.</summary>
    public MotionBlur? MotionBlur { get => _surface?.MotionBlur; set { Surface.MotionBlur = value; Update(); } }

    /// <summary>Shade in creases, corners and under objects; null = none (the default). Drawn on GL, Vulkan and Metal.</summary>
    public AmbientOcclusion? AmbientOcclusion { get => _surface?.AmbientOcclusion; set { Surface.AmbientOcclusion = value; Update(); } }

    /// <summary>The sun's light streaming between objects (the first directional light is the sun); null = none (the default). Drawn on GL, Vulkan and Metal.</summary>
    public LightShafts? LightShafts { get => _surface?.LightShafts; set { Surface.LightShafts = value; Update(); } }

    /// <summary>Ordered SkSL passes on OpenGL, WebGL2, Vulkan and Metal. Set null to disable.</summary>
    public PostChain3D PostChain { get => _surface?.PostChain; set { Surface.PostChain = value; Update(); } }

    /// <summary>Depth-based focus on OpenGL, WebGL2, Vulkan and Metal.</summary>
    public DepthOfField? DepthOfField { get => _surface?.DepthOfField; set { Surface.DepthOfField = value; Update(); } }

    /// <summary>A polished floor under the model that mirrors it; null = none (the default). Drawn on GL, Vulkan and Metal.</summary>
    public MirrorFloor? MirrorFloor { get => _surface?.MirrorFloor; set { Surface.MirrorFloor = value; Update(); } }

    /// <summary>
    /// Light and reflections from an HDR panorama (<see cref="EnvironmentImage.FromHdr"/>), in place of the lights' sky; null =
    /// none (the default). Until the panorama is read the model draws with the sky. Drawn on GL, Vulkan and Metal.
    /// </summary>
    public Environment3D? Environment { get => _surface?.Environment; set { Surface.Environment = value; Update(); } }

    /// <summary>
    /// A camera the app places instead of the framed view (null = the framed view). While set, drags, pinches, the wheel
    /// and double taps go to the page around; taps still hit.
    /// </summary>
    public Camera3D? Camera
    {
        get => _camera;
        set
        {
            _camera = value;
            Update();
        }
    }

    /// <summary>Where a node is now, in the scene's units (what a following <see cref="Camera"/> aims at); null when there is none such.</summary>
    public Vector3? NodePosition(string name)
    {
        var i = NodeIndex(name);
        if (i < 0)
            return null;
        ComputePose();
        return _pose[i].Translation;
    }

    /// <summary>The lights' space: the model as framed, its center at 0 and the sphere around it of radius 1; x right, y toward its front, z up.</summary>
    Matrix4x4 LightSpace()
    {
        var (min, max) = FrameBox();
        var radius = MathF.Max((max - min).Length() * 0.5f, 1e-6f);
        return Matrix4x4.CreateTranslation(-(min + max) * 0.5f) * Matrix4x4.CreateScale(1 / radius) * Shaders3D.SwapYZ;
    }

    RenderStyle DaylightStyle(Look look, float outline, Color outlineColor, bool? antialias, int w, int h, out Matrix4x4 field)
    {
        var s = Surface;
        s.BeforeRender(_frameNanos, Superview);
        field = LightSpace();
        Shadows3D shadows = null;
        if (s.Shadows.On)
        {
            var (lo, hi) = Shadows3D.Moved(field, _scene.BoundsMin, _scene.BoundsMax);
            Matrix4x4.Invert(field, out var toWorld);
            shadows = Shadows3D.Of(s.Shaders.Lights, Math3D.TransformNormal(Shadows3D.OwnLight, field), lo, hi, s.Shadows.Soft, s.Shadows.Ground, toWorld, w, h,
                s.Shadows.Reach, s.Shadows.Reach > 0 ? ViewCamera(w, h) : default);
            shadows.Grid = Programs3D.ShadowGridOf(s.Shadows.Samples ?? Add3dSettings.ShadowSamples);
        }
        var style = s.Style(this, look, outline, outlineColor, antialias, shadows);
        // The radius as a part of the model's size.
        if (style.AmbientOcclusion is { } ao)
            style.AoRadius = ao.Radius * Vector3.Distance(_scene.BoundsMin, _scene.BoundsMax);
        if (style.LightShafts != null)
            Matrix4x4.Invert(field, out style.LightsToWorld);
        if (s.MirrorFloor is { } mirror)
        {
            var (lo, hi) = Shadows3D.Moved(field, _scene.BoundsMin, _scene.BoundsMax);
            Matrix4x4.Invert(field, out var toWorld);
            style.Mirror = Mirror.Of(mirror, lo, hi, toWorld);
        }
        return style;
    }
}

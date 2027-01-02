#nullable disable
using System.Numerics;
using AppoMobi.Gestures;
using DrawnUi.Draw;

namespace DrawnUi.Add3d;

// The SkSL material slots, lights, shadows, tone mapping and fog of the layer. Same names as DrawnUI for Rust's.
public partial class SkiaScene3D
{
    Surface3D _surface;
    long _frameNanos;

    Surface3D Surface => _surface ??= new Surface3D(Changed);

    /// <summary>Taps and the pointer on the objects, picked on the GPU where a movement slot moved them (see Picker).</summary>
    readonly Picker<SceneHit> _picks = new();
    /// <summary>The object the pointer went down on, while pressed: its slots see the drag.</summary>
    Object3D _pressed;

    /// <summary>A slot of the layer or of an object's material: <paramref name="ask"/> on any of them.</summary>
    bool AnySlot(Func<MaterialOverride[], bool> ask)
    {
        if (_surface == null)
            return false;
        if (ask(null))
            return true;
        foreach (var o in _objects)
            if (ask(o.Materials))
                return true;
        return false;
    }

    /// <summary>A movement slot moves surfaces and the layer has drawn on a GPU: picks wait for it.</summary>
    bool PicksOnGpu => _gpuReady && AnySlot(m => _surface.Moves(m));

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
        if (Surface3D.Pointer(args.Type) is not { } kind || !AnySlot(m => _surface.ReadsMouse(m)))
            return;
        var at = PointInside(apply);
        AskPick(kind, at.X, at.Y);
    }

    /// <summary>A tap for Tapped3D picked on the GPU after the next frame, where a movement slot drew the surfaces.</summary>
    bool TapOnGpu(SkiaSharp.SKPoint at)
    {
        if (Tapped3D == null || !PicksOnGpu)
            return false;
        AskPick(PickKind.Tap, at.X, at.Y);
        return true;
    }

    /// <summary>The picks answered since the last frame: taps to the app, the pointer into the touched object's iMouse.</summary>
    void HandlePicks()
    {
        foreach (var (kind, hit) in _picks.Take())
        {
            var o = hit != null && _byName.TryGetValue(hit.Object, out var found) ? found : null;
            var at = o != null && _surface != null ? _surface.MouseAt(hit.Uv) : (Vector2?)null;
            switch (kind)
            {
                case PickKind.Tap when hit != null:
                    Tapped3D?.Invoke(this, hit);
                    break;
                case PickKind.Press when at is { } p:
                    o.Mouse = new Vector4(p.X, p.Y, p.X, p.Y);
                    _pressed = o;
                    break;
                case PickKind.Move when at is { } p && _pressed == o:
                    o.Mouse.X = p.X;
                    o.Mouse.Y = p.Y;
                    break;
                case PickKind.Release when _pressed != null:
                    _pressed.Mouse.Z = _pressed.Mouse.W = 0;
                    _pressed = null;
                    break;
            }
        }
    }

    /// <summary>After a render: what the GPU picked, or the CPU ray where this GPU does not pick.</summary>
    void AfterPick(PickRequest? pick, int w, int h) =>
        _picks.AfterDraw(pick != null, Renderer3D.Picks, w, h,
            // ponytail: an object removed or added at a lower place between a pick and its answer (a frame or two)
            // shifts the key; key by a per-object id if games do that mid-tap. As DrawnUI for Rust.
            p =>
            {
                if (p.Item < 0 || p.Item >= _objects.Count)
                    return null;
                var o = _objects[p.Item];
                var scene = o.Model.Scene;
                return p.Node < scene.Nodes.Length
                    ? new SceneHit(o.Name, scene.Nodes[p.Node].Name, scene.MaterialOf(p.Node, p.Primitive)) { Normal = p.Normal, Uv = p.Uv }
                    : null;
            },
            // No GPU pick here: the CPU ray, where the surfaces were before moving.
            (fx, fy) =>
            {
                var (pw, ph) = SizeInPoints();
                return HitTest(fx * pw, fy * ph);
            });

    /// <summary>SkSL added to every object's surfaces unshaded (see <see cref="SkiaModel3D.GlowShader"/>); null = none.</summary>
    public string GlowShader { get => Surface.Shaders.Slots[Slot.Glow]; set => Surface.SetSlot(Slot.Glow, value); }

    /// <summary>SkSL giving the surfaces' base color (see <see cref="SkiaModel3D.ColorShader"/>); null = the material's own.</summary>
    public string ColorShader { get => Surface.Shaders.Slots[Slot.Color]; set => Surface.SetSlot(Slot.Color, value); }

    /// <summary>SkSL giving a tangent-space normal map (see <see cref="SkiaModel3D.NormalShader"/>); null = the mesh's normals.</summary>
    public string NormalShader { get => Surface.Shaders.Slots[Slot.Normal]; set => Surface.SetSlot(Slot.Normal, value); }

    /// <summary>SkSL moving each vertex (see <see cref="SkiaModel3D.MovementShader"/>); null = none.</summary>
    public string MovementShader { get => Surface.Shaders.Slots[Slot.Movement]; set => Surface.SetSlot(Slot.Movement, value); }

    /// <summary>SkSL whose alpha multiplies the surfaces' (see <see cref="SkiaModel3D.AlphaShader"/>); null = none.</summary>
    public string AlphaShader { get => Surface.Shaders.Slots[Slot.Alpha]; set => Surface.SetSlot(Slot.Alpha, value); }

    /// <summary>The slots' virtual width (512 by default).</summary>
    public float ShaderWidth { get => Surface.Shaders.Size.X; set { Surface.Shaders.Size.X = MathF.Max(1, value); Update(); } }

    /// <summary>The slots' virtual height (512 by default).</summary>
    public float ShaderHeight { get => Surface.Shaders.Size.Y; set { Surface.Shaders.Size.Y = MathF.Max(1, value); Update(); } }

    /// <summary>Sets a uniform the slots declare (their values in order).</summary>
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

    (Object3D Object, int Node, float Width, Color Color)? _selection;

    /// <summary>Outline only one object, or one named mesh node of it, with this width (points) and color.
    /// A null object name clears it and restores the layer's outline. False, selection kept, for an unknown
    /// object or node or a width not above 0. Removing or replacing the object clears it. Opaque surfaces only.</summary>
    public bool SetSelectionOutline(string objectName, string nodeName, float width, Color color)
    {
        if (objectName == null)
        {
            _selection = null;
            Update();
            return true;
        }
        if (!(width > 0 && float.IsFinite(width)) || !_byName.TryGetValue(objectName, out var o))
            return false;
        var node = -1;
        if (nodeName != null && (node = Array.FindIndex(o.Model.Scene.Nodes, n => n.Name == nodeName && n.Mesh >= 0)) < 0)
            return false;
        _selection = (o, node, width, color ?? Colors.Black);
        Update();
        return true;
    }

    public bool SetMaterialGlowShader(string name, string material, string sksl) => SetMaterialShader(name, material, Slot.Glow, sksl);
    public bool SetMaterialColorShader(string name, string material, string sksl) => SetMaterialShader(name, material, Slot.Color, sksl);
    public bool SetMaterialNormalShader(string name, string material, string sksl) => SetMaterialShader(name, material, Slot.Normal, sksl);
    public bool SetMaterialMovementShader(string name, string material, string sksl) => SetMaterialShader(name, material, Slot.Movement, sksl);
    public bool SetMaterialAlphaShader(string name, string material, string sksl) => SetMaterialShader(name, material, Slot.Alpha, sksl);

    /// <summary>One slot of one material of one object, over the layer's; null = the layer's again. False when there is no such object or material.</summary>
    bool SetMaterialShader(string name, string material, Slot slot, string sksl)
    {
        if (!_byName.TryGetValue(name, out var o))
            return false;
        var i = o.Model.Scene.MaterialNamed(material);
        if (i < 0)
            return false;
        Surface3D.SetMaterialSlot(ref o.MaterialAt(i), slot, sksl);
        Surface.Error = null;
        Changed();
        return true;
    }

    /// <summary>Why a slot did not compile, one line per program ("object 'a', material 'x': ..."); null = none.</summary>
    public string ShaderError => _surface?.Error;

    /// <summary>
    /// The lights on the layer, in field space: points, x right, y down the field (nearer), z height; empty (the
    /// default) = the look's own light.
    /// </summary>
    public IReadOnlyList<Light> Lights { get => Surface.Own; set => Surface.SetLights(value); }

    /// <summary>Lit by the canvas's lights (<see cref="DrawnUi.Views.DrawnView.SetLights"/>) instead of <see cref="Lights"/>.</summary>
    public bool UseAppLights { get => _surface?.UseAppLights ?? false; set => Surface.SetUseAppLights(value); }

    /// <summary>The objects shadow each other and the ground, from the look's light or the first sun and spot. OpenGL, WebGL2, Vulkan and Metal.</summary>
    public bool Shadows { get => _surface?.Shadows.On ?? false; set { Surface.Shadows.On = value; Update(); } }

    /// <summary>The ground under the objects showing only their shadows, this dark (0.35 by default, 0 = none).</summary>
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
    /// How far from the camera the sun's shadows go, in points (0, the default = every object). For a big field seen from
    /// close: the sun's shadow map covers only what the camera sees up to this distance, so those shadows are sharper and
    /// objects past it cast none. Same as DrawnUI for Rust's <c>shadow_reach</c>.
    /// </summary>
    public float ShadowReach { get => _surface?.Shadows.Reach ?? 0; set { Surface.Shadows.Reach = MathF.Max(value, 0); Update(); } }

    /// <summary>Film-like highlights and contrast for bright scenes; None by default.</summary>
    public ToneMapping ToneMapping { get => _surface?.Tone ?? ToneMapping.None; set { Surface.Tone = value; Update(); } }

    /// <summary>Light multiplier before tone mapping (1 by default).</summary>
    public float Exposure { get => _surface?.Exposure ?? 1; set { Surface.Exposure = MathF.Max(0, value); Update(); } }

    /// <summary>Far surfaces fade into the air's color, after tone mapping (none by default).</summary>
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

    /// <summary>
    /// A polished floor under the objects that mirrors them, on the ground the lowest one stands on; null = none (the
    /// default). Drawn on GL, Vulkan and Metal.
    /// </summary>
    public MirrorFloor? MirrorFloor { get => _surface?.MirrorFloor; set { Surface.MirrorFloor = value; Update(); } }

    /// <summary>
    /// Light and reflections from an HDR panorama (<see cref="EnvironmentImage.FromHdr"/>), in place of the lights' sky; null =
    /// none (the default). Until the panorama is read the layer draws with the sky. Drawn on GL, Vulkan and Metal.
    /// </summary>
    public Environment3D? Environment { get => _surface?.Environment; set { Surface.Environment = value; Update(); } }

    /// <summary>
    /// World to field space around an object: its tilted frame back to the ground, its own up as height, its forward
    /// as down the field.
    /// </summary>
    Matrix4x4 FieldSpace(Object3D o)
    {
        // A free camera: one world, z up as height (as DrawnUI for Rust).
        if (_camera != null)
            return Shaders3D.SwapYZ;
        // Translation (-x, y, -y), the tilt and the axis swap (made once per tilt), translation (x, y, 0): every
        // object every frame, so the two translations are folded in without matrix products.
        if (_fieldTilt != _tilt)
        {
            _fieldTilt = _tilt;
            _fieldTurn = Matrix4x4.CreateRotationX(Math3D.Radians(-_tilt)) * Shaders3D.SwapYZ;
        }
        var m = _fieldTurn;
#if BROWSER
        // Rotation about X and the Y/Z swap leave X untouched.
        m.M42 = o.Y * m.M22 - o.Y * m.M32 + o.Y;
        m.M43 = o.Y * m.M23 - o.Y * m.M33;
#else
        m.Translation = Math3D.TransformNormal(new Vector3(-o.X, o.Y, -o.Y), m) + new Vector3(o.X, o.Y, 0);
#endif
        return m;
    }

    float _fieldTilt = float.NaN;
    Matrix4x4 _fieldTurn;

    /// <summary>The shadows of the drawn objects, all standing on the layer's one ground; null without objects.</summary>
    ShadowQuality3D? _shadowQuality;
    readonly Blobs3D _blobs = new();

    /// <summary>
    /// The kind of shadows it draws with <see cref="Shadows"/> on, in place of the app's (<see cref="Add3dSettings.Shadows"/>:
    /// blob shadows on phones, shadow maps elsewhere by default); null (the default) = the app's.
    /// </summary>
    public ShadowQuality3D? ShadowQuality { get => _shadowQuality; set { _shadowQuality = value; Update(); } }

    /// <summary>The kind of shadows it draws: its own or the app's, Off without <see cref="Shadows"/>.</summary>
    internal ShadowQuality3D Quality => _surface?.Shadows.On == true ? _shadowQuality ?? Add3dSettings.Shadows : ShadowQuality3D.Off;

    /// <summary>The object gets a blob shadow: every object under Blob, under Maps those set so (<see cref="SetBlobShadow"/>), none under Off.</summary>
    bool Blobbed(Object3D o) => o.Batch == null && Quality switch
    {
        ShadowQuality3D.Blob => true,
        ShadowQuality3D.Maps => o.Blob,
        _ => false,
    };

    /// <summary>Which visible objects get a blob shadow, in order (tests).</summary>
    internal bool[] BlobbedObjects() => _objects.Where(o => Shown(o)).Select(Blobbed).ToArray();

    /// <summary>
    /// The blob shadows of the visible blob objects, on the ground the lowest object stands on: a disc as wide as an
    /// object's footprint, smaller and lighter as the object rises above it. Discs outside the view are left out. Same as
    /// DrawnUI for Rust's blobs_of.
    /// </summary>
    Blobs3D BlobsOf(in Matrix4x4 viewProj)
    {
        var s = Surface;
        if (s.Shadows.Ground <= 0)
            return null;
        float z = float.MaxValue;
        var any = false;
        foreach (var o in _objects)
        {
            if (!Shown(o))
                continue;
            any |= Blobbed(o);
            z = MathF.Min(z, BoxOf(o).Lo.Z);
        }
        if (!any)
            return null;
        var groundToWorld = GroundToWorld();
        var frustum = new Frustum3D(viewProj);
        _blobs.Strip.Clear();
        _blobs.Z = z;
        _blobs.GroundToWorld = groundToWorld;
        foreach (var o in _objects)
        {
            if (!Shown(o) || !Blobbed(o))
                continue;
            var (lo, hi) = BoxOf(o);
            // The footprint's width across (field y also holds the height an object leans toward the viewer).
            // ponytail: x extent only; a long model turned sideways gets a round disc of its depth.
            var r = (hi.X - lo.X) * 0.5f;
            if (r <= 0)
                continue;
            // Height over the ground, in disc radii: at two the shadow is gone.
            var up = Math.Clamp((lo.Z - z) / (2 * r), 0, 1);
            var radius = r * 1.6f * (1 - 0.4f * up);
            // Under its foot: the field point it stands on.
            var at = Math3D.Transform(new Vector3(o.X, o.Y, z), groundToWorld);
            if (frustum.Outside(at, radius * 1.5f))
                continue;
            _blobs.Push(o.X, o.Y, radius, s.Shadows.Ground * 1.6f * (1 - up));
        }
        return _blobs;
    }

    /// <summary>The box around the visible objects on the ground (x across, y down the field, z height); null without any.</summary>
    (Vector3 Lo, Vector3 Hi, Object3D First)? GroundBounds()
    {
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        Object3D first = null;
        foreach (var o in _objects)
        {
            if (!Shown(o))
                continue;
            first ??= o;
            var (a, b) = BoxOf(o);
#if BROWSER
            lo = new(MathF.Min(lo.X, a.X), MathF.Min(lo.Y, a.Y), MathF.Min(lo.Z, a.Z));
            hi = new(MathF.Max(hi.X, b.X), MathF.Max(hi.Y, b.Y), MathF.Max(hi.Z, b.Z));
#else
            lo = Vector3.Min(lo, a);
            hi = Vector3.Max(hi, b);
#endif
        }
        return first == null ? null : (lo, hi, first);
    }

    Shadows3D ShadowsOf(int count, int w, int h, in Matrix4x4 viewProj)
    {
        // Blob objects draw nothing into the maps: without any other caster there are none.
        if (Quality != ShadowQuality3D.Maps || _objects.All(o => !Shown(o) || Blobbed(o)) || GroundBounds() is not { } box)
            return null;
        // A ground point (x, y) is where an object standing there has its foot: the world point (x, -y, y); height
        // goes along an object's tilted up.
        var groundToWorld = GroundToWorld();
        var s = Surface;
        var shadows = Shadows3D.Of(s.Shaders.Lights, Math3D.TransformNormal(Shadows3D.OwnLight, FieldSpace(box.First)), box.Lo, box.Hi, s.Shadows.Soft, s.Shadows.Ground, groundToWorld, w, h,
            s.Shadows.Reach, viewProj);
        if (shadows != null)
            shadows.Grid = Programs3D.ShadowGridOf(s.Shadows.Samples ?? Add3dSettings.ShadowSamples);
        return shadows;
    }

    RenderStyle DaylightStyle(float outline, int count, int w, int h, in Matrix4x4 viewProj)
    {
        var s = Surface;
        s.BeforeRender(_frameNanos, Superview);
        var style = s.Style(this, _look, outline, _outlineColor, _antialias, ShadowsOf(count, w, h, viewProj));
        style.Blobs = BlobsOf(viewProj);
        if (s.MirrorFloor is { } mirror && GroundBounds() is { } box)
            style.Mirror = Mirror.Of(mirror, box.Lo, box.Hi, GroundToWorld());
        // The radius as a part of the scene's size on screen, in its units (points).
        if (style.AmbientOcclusion is { } ao)
            style.AoRadius = ao.Radius * MathF.Sqrt(w * w + h * h) / (float)Math.Max(RenderingScale, 0.01);
        // The lights' (field) space back to world, for directions: what every object's field space turns.
        if (style.LightShafts != null)
            if (_camera != null)
                style.LightsToWorld = Shaders3D.SwapYZ;
            else
                Matrix4x4.Invert(Matrix4x4.CreateRotationX(Math3D.Radians(-_tilt)) * Shaders3D.SwapYZ, out style.LightsToWorld);
        return style;
    }

    Particles3D _particles;
    /// <summary>Each set of <see cref="Particles"/> made ready, by its place (<see cref="Particles3D.And"/>).</summary>
    readonly Particles3D.Built[] _builtParticles = new Particles3D.Built[Particles3D.MaxKinds];

    /// <summary>
    /// Snow or rain over the field (<see cref="Particles3D"/>), in points: x across, y the height over the ground, z down
    /// the field. Null (the default) = none.
    /// </summary>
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

    /// <summary>A ground point (x, y) and a height to the world: an object standing at (x, y) has its foot at (x, -y, y), its up tilted with the layer.</summary>
    Matrix4x4 GroundToWorld()
    {
        if (_camera != null)
            return Shaders3D.SwapYZ;
        var t = Math3D.Radians(_tilt);
        return new Matrix4x4(1, 0, 0, 0, 0, -1, 1, 0, 0, MathF.Cos(t), MathF.Sin(t), 0, 0, 0, 0, 1);
    }

    /// <summary>
    /// The snow or rain after the <paramref name="count"/> objects: by default from a height of half the layer, over
    /// every ground point that shows, those whose fall ends past the bottom edge included.
    /// </summary>
    int AddParticles(int count, float w, float h, in Matrix4x4 viewProj)
    {
        var ground = GroundToWorld();
        var height = h * 0.5f / 1.25f;
        // x, height, down the field to the ground's x, y, height, then to the world
        var swap = new Matrix4x4(1, 0, 0, 0, 0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 1);
        Matrix4x4.Invert(ground, out var field);
        for (var i = 0; i < _particles.Sets; i++)
        {
            var b = _builtParticles[i] = _particles.Set(i).Build(Vector3.Zero, new Vector3(w, height, h + height * 1.25f * MathF.Cos(Math3D.Radians(_tilt))), _builtParticles[i], i);
            Array.Fill(b.Pose, swap * ground);
            b.Face(viewProj);
            b.Apply(Surface.Shaders);
            if (count == _items.Length)
                Array.Resize(ref _items, count * 2);
            _items[count++] = new RenderItem { Seen = b.Seen, Scene = b.Scene, Pose = b.Pose, Hidden = b.Hidden, Materials = _particles.MaterialsAt(i), Field = field, Key = Particles3D.Key };
        }
        return count;
    }

    bool SlotsAnimate()
    {
        if (_particles != null)
            return true;
        if (_surface == null)
            return false;
        if (_surface.Animates(null))
            return true;
        // Asked every frame for every object: only their own material slots, the control's are read above.
        foreach (var o in _objects)
            if (Shown(o) && o.Materials != null)
                foreach (var m in o.Materials)
                    if (m.Shaders != null && m.Shaders.Reads("iTime"))
                        return true;
        return false;
    }

    // Only the materials with their own slots: the others have no program to check (and no label is built for them).
    IEnumerable<(string, MaterialOverride)> LabeledMaterials()
    {
        foreach (var o in _objects)
            for (var i = 0; i < o.Materials.Length; i++)
                if (o.Materials[i].Shaders is { IsEmpty: false })
                    yield return ($"object '{o.Name}', material '{o.Model.Scene.Materials[i].Name}'", o.Materials[i]);
        if (_particles != null)
            foreach (var m in _particles.Materials)
                yield return ("particles", m);
    }
}

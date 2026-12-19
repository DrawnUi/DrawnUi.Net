#nullable disable
using System.Numerics;
using AppoMobi.Gestures;
using DrawnUi.Draw;
using DrawnUi.Views;
using SkiaSharp;

namespace DrawnUi.Add3d;

/// <summary>
/// What SkiaModel3D and SkiaScene3D share beyond the look: the SkSL slots and their inputs, the lights (own or the
/// canvas's), shadows, tone mapping and fog, and why slot programs did not compile.
/// </summary>
internal sealed class Surface3D
{
    public readonly ShaderInputs Shaders = new();
    public ShadowSettings Shadows = ShadowSettings.Default;
    public ToneMapping Tone;
    public float Exposure = 1;
    public Fog Fog;
    public Bloom? Bloom;
    public MotionBlur? MotionBlur;
    public AmbientOcclusion? AmbientOcclusion;
    public LightShafts? LightShafts;
    public PostChain3D PostChain;
    public DepthOfField? DepthOfField;
    public MirrorFloor? MirrorFloor;
    public Environment3D? Environment;
    /// <summary>The lights the app set on the control (<c>Lights</c>).</summary>
    public IReadOnlyList<Light> Own = Array.Empty<Light>();
    public bool UseAppLights;
    /// <summary>Why programs did not compile, one line each; null = none (or not built yet).</summary>
    public string Error;

    DrawnView _canvas;
    long _seen = -1;
    /// <summary>Something changed: frames on or off (a slot reading iTime), and one redraw.</summary>
    readonly Action _changed;

    public Surface3D(Action changed) => _changed = changed;

    public void SetSlot(Slot slot, string sksl)
    {
        Shaders.Slots = Shaders.Slots.Set(slot, sksl);
        Error = null;
        _changed();
    }

    public void SetLights(IReadOnlyList<Light> lights)
    {
        Own = lights?.ToArray() ?? Array.Empty<Light>();
        if (!UseAppLights)
            Shaders.SetLights(Own);
        Error = null;
        _changed();
    }

    public void SetUseAppLights(bool on)
    {
        UseAppLights = on;
        _seen = -1;
        if (!on)
            Shaders.SetLights(Own);
        _changed();
    }

    /// <summary>The canvas the control is on now: its lights are watched while <see cref="UseAppLights"/> is on.</summary>
    public void Follow(DrawnView canvas)
    {
        if (_canvas == canvas)
            return;
        if (_canvas != null)
            _canvas.LightsChanged -= OnLightsChanged;
        _canvas = canvas;
        _seen = -1;
        if (_canvas != null)
            _canvas.LightsChanged += OnLightsChanged;
    }

    void OnLightsChanged(object sender, EventArgs e)
    {
        if (UseAppLights)
            _changed();
    }

    /// <summary>Before a render: the canvas's lights taken when they changed (<see cref="UseAppLights"/>), the shader clock.</summary>
    public void BeforeRender(long frameNanos, DrawnView canvas)
    {
        Follow(canvas);
        if (UseAppLights && _canvas != null && _canvas.LightsRevision != _seen)
        {
            _seen = _canvas.LightsRevision;
            Shaders.SetLights(_canvas.Lights);
        }
        // The app's shader time: 2D effects and the slots run in step.
        Shaders.Time = SkiaShaderEffect.GetShaderTime(frameNanos);
    }

    /// <summary>A slot reads iTime: the surfaces move with time.</summary>
    public bool Animates(MaterialOverride[] materials) => PostChain?.Animated == true || Shaders.Reads("iTime", materials);

    /// <summary>A slot reads iMouse: the press, drag and release are hit-tested for it.</summary>
    public bool ReadsMouse(MaterialOverride[] materials) => Shaders.Reads("iMouse", materials);

    /// <summary>A movement slot moves the surfaces (the control's or a material's): taps are picked on the GPU.</summary>
    public bool Moves(MaterialOverride[] materials)
    {
        if (Shaders.Slots[Slot.Movement] != null)
            return true;
        if (materials != null)
            foreach (var m in materials)
                if (m.Shaders?[Slot.Movement] != null)
                    return true;
        return false;
    }

    /// <summary>A texture coordinate in the slots' pixels (fragCoord units), as iMouse gives it.</summary>
    public Vector2 MouseAt(Vector2 uv) => uv * Shaders.Size;

    /// <summary>What a pointer event is for slots reading iMouse: press, move, release; null = none.</summary>
    public static PickKind? Pointer(TouchActionResult type) => type switch
    {
        TouchActionResult.Down => PickKind.Press,
        TouchActionResult.Panning => PickKind.Move,
        TouchActionResult.Up => PickKind.Release,
        _ => null,
    };

    /// <summary>The control's style this frame; <paramref name="owner"/> is redrawn once its environment is read.</summary>
    public RenderStyle Style(SkiaControl owner, Look look, float outline, Color outlineColor, bool? antialias, Shadows3D shadows) => new()
    {
        Environment = Environment,
        Env = Environment?.Image?.Data(owner),
        Look = look,
        Outline = outline,
        OutlineColor = Math3D.Srgb(outlineColor),
        Samples = Add3dSettings.Samples(antialias),
        Tone = Tone,
        Exposure = Exposure,
        Fog = Fog,
        Bloom = Bloom,
        MotionBlur = MotionBlur,
        AmbientOcclusion = AmbientOcclusion,
        LightShafts = LightShafts,
        PostChain = PostChain,
        DepthOfField = DepthOfField,
        Shaders = Shaders,
        Shadows = shadows,
    };

    /// <summary>After a render: why its programs did not compile, each named by its material (<paramref name="label"/>).</summary>
    public void Drawn(GRContext gr, IEnumerable<(string Label, MaterialOverride Material)> materials)
    {
        if (Error != null || gr == null)
            return;
        List<string> lines = null;
        var own = Renderer3D.SlotsError(gr, Shaders.Slots);
        if (own != null)
            (lines ??= new()).Add(own);
        foreach (var (label, m) in materials)
            if (m.Shaders != null && !m.Shaders.IsEmpty && Renderer3D.SlotsError(gr, Shaders.Slots.With(m.Shaders)) is { } error)
                (lines ??= new()).Add($"{label}: {error}");
        if (lines != null)
            Error = string.Join("\n", lines.Distinct());
    }

    /// <summary>Starts the programs this control needs on the context, ahead of its first frame (<see cref="Prefetch3D"/>).</summary>
    public void Prepare(GRContext gr, IEnumerable<MaterialOverride> materials)
    {
        Renderer3D.PrepareSlots(gr, Shaders.Slots);
        foreach (var m in materials)
            if (m.Shaders != null && !m.Shaders.IsEmpty)
                Renderer3D.PrepareSlots(gr, Shaders.Slots.With(m.Shaders));
    }

    /// <summary>A material's slots with one changed.</summary>
    public static void SetMaterialSlot(ref MaterialOverride m, Slot slot, string sksl) =>
        m.Shaders = (m.Shaders ?? Slots.Empty).Set(slot, sksl);
}

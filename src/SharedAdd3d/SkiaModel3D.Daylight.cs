#nullable disable
using System.Numerics;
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

    /// <summary>
    /// SkSL added to every surface unshaded, as light it gives off (a 2D <see cref="SkiaShaderEffect"/>'s text:
    /// <c>half4 main(float2 fragCoord)</c>, fragCoord = uv * <see cref="ShaderWidth"/>, <see cref="ShaderHeight"/>);
    /// null = none. OpenGL and WebGL2.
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

    /// <summary>
    /// The lights on the model, in its own space (x right, y toward its front, z up, the model's center at 0 and its
    /// framed sphere of radius 1); empty (the default) = the look's own light.
    /// </summary>
    public IReadOnlyList<Light> Lights { get => Surface.Own; set => Surface.SetLights(value); }

    /// <summary>Lit by the canvas's lights (<see cref="DrawnUi.Views.DrawnView.SetLights"/>) instead of <see cref="Lights"/>.</summary>
    public bool UseAppLights { get => _surface?.UseAppLights ?? false; set => Surface.SetUseAppLights(value); }

    /// <summary>The model shadows itself, from the look's light or the first sun and the first spot of its lights. OpenGL and WebGL2.</summary>
    public bool Shadows { get => _surface?.Shadows.On ?? false; set { Surface.Shadows.On = value; Update(); } }

    /// <summary>A floor under the model showing only its shadows, this dark (0.35 by default, 0 = none).</summary>
    public float GroundShadow { get => _surface?.Shadows.Ground ?? 0.35f; set { Surface.Shadows.Ground = Math.Clamp(value, 0, 1); Update(); } }

    /// <summary>The shadows' edges, 0 hard to 1 very soft (0.5 by default).</summary>
    public float ShadowSoftness { get => _surface?.Shadows.Soft ?? 0.5f; set { Surface.Shadows.Soft = Math.Clamp(value, 0, 1); Update(); } }

    /// <summary>Film-like highlights and contrast for bright scenes (<see cref="Add3d.ToneMapping.AcesFilmic"/>); None by default.</summary>
    public ToneMapping ToneMapping { get => _surface?.Tone ?? ToneMapping.None; set { Surface.Tone = value; Update(); } }

    /// <summary>Light multiplier before tone mapping (1 by default).</summary>
    public float Exposure { get => _surface?.Exposure ?? 1; set { Surface.Exposure = MathF.Max(0, value); Update(); } }

    /// <summary>Far surfaces fade into the air's color, after tone mapping (<see cref="Add3d.Fog.None"/> by default).</summary>
    public Fog Fog { get => _surface?.Fog ?? default; set { Surface.Fog = value; Update(); } }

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

    RenderStyle DaylightStyle(Look look, float outline, Color outlineColor, bool antialias, int w, int h, out Matrix4x4 field)
    {
        var s = Surface;
        s.BeforeRender(_frameNanos, Superview);
        field = LightSpace();
        Shadows3D shadows = null;
        if (s.Shadows.On)
        {
            var (lo, hi) = Shadows3D.Moved(field, _scene.BoundsMin, _scene.BoundsMax);
            Matrix4x4.Invert(field, out var toWorld);
            shadows = Shadows3D.Of(s.Shaders.Lights, Vector3.TransformNormal(Shadows3D.OwnLight, field), lo, hi, s.Shadows.Soft, s.Shadows.Ground, toWorld, w, h);
        }
        return s.Style(look, outline, outlineColor, antialias, shadows);
    }
}

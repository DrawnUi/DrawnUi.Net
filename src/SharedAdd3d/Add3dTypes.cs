#nullable disable
using System.Numerics;
using DrawnUi;
using DrawnUi.Draw;

namespace DrawnUi.Add3d;

/// <summary>
/// How 3D is drawn (<see cref="SkiaModel3D.Look"/>, <see cref="SkiaScene3D.Look"/>).
/// </summary>
public enum Look
{
    /// <summary>Shaded by a light and the sky (the default).</summary>
    Lit,

    /// <summary>Two tones, lit and shade, like a cartoon.</summary>
    Toon,

    /// <summary>Each color as it is, no shading: an illustration (with an outline).</summary>
    Flat
}

/// <summary>How lit colors become screen colors (three.js toneMapping), after <c>Exposure</c>.</summary>
public enum ToneMapping
{
    /// <summary>As they are, clipped at white (the default).</summary>
    None,

    /// <summary>The ACES filmic curve (three.js ACESFilmicToneMapping): a bright sun and deep shadows in one image,
    /// highlights rolling off instead of clipping.</summary>
    AcesFilmic,
}

/// <summary>The kinds of <see cref="Fog"/>.</summary>
public enum FogKind
{
    None,
    Linear,
    Exp2,
}

/// <summary>
/// Distance fog (three.js Fog / FogExp2): far surfaces fade toward the fog color, as air does over a city or a landscape.
/// Distances in the units of the model and its <see cref="Camera3D"/>; drawn where the eye has a position (an app
/// camera, a model viewer). Same as DrawnUI for Rust's <c>Fog</c>.
/// </summary>
public readonly record struct Fog(FogKind Kind, Color Color, float Near, float Far, float Density)
{
    /// <summary>No fog (the default).</summary>
    public static Fog None => default;

    /// <summary>Clear up to <paramref name="near"/>, fully the fog color from <paramref name="far"/> on, a straight blend between.</summary>
    public static Fog Linear(Color color, float near, float far) => new(FogKind.Linear, color, near, far, 0);

    /// <summary>Thicker with distance, never fully clear: 1 - exp(-(density * distance)^2).</summary>
    public static Fog Exp2(Color color, float density) => new(FogKind.Exp2, color, 0, 0, density);
}

/// <summary>
/// A glow around the bright parts of the image (three.js UnrealBloomPass): fire, lamps, lit windows, emissive materials,
/// the sun on water. The image is drawn with light brighter than white kept, the parts brighter than
/// <paramref name="Threshold"/> are blurred over a chain of smaller copies and added back, then tone mapping and exposure
/// make screen colors of it all. Same as DrawnUI for Rust's <c>Bloom</c>.
/// </summary>
/// <param name="Strength">How much glow is added (1 = as bright as the parts it comes from).</param>
/// <param name="Radius">How far the glow spreads, 0 (tight around the bright parts) to 1 (wide haze).</param>
/// <param name="Threshold">Linear brightness a part needs to glow: 1 = brighter than white only (emissive materials
/// with a strength over 1, fire, lamps); 0 = everything glows a little.</param>
public readonly record struct Bloom(float Strength = 1, float Radius = 0.4f, float Threshold = 1)
{
    /// <summary>The default glow (<c>new Bloom()</c> of a struct would otherwise be all zeros).</summary>
    public Bloom() : this(1f, 0.4f, 1f) { }
}

/// <summary>
/// Motion blur: what moves on screen between two frames (the camera, a turning model, a running mob) is smeared along
/// its path, as a camera with an open shutter sees it. Each pixel knows how far its surface moved since the frame
/// before, and the image is blurred along that path in a last pass. Same as DrawnUI for Rust's <c>MotionBlur</c>.
/// </summary>
/// <param name="Shutter">How long the shutter stays open, as a part of the time between frames: 0.5 (the default)
/// blurs over half of each move, 1 over all of it.</param>
/// <param name="Samples">Reads along each pixel's path (4 to 16, 8 by default): more is smoother on fast moves.</param>
public readonly record struct MotionBlur(float Shutter = 0.5f, int Samples = 8)
{
    /// <summary>The default blur (<c>new MotionBlur()</c> of a struct would otherwise be all zeros).</summary>
    public MotionBlur() : this(0.5f, 8) { }
}

/// <summary>
/// Ambient occlusion (three.js <c>SAOPass</c> / <c>GTAOPass</c>): creases, corners and the ground under and between objects
/// get less of the light from all around, so the image gains contact and depth. Drawn from the scene's depth at half size,
/// after the scene, darkening it before the glow. Same as DrawnUI for Rust's <c>AmbientOcclusion</c>.
/// </summary>
/// <param name="Radius">How far a surface shades the surfaces around it, as a part of the scene's size (a model's size; a
/// scene's size on screen): 0.05 by default.</param>
/// <param name="Intensity">How dark the shade gets (1 by default, 0 = none, up to about 3).</param>
public readonly record struct AmbientOcclusion(float Radius = 0.05f, float Intensity = 1)
{
    /// <summary>The default shade (<c>new AmbientOcclusion()</c> of a struct would otherwise be all zeros).</summary>
    public AmbientOcclusion() : this(0.05f, 1f) { }
}

/// <summary>
/// Light shafts (three.js god rays): the sun's light streaming through the gaps between objects and across the air in front
/// of them. The sun is the first <see cref="LightKind.Directional"/> light, seen where nothing is drawn; while it is behind
/// the camera there are none. Drawn from the scene's depth at a quarter of the size, after the scene, added before the glow.
/// Same as DrawnUI for Rust's <c>LightShafts</c>.
/// </summary>
/// <param name="Strength">How bright the shafts are, times the sun's own light (0.6 by default).</param>
/// <param name="Length">How far the shafts reach from the sun, as a part of the way to each pixel (0.8 by default; 1 = all the way).</param>
/// <param name="SunSize">The sun's size as a part of the control's height (0.06 by default).</param>
public readonly record struct LightShafts(float Strength = 0.6f, float Length = 0.8f, float SunSize = 0.06f)
{
    /// <summary>The default shafts (<c>new LightShafts()</c> of a struct would otherwise be all zeros).</summary>
    public LightShafts() : this(0.6f, 0.8f, 0.06f) { }
}

/// <summary>
/// Light shafts as a frame draws them: the sun on screen (uv, 0 at the bottom left as GL draws), its light (linear, times the
/// strength and how near the screen it is), the shafts' length and the sun's radius as a part of the height. Not
/// <see cref="Seen"/> without a sun, or while it is behind the camera or far off screen: the targets stay, the pass is left out.
/// </summary>
internal readonly record struct Shafts(bool Seen, Vector2 Sun, Vector3 Color, float Length, float Disc)
{
    /// <summary>
    /// The first directional light of <paramref name="lights"/> (the lights' space; <paramref name="toWorld"/> turns its
    /// direction into what <paramref name="viewProj"/> takes) is the sun, seen where its rays come from.
    /// </summary>
    public static Shafts Of(LightShafts s, IReadOnlyList<Light> lights, in Matrix4x4 toWorld, in Matrix4x4 viewProj)
    {
        foreach (var l in lights)
        {
            if (l.Kind != LightKind.Directional)
                continue;
            // The rays shine toward the light's direction: the sun is the other way, at the end of the view.
            var toward = -Math3D.TransformNormal(l.Direction, toWorld);
            if (toward.LengthSquared() > 0)
                toward = Vector3.Normalize(toward);
            var clip = Math3D.Transform(new Vector4(toward, 0), viewProj);
            if (clip.W <= 1e-4f || s.Strength <= 0)
                return default;
            var ndc = new Vector2(clip.X, clip.Y) / clip.W;
            // Full while the sun is within half a screen of the edge, none from two screens out.
            var off = MathF.Max(MathF.Max(MathF.Abs(ndc.X), MathF.Abs(ndc.Y)) - 1.5f, 0);
            var near = 1 - MathF.Min(off / 2.5f, 1);
            if (near <= 0)
                return default;
            float F(float v) => MathF.Pow(v, 2.2f) * MathF.Max(l.Intensity, 0) * s.Strength * near;
            var c = l.Color;
            return new Shafts(true, ndc * 0.5f + new Vector2(0.5f), new Vector3(F(c.Red), F(c.Green), F(c.Blue)), Math.Clamp(s.Length, 0, 1), MathF.Max(s.SunSize, 1e-3f));
        }
        return default;
    }

    /// <summary>The shafts' images: a quarter of the control's size each way (soft light, the cost of a sixteenth of its pixels).</summary>
    public static (int W, int H) Size(int w, int h) => (Math.Max(1, w / 4), Math.Max(1, h / 4));
}

/// <summary>
/// A polished floor under the model that mirrors it: the model drawn a second time upside down below the floor (the
/// bottom of its bounds), fading out with the height above the floor. Seen from above the floor only. Same as DrawnUI
/// for Rust's <c>MirrorFloor</c>.
/// </summary>
/// <param name="Strength">How much of the model the floor mirrors where it touches it (0.35 by default; 1 = a perfect mirror).</param>
/// <param name="Fade">The height where the reflection is gone, as a part of the model's height (0.5 by default).</param>
public readonly record struct MirrorFloor(float Strength = 0.35f, float Fade = 0.5f)
{
    /// <summary>The default floor (<c>new MirrorFloor()</c> of a struct would otherwise be all zeros).</summary>
    public MirrorFloor() : this(0.35f, 0.5f) { }
}

/// <summary>
/// A mirror floor as a frame draws it: <see cref="Matrix"/> mirrors the world across the floor, <see cref="Plane"/> is the
/// floor in the world (normal, offset; above it = positive), <see cref="Fade"/> the strength and 1 / the height where the
/// reflection is gone.
/// </summary>
internal readonly record struct Mirror(Matrix4x4 Matrix, Vector4 Plane, Vector2 Fade)
{
    /// <summary>
    /// The floor at the bottom of the objects' bounds in ground space (<paramref name="lo"/>, <paramref name="hi"/>, z up).
    /// The objects show flipped along their own up (a layer's objects lean toward the viewer: their up is not the floor's
    /// normal), the plane is the ground's, the fade a part of the objects' height. Same as DrawnUI for Rust's mirror_of.
    /// </summary>
    public static Mirror Of(MirrorFloor m, Vector3 lo, Vector3 hi, in Matrix4x4 groundToWorld)
    {
        var reflect = Matrix4x4.CreateScale(1, 1, -1) * Matrix4x4.CreateTranslation(0, 0, 2 * lo.Z);
        var c = (lo + hi) * 0.5f;
        var foot = Math3D.Transform(new Vector3(c.X, c.Y, lo.Z), groundToWorld);
        var up = Math3D.Transform(new Vector3(c.X, c.Y, hi.Z), groundToWorld) - foot;
        var n = Vector3.Cross(new Vector3(groundToWorld.M11, groundToWorld.M12, groundToWorld.M13), new Vector3(groundToWorld.M21, groundToWorld.M22, groundToWorld.M23));
        n = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : up.LengthSquared() > 0 ? Vector3.Normalize(up) : Vector3.UnitZ;
        if (Vector3.Dot(n, up) < 0)
            n = -n;
        Matrix4x4.Invert(groundToWorld, out var worldToGround);
        return new Mirror(worldToGround * reflect * groundToWorld, new Vector4(n, -Vector3.Dot(n, foot)),
            new Vector2(Math.Clamp(m.Strength, 0, 1), 1 / (MathF.Max(m.Fade, 0.01f) * MathF.Max(Vector3.Dot(up, n), 1e-4f))));
    }

    /// <summary>The camera mirrored across the floor; false while the camera is below the floor or nothing is mirrored.</summary>
    public bool ViewProj(in Matrix4x4 viewProj, out Matrix4x4 mirrored)
    {
        mirrored = Matrix * viewProj;
        return Fade.X > 0 && Vector4.Dot(Plane, Math3D.Eye(viewProj)) > 0;
    }
}

/// <summary>
/// A camera the app places (<see cref="SkiaModel3D.Camera"/>), in the scene's own units (as <see cref="ModelHit.Point"/>,
/// y up as in glTF): where it is, the point it looks at, its vertical field of view in degrees, how near and far it sees.
/// Same as DrawnUI for Rust's <c>Camera3D</c>.
/// </summary>
public readonly record struct Camera3D(Vector3 Position, Vector3 LookAt, float FovDeg, float Near, float Far)
{
    /// <summary>
    /// One frame of a camera trailing <paramref name="target"/>: it glides toward target + offset and turns toward
    /// target, <paramref name="stiffness"/> per second (about 5: catches up in under a second), the same on any frame
    /// rate. Call it each frame with the frame's seconds, then set <see cref="SkiaModel3D.Camera"/>.
    /// </summary>
    public Camera3D Follow(Vector3 target, Vector3 offset, float seconds, float stiffness)
    {
        var k = 1 - MathF.Exp(-MathF.Max(stiffness, 0) * MathF.Max(seconds, 0));
        return this with { Position = Math3D.Lerp(Position, target + offset, k), LookAt = Math3D.Lerp(LookAt, target, k) };
    }

    /// <summary>The scene seen through it at this width / height.</summary>
    internal Matrix4x4 ViewProj(float aspect)
    {
        var toward = LookAt - Position;
        toward = toward.LengthSquared() > 0 ? Vector3.Normalize(toward) : -Vector3.UnitZ;
        // Looking straight up or down: z is up on screen instead of y.
        var up = Vector3.Cross(toward, Vector3.UnitY).LengthSquared() < 1e-6f ? -Vector3.UnitZ * MathF.Sign(toward.Y) : Vector3.UnitY;
        var near = MathF.Max(Near, 1e-4f);
        return Matrix4x4.CreateLookAt(Position, Position + toward, up)
            * Math3D.PerspectiveGl(Math3D.Radians(Math.Clamp(FovDeg, 1, 179)), aspect, near, MathF.Max(Far, near * 1.001f));
    }
}

/// <summary>
/// What a tap on a <see cref="SkiaModel3D"/> hit: the node and the material under the finger, and the point in the scene.
/// </summary>
/// <param name="Node">The glTF node's name ("" when it has none).</param>
/// <param name="Material">The material's name ("" when it has none).</param>
/// <param name="Point">Where the ray met the surface, in scene units.</param>
public sealed record ModelHit(string Node, string Material, Vector3 Point)
{
    /// <summary>The surface's direction there, facing the viewer.</summary>
    public Vector3 Normal { get; init; }

    /// <summary>The texture coordinate there (glTF: 0..1, v down); slots see the pointer as iMouse there.</summary>
    public Vector2 Uv { get; init; }
}

/// <summary>
/// How smooth the edges of 3D controls are (multisampling): the app's level for every 3D control that does not set its
/// own <c>Antialias</c>. A setting for players too, as in a game's graphics menu: <see cref="Add3dSettings.Antialias"/>
/// changes it while the app runs and every 3D control redraws at once.
/// </summary>
public enum Antialias3D
{
    /// <summary>Hard edges; nothing extra drawn or kept.</summary>
    Off,
    /// <summary>2 samples a pixel.</summary>
    X2,
    /// <summary>4 samples a pixel (the default), or the most the GPU offers.</summary>
    X4,
}

/// <summary>
/// The kind of shadows a <see cref="SkiaScene3D"/> with <c>Shadows</c> on draws: the app's level for every layer that does
/// not set its own <c>ShadowQuality</c>. A setting for players too, as in a game's graphics menu:
/// <see cref="Add3dSettings.Shadows"/> changes it while the app runs and every layer redraws at once.
/// </summary>
public enum ShadowQuality3D
{
    /// <summary>No shadows.</summary>
    Off,
    /// <summary>A soft dark disc on the ground under each object: about as fast as no shadows (a mid phone: 500 objects at 59 fps, 25 with shadow maps).</summary>
    Blob,
    /// <summary>Each object casts its real shape from the lights (shadow maps).</summary>
    Maps,
}

/// <summary>Settings shared by every 3D control of the app.</summary>
public static class Add3dSettings
{
    /// <summary>
    /// Writes the 3D details to the log: a view that is not ready yet, load times, what this GPU cannot do. False by default.
    /// Real failures (3D cannot start, a shader fails, a file cannot be read) are logged either way.
    /// </summary>
    public static bool LogEnabled;

#if ANDROID || IOS
    static ShadowQuality3D _shadows = ShadowQuality3D.Blob;
#else
    static ShadowQuality3D _shadows = ShadowQuality3D.Maps;
#endif

    /// <summary>
    /// The kind of shadows of every <see cref="SkiaScene3D"/> that does not set its own <c>ShadowQuality</c>: Blob on
    /// phones (Android, iOS), Maps on desktop and in the browser until the app sets another. Setting it redraws every layer.
    /// </summary>
    public static ShadowQuality3D Shadows
    {
        get => _shadows;
        set
        {
            if (_shadows == value)
                return;
            _shadows = value;
            lock (Smoothed)
            {
                Smoothed.RemoveAll(w => !w.TryGetTarget(out _));
                foreach (var w in Smoothed)
                    if (w.TryGetTarget(out var control))
                        control.Update();
            }
        }
    }

#if ANDROID
    static float _renderScale = 0.8f;
#else
    static float _renderScale = 1f;
#endif

    /// <summary>
    /// The resolution every 3D control draws at, as a share of its size in pixels (0.25 to 1), then scaled up to fill
    /// it: 0.8 on Android, 1 elsewhere until the app sets another. Fewer pixels to shade keep heavy scenes fluid on
    /// phones; 1 draws every pixel. Setting it redraws every 3D control.
    /// </summary>
    public static float RenderScale
    {
        get => _renderScale;
        set
        {
            value = Math.Clamp(value, 0.25f, 1f);
            if (_renderScale == value)
                return;
            _renderScale = value;
            lock (Smoothed)
            {
                Smoothed.RemoveAll(w => !w.TryGetTarget(out _));
                foreach (var w in Smoothed)
                    if (w.TryGetTarget(out var control))
                        control.Update();
            }
        }
    }

    /// <summary>The pixels a control of <paramref name="w"/> x <paramref name="h"/> draws its 3D at (<see cref="RenderScale"/>).</summary>
    internal static (int W, int H) Scaled(int w, int h) =>
        _renderScale >= 1f ? (w, h) : (Math.Max(1, (int)MathF.Round(w * _renderScale)), Math.Max(1, (int)MathF.Round(h * _renderScale)));

    static Antialias3D _antialias = Antialias3D.X4;
    static readonly List<WeakReference<SkiaControl>> Smoothed = new();

    /// <summary>
    /// The smooth-edges level of every 3D control that does not set its own <c>Antialias</c> (X4 until the app sets
    /// another). Setting it redraws every 3D control at the new level. Smoothing costs GPU memory on desktop and in the
    /// browser (about 28 more bytes per pixel of a control at 4x); on phones it stays in the GPU's tile memory.
    /// </summary>
    public static Antialias3D Antialias
    {
        get => _antialias;
        set
        {
            if (_antialias == value)
                return;
            _antialias = value;
            lock (Smoothed)
            {
                Smoothed.RemoveAll(w => !w.TryGetTarget(out _));
                foreach (var w in Smoothed)
                    if (w.TryGetTarget(out var control))
                        control.Update();
            }
        }
    }

#if ANDROID || IOS || MACCATALYST
    static Antialias3D _hdrAntialias = Antialias3D.X2;
#else
    static Antialias3D _hdrAntialias = Antialias3D.X4;
#endif

    /// <summary>
    /// The most smooth-edges a 3D control uses while it draws with bloom (X2 on phones, X4 on desktop and in the
    /// browser): there each sample is a half-float pixel, and on a phone 4x costs about 4 ms a frame over 1x with no
    /// visible difference at phone density. X4 = as without bloom. A control's own <c>Antialias</c> is capped too.
    /// </summary>
    public static Antialias3D HdrAntialias
    {
        get => _hdrAntialias;
        set
        {
            if (_hdrAntialias == value)
                return;
            _hdrAntialias = value;
            lock (Smoothed)
                foreach (var w in Smoothed)
                    if (w.TryGetTarget(out var control))
                        control.Update();
        }
    }

    /// <summary>Samples a pixel at most while drawing with bloom.</summary>
    internal static int HdrSamples => _hdrAntialias switch { Antialias3D.Off => 0, Antialias3D.X2 => 2, _ => 4 };

    /// <summary>1, 4, 9 or 16: the n x n tap count nearest to <paramref name="samples"/>.</summary>
    public static int SnapShadowSamples(int samples)
    {
        var side = Math.Clamp((int)MathF.Round(MathF.Sqrt(Math.Max(1, samples))), 1, 4);
        return side * side;
    }

    static int? _shadowSamples;

    /// <summary>
    /// Shadow-map samples per pixel for every 3D control that does not set its own <c>ShadowSamples</c>: 1 (hard
    /// edges), 4, 9 or 16 (softest); other values snap to the nearest. Null (the default) keeps each control's own
    /// default. More samples give softer shadow edges and cost more on every shaded pixel. Setting it redraws every 3D
    /// control; setting the same value again does nothing, so a slider can set it on every move.
    /// </summary>
    public static int? ShadowSamples
    {
        get => _shadowSamples;
        set
        {
            var snapped = value is int n ? SnapShadowSamples(n) : (int?)null;
            if (_shadowSamples == snapped)
                return;
            _shadowSamples = snapped;
            lock (Smoothed)
            {
                Smoothed.RemoveAll(w => !w.TryGetTarget(out _));
                foreach (var w in Smoothed)
                    if (w.TryGetTarget(out var control))
                        control.Update();
            }
        }
    }

    /// <summary>A 3D control follows the level (redrawn when it changes).</summary>
    internal static void Follow(SkiaControl control)
    {
        lock (Smoothed)
            Smoothed.Add(new WeakReference<SkiaControl>(control));
    }

    /// <summary>Samples a pixel for a control: its own choice (on = 4) or the app's level.</summary>
    internal static int Samples(bool? own) => own switch
    {
        true => 4,
        false => 0,
        _ => _antialias switch { Antialias3D.Off => 0, Antialias3D.X2 => 2, _ => 4 },
    };
}

/// <summary>Where loading a model's <see cref="SkiaModel3D.Source"/> stands.</summary>
public enum LoadState3D
{
    /// <summary>The file is on its way.</summary>
    Loading,
    /// <summary>The model is shown (also a model given as bytes or made in code).</summary>
    Ready,
    /// <summary>It could not be loaded or read: the reason is in <see cref="SkiaModel3D.Error"/>.</summary>
    Failed,
}

/// <summary>
/// Where a 3D point of a model shows in its control (<see cref="SkiaModel3D.ScreenPosition"/>): points from the control's
/// top left, and whether the model's own surface hides it (a pin on the far side of a globe, a hotspot behind the
/// model). Same as DrawnUI for Rust's PointOnScreen.
/// </summary>
public readonly record struct PointOnScreen(float X, float Y, bool Occluded);

/// <summary>
/// What a tap on a <see cref="SkiaScene3D"/> hit: the object by its name, and the node and material of its model under the finger.
/// </summary>
/// <param name="Object">The object's name given to <see cref="SkiaScene3D.Add"/>.</param>
/// <param name="Node">The node of its model ("" when it has none).</param>
/// <param name="Material">The material of its model ("" when it has none).</param>
public sealed record SceneHit(string Object, string Node, string Material)
{
    /// <summary>The surface's direction there, facing the viewer.</summary>
    public Vector3 Normal { get; init; }

    /// <summary>The texture coordinate there (glTF: 0..1, v down); slots see the pointer as iMouse there.</summary>
    public Vector2 Uv { get; init; }
}

/// <summary>
/// An object's animation played with PlayOnce or Hold ended (<see cref="SkiaScene3D.AnimationEnded"/>).
/// </summary>
/// <param name="Object">The object's name.</param>
/// <param name="Animation">The animation's name.</param>
public sealed record SceneAnimationEnded(string Object, string Animation);

/// <summary>An animation playing: its index and seconds into it.</summary>
internal struct Track
{
    public int Animation;
    public float Time;
    public bool Looped;

    public Track(int animation, float time, bool looped)
    {
        Animation = animation;
        Time = time;
        Looped = looped;
    }
}

/// <summary>A material changed from code (SetMaterialColor, SetMaterialVisible, SetMaterialImage).</summary>
internal struct MaterialOverride
{
    public bool HasColor;
    /// <summary>Linear RGBA.</summary>
    public Vector4 Color;
    public bool Hidden;
    /// <summary>An image in place of the file's own, null = the file's.</summary>
    public Texture3D Image;
    public Vector2? Clearcoat, Anisotropy;
    public Vector3? Transmission;
    public bool HasRoughness;
    /// <summary>0 glossy .. 1 matte, in place of the file's roughness.</summary>
    public float Roughness;
    /// <summary>The material's own SkSL slots over the control's (SetMaterialGlowShader, ...), null = none.</summary>
    public Slots Shaders;
}

/// <summary>
/// An image to put on a material (<see cref="SkiaModel3D.SetMaterialImage"/>, <see cref="SkiaScene3D.SetMaterialImage"/>):
/// a PNG / JPEG / WebP file, or any Skia image (a photo, a pattern drawn in code). One copy of its pixels is uploaded
/// once per GPU context, however many materials and controls show it. It wraps by the surface's texture coordinates
/// (the model file's, or those of the shapes made in code) and is multiplied by the material's color: a white material
/// shows it as it is.
/// </summary>
public sealed class Texture3D
{
    internal readonly Image3D Pixels;

    internal Texture3D(Image3D pixels) => Pixels = pixels;

    /// <summary>Decode color and matching separate opacity map. Red channel supplies linear coverage.</summary>
    public static Texture3D DecodeWithAlpha(byte[] color, byte[] mask)
    {
        var rgb = Scene3D.DecodeImage(color);
        var alpha = Scene3D.DecodeImage(mask);
        if (rgb == null || alpha == null || rgb.Width != alpha.Width || rgb.Height != alpha.Height)
            throw new ArgumentException("Color and opacity maps must decode at identical dimensions.");
        var target = rgb.Rgba;
        var mask8 = alpha.Rgba;
        for (int i = 0; i < target.Length; i += 4) target[i + 3] = mask8[i];
        GC.KeepAlive(alpha);
        return new Texture3D(rgb);
    }

    /// <summary>From encoded bytes (PNG, JPEG, WebP); null when they are not an image.</summary>
    public static Texture3D Decode(byte[] encoded)
    {
        var pixels = Scene3D.DecodeImage(encoded);
        return pixels == null ? null : new Texture3D(pixels);
    }

    /// <summary>From a Skia image in memory (decoded, or drawn on a raster surface); null for an image that lives on the GPU only.</summary>
    public static Texture3D FromImage(SkiaSharp.SKImage image)
    {
        var pixels = Scene3D.ImagePixels(image);
        return pixels == null ? null : new Texture3D(pixels);
    }

    /// <summary>Width in pixels.</summary>
    public int Width => Pixels.Width;

    /// <summary>Height in pixels.</summary>
    public int Height => Pixels.Height;
}

/// <summary>Fixed glTF weight storage matching shared vertex shader.</summary>
[System.Runtime.CompilerServices.InlineArray(8)]
internal struct MorphWeights3D
{
    float _first;
}

/// <summary>Local translation, rotation, scale and morph weights.</summary>
internal struct NodeTransform
{
    public MorphWeights3D Morph;
    public Vector3 T;
    public Quaternion R;
    public Vector3 S;

    // `in`: past the 8 float argument registers, Mono AOT on arm64 (iOS Release) reads stack-passed float structs
    // wrong (dotnet/runtime#135197)
    public NodeTransform(in Vector3 t, in Quaternion r, in Vector3 s)
    {
        T = t;
        R = r;
        S = s;
    }

    /// <summary>The matrix in System.Numerics order (row vectors): scale, then rotation, then translation.</summary>
    public readonly Matrix4x4 ToMatrix()
    {
        var m = Matrix4x4.CreateFromQuaternion(R);
        m.M11 *= S.X; m.M12 *= S.X; m.M13 *= S.X;
        m.M21 *= S.Y; m.M22 *= S.Y; m.M23 *= S.Y;
        m.M31 *= S.Z; m.M32 *= S.Z; m.M33 *= S.Z;
        m.M41 = T.X; m.M42 = T.Y; m.M43 = T.Z;
        return m;
    }
}

#if !WORLD3D_STANDALONE
/// <summary>Colors and the GL math both engines share.</summary>
/// <summary>
/// A pass's frustum (the camera's, or a light's for a shadow map): surfaces whose sphere at rest is outside it are
/// not drawn. Same as DrawnUI for Rust's frustum and may_show.
/// </summary>
internal readonly struct Frustum3D
{
    readonly Vector4 _left, _right, _bottom, _top, _near, _far;

    /// <summary>The six planes of <paramref name="vp"/>, each with a normal of length 1 (a point inside is on the positive side of all).</summary>
    public Frustum3D(in Matrix4x4 vp)
    {
        // System.Numerics multiplies rows: clip = point * vp, so x, y, z and w are vp's columns.
        Vector4 x = new(vp.M11, vp.M21, vp.M31, vp.M41), y = new(vp.M12, vp.M22, vp.M32, vp.M42);
        Vector4 z = new(vp.M13, vp.M23, vp.M33, vp.M43), w = new(vp.M14, vp.M24, vp.M34, vp.M44);
        static Vector4 N(Vector4 p) => p / MathF.Max(new Vector3(p.X, p.Y, p.Z).Length(), 1e-12f);
        (_left, _right, _bottom, _top, _near, _far) = (N(w + x), N(w - x), N(w + y), N(w - y), N(w + z), N(w - z));
    }

    /// <summary>
    /// Whether primitive <paramref name="p"/> of <paramref name="item"/>'s node <paramref name="node"/> may show in this
    /// frustum. A skinned mesh is placed by its joints: its sphere around where its joints take it (<see cref="SkinSphere"/>).
    /// A shadow map's pass places objects in the lights' space (the item's field, as the vertex shader does): its planes
    /// are tested there.
    /// </summary>
    public bool MayShow(in RenderItem item, int node, Primitive3D p, bool shadow)
    {
        var scene = item.Scene;
        Matrix4x4 pose;
        Vector3 center;
        float radius;
        if (scene.Nodes[node].Skin >= 0 && scene.Nodes[node].Skin < scene.Skins.Length)
        {
            // Placed by its joints, in the world: the shadow pass's field space around it.
            var s = SkinSphere(item, node);
            if (s.W < 0)
                return true;
            (center, radius, pose) = (new Vector3(s.X, s.Y, s.Z), s.W, shadow ? item.Field : Matrix4x4.Identity);
        }
        else
        {
            if (shadow)
                Math3D.Multiply(in item.Pose[node], in item.Field, out pose);
            else
                pose = item.Pose[node];
            (center, radius) = p.Sphere;
        }
        var at = Math3D.Transform(center, pose);
        var r = -radius * Math3D.MaxScale(pose);
        static float D(Vector4 plane, Vector3 at) => plane.X * at.X + plane.Y * at.Y + plane.Z * at.Z + plane.W;
        return D(_left, at) >= r && D(_right, at) >= r && D(_bottom, at) >= r && D(_top, at) >= r && D(_near, at) >= r && D(_far, at) >= r;
    }

    [ThreadStatic] static Dictionary<(Matrix4x4[] Pose, int Node), Vector4> _skinSpheres;

    /// <summary>Forgets the skinned spheres of the frame before: poses are new each frame.</summary>
    public static void NewFrame() => _skinSpheres?.Clear();

    /// <summary>
    /// The world sphere (xyz, radius w) around skinned node <paramref name="node"/>'s mesh in <paramref name="item"/>'s
    /// pose, made once a frame; w &lt; 0 = unknown (keep it). A skinned vertex is a weighted mean of its joints' moves of
    /// it, so it lies in the box around the mesh's sphere at rest moved by each joint of the skin. Same as DrawnUI for
    /// Rust's skinned_sphere.
    /// </summary>
    // ponytail: every joint of the skin for every primitive of the mesh; per-primitive joint sets if bounds prove too loose.
    static Vector4 SkinSphere(in RenderItem item, int node)
    {
        _skinSpheres ??= new();
        if (_skinSpheres.TryGetValue((item.Pose, node), out var known))
            return known;
        var scene = item.Scene;
        var n = scene.Nodes[node];
        var skin = scene.Skins[n.Skin];
        var sphere = new Vector4(0, 0, 0, -1);
        // Past every renderer's joints some stay at rest: where, no sphere says.
        if (n.Mesh >= 0 && skin.Joints.Length > 0 && skin.Joints.Length <= Programs3D.MaxJoints && skin.InverseBind.Length >= skin.Joints.Length)
        {
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in scene.Meshes[n.Mesh])
            {
                var (c0, r0) = p.Sphere;
                lo = Vector3.Min(lo, c0 - new Vector3(r0));
                hi = Vector3.Max(hi, c0 + new Vector3(r0));
            }
            var (c, r) = ((lo + hi) * 0.5f, (hi - lo).Length() * 0.5f);
            (lo, hi) = (new(float.MaxValue), new(float.MinValue));
            for (var j = 0; j < skin.Joints.Length; j++)
            {
                Math3D.Multiply(in skin.InverseBind[j], in item.Pose[skin.Joints[j]], out var m);
                var at = Math3D.Transform(c, m);
                var rj = r * MathF.Max(new Vector3(m.M11, m.M12, m.M13).Length(), MathF.Max(new Vector3(m.M21, m.M22, m.M23).Length(), new Vector3(m.M31, m.M32, m.M33).Length()));
                lo = Vector3.Min(lo, at - new Vector3(rj));
                hi = Vector3.Max(hi, at + new Vector3(rj));
            }
            if (lo.X <= hi.X)
                sphere = new Vector4((lo + hi) * 0.5f, (hi - lo).Length() * 0.5f);
        }
        _skinSpheres[(item.Pose, node)] = sphere;
        return sphere;
    }

    /// <summary>A point farther than <paramref name="margin"/> outside one of the planes.</summary>
    public bool Outside(Vector3 at, float margin)
    {
        static float D(Vector4 plane, Vector3 at) => plane.X * at.X + plane.Y * at.Y + plane.Z * at.Z + plane.W;
        return D(_left, at) < -margin || D(_right, at) < -margin || D(_bottom, at) < -margin || D(_top, at) < -margin || D(_near, at) < -margin || D(_far, at) < -margin;
    }

    /// <summary>Never culled: snow and rain, and objects whose slots move vertices (their bounds at rest do not hold).</summary>
    public static bool Kept(in RenderItem item, Slots slots)
    {
        if (item.Batch != null || item.Key == Particles3D.Key || slots?[Slot.Movement] != null)
            return true;
        if (item.Materials != null)
            foreach (var m in item.Materials)
                if (m.Shaders?[Slot.Movement] != null)
                    return true;
        return false;
    }
}
#endif

internal static class Math3D
{
    /// <summary>
    /// Where the light's highlight is seen from, for the shader: the eye as a point (w = 1) for a perspective camera,
    /// else the direction toward the viewer (w = 0, orthographic: SkiaScene3D). The same rule as DrawnUI for Rust.
    /// </summary>
    public static Vector4 Eye(in Matrix4x4 viewProj)
    {
        if (!Matrix4x4.Invert(viewProj, out var inverse))
            return new Vector4(0, 0, 1, 0);
        var e = Math3D.Transform(new Vector4(0, 0, 1, 0), inverse);
        if (MathF.Abs(e.W) > 1e-6f)
            return new Vector4(e.X / e.W, e.Y / e.W, e.Z / e.W, 1);
        var toward = new Vector3(-e.X, -e.Y, -e.Z);
        return new Vector4(toward.LengthSquared() > 0 ? Vector3.Normalize(toward) : Vector3.UnitZ, 0);
    }

    /// <summary>
    /// Equal as <see cref="float.Equals(float)"/> compares, field by field. Keys of per-surface dictionaries compare
    /// with these instead of the generated record equality: the WebAssembly interpreter allocated on every lookup
    /// through the generic comparers of their vector and matrix fields (about 7 KB per object per pass).
    /// </summary>
    public static bool Same(in Vector4 a, in Vector4 b) => a.X.Equals(b.X) && a.Y.Equals(b.Y) && a.Z.Equals(b.Z) && a.W.Equals(b.W);

    /// <inheritdoc cref="Same(in Vector4, in Vector4)"/>
    public static bool Same(in Matrix4x4 a, in Matrix4x4 b) =>
        a.M11.Equals(b.M11) && a.M12.Equals(b.M12) && a.M13.Equals(b.M13) && a.M14.Equals(b.M14)
        && a.M21.Equals(b.M21) && a.M22.Equals(b.M22) && a.M23.Equals(b.M23) && a.M24.Equals(b.M24)
        && a.M31.Equals(b.M31) && a.M32.Equals(b.M32) && a.M33.Equals(b.M33) && a.M34.Equals(b.M34)
        && a.M41.Equals(b.M41) && a.M42.Equals(b.M42) && a.M43.Equals(b.M43) && a.M44.Equals(b.M44);

    /// <summary>Mixes <paramref name="v"/> into hash <paramref name="h"/> (FNV-1a step).</summary>
    public static int Mix(int h, int v) => (h ^ v) * 16777619;

    // Written out in floats, as Multiply below: Vector3.Transform, TransformNormal, Lerp and the products of
    // matrices and quaternions call float.MultiplyAddEstimate, which the ReadyToRun compiler leaves to the
    // interpreter on iOS (.NET 11: "requires runtime JIT").
    // The browser has no vector hardware for them either. Use these in everything that runs per frame or per vertex.

    /// <summary>A point moved by <paramref name="m"/>, as <see cref="Vector3.Transform(Vector3, Matrix4x4)"/>.</summary>
    public static Vector3 Transform(Vector3 p, in Matrix4x4 m) =>
        new(p.X * m.M11 + p.Y * m.M21 + p.Z * m.M31 + m.M41,
            p.X * m.M12 + p.Y * m.M22 + p.Z * m.M32 + m.M42,
            p.X * m.M13 + p.Y * m.M23 + p.Z * m.M33 + m.M43);

    public static Vector2 Transform(Vector2 p, in Matrix3x2 m) =>
        new(p.X * m.M11 + p.Y * m.M21 + m.M31, p.X * m.M12 + p.Y * m.M22 + m.M32);

    /// <summary>A direction turned by <paramref name="m"/>.</summary>
    public static Vector3 TransformNormal(Vector3 v, in Matrix4x4 m) =>
        new(v.X * m.M11 + v.Y * m.M21 + v.Z * m.M31,
            v.X * m.M12 + v.Y * m.M22 + v.Z * m.M32,
            v.X * m.M13 + v.Y * m.M23 + v.Z * m.M33);

    /// <summary>A row vector times <paramref name="m"/>.</summary>
    public static Vector4 Transform(Vector4 v, in Matrix4x4 m) =>
        new(v.X * m.M11 + v.Y * m.M21 + v.Z * m.M31 + v.W * m.M41,
            v.X * m.M12 + v.Y * m.M22 + v.Z * m.M32 + v.W * m.M42,
            v.X * m.M13 + v.Y * m.M23 + v.Z * m.M33 + v.W * m.M43,
            v.X * m.M14 + v.Y * m.M24 + v.Z * m.M34 + v.W * m.M44);

    /// <inheritdoc cref="Multiply(in Matrix4x4, in Matrix4x4, out Matrix4x4)"/>
    public static Matrix4x4 Multiply(in Matrix4x4 a, in Matrix4x4 b)
    {
        Multiply(in a, in b, out var r);
        return r;
    }

    public static Vector3 Lerp(Vector3 a, Vector3 b, float t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);

    /// <summary><paramref name="a"/> times <paramref name="b"/>: the turn b, then the turn a.</summary>
    public static Quaternion Multiply(Quaternion a, Quaternion b) =>
        new(a.X * b.W + b.X * a.W + (a.Y * b.Z - a.Z * b.Y),
            a.Y * b.W + b.Y * a.W + (a.Z * b.X - a.X * b.Z),
            a.Z * b.W + b.Z * a.W + (a.X * b.Y - a.Y * b.X),
            a.W * b.W - (a.X * b.X + a.Y * b.Y + a.Z * b.Z));

    internal static float Length3(float x, float y, float z) =>
#if BROWSER
        MathF.Sqrt(x * x + y * y + z * z);
#else
        new Vector3(x, y, z).Length();
#endif

    internal static float MaxScale(in Matrix4x4 m) =>
        MathF.Max(Length3(m.M11, m.M12, m.M13), MathF.Max(Length3(m.M21, m.M22, m.M23), Length3(m.M31, m.M32, m.M33)));

    /// <summary>
    /// <paramref name="a"/> times <paramref name="b"/>, as <c>a * b</c>, written out in floats: the WebAssembly interpreter
    /// runs <see cref="Matrix4x4"/>'s operator about six times slower (its vector code has no hardware there), and the
    /// JIT and AOT make this as fast. Used for every node and joint of every object, every frame.
    /// <paramref name="r"/> must not be <paramref name="a"/> or <paramref name="b"/>.
    /// </summary>
    public static void Multiply(in Matrix4x4 a, in Matrix4x4 b, out Matrix4x4 r)
    {
        r.M11 = a.M11 * b.M11 + a.M12 * b.M21 + a.M13 * b.M31 + a.M14 * b.M41;
        r.M12 = a.M11 * b.M12 + a.M12 * b.M22 + a.M13 * b.M32 + a.M14 * b.M42;
        r.M13 = a.M11 * b.M13 + a.M12 * b.M23 + a.M13 * b.M33 + a.M14 * b.M43;
        r.M14 = a.M11 * b.M14 + a.M12 * b.M24 + a.M13 * b.M34 + a.M14 * b.M44;
        r.M21 = a.M21 * b.M11 + a.M22 * b.M21 + a.M23 * b.M31 + a.M24 * b.M41;
        r.M22 = a.M21 * b.M12 + a.M22 * b.M22 + a.M23 * b.M32 + a.M24 * b.M42;
        r.M23 = a.M21 * b.M13 + a.M22 * b.M23 + a.M23 * b.M33 + a.M24 * b.M43;
        r.M24 = a.M21 * b.M14 + a.M22 * b.M24 + a.M23 * b.M34 + a.M24 * b.M44;
        r.M31 = a.M31 * b.M11 + a.M32 * b.M21 + a.M33 * b.M31 + a.M34 * b.M41;
        r.M32 = a.M31 * b.M12 + a.M32 * b.M22 + a.M33 * b.M32 + a.M34 * b.M42;
        r.M33 = a.M31 * b.M13 + a.M32 * b.M23 + a.M33 * b.M33 + a.M34 * b.M43;
        r.M34 = a.M31 * b.M14 + a.M32 * b.M24 + a.M33 * b.M34 + a.M34 * b.M44;
        r.M41 = a.M41 * b.M11 + a.M42 * b.M21 + a.M43 * b.M31 + a.M44 * b.M41;
        r.M42 = a.M41 * b.M12 + a.M42 * b.M22 + a.M43 * b.M32 + a.M44 * b.M42;
        r.M43 = a.M41 * b.M13 + a.M42 * b.M23 + a.M43 * b.M33 + a.M44 * b.M43;
        r.M44 = a.M41 * b.M14 + a.M42 * b.M24 + a.M43 * b.M34 + a.M44 * b.M44;
    }

    /// <summary>A UI color (sRGB) as a glTF material color (linear).</summary>
    public static Vector4 Linear(Color c) =>
        new(MathF.Pow(c.Red, 2.2f), MathF.Pow(c.Green, 2.2f), MathF.Pow(c.Blue, 2.2f), c.Alpha);

    /// <summary>A color for the shader as given (sRGB).</summary>
    public static Vector4 Srgb(Color c) => new(c.Red, c.Green, c.Blue, c.Alpha);

    public static float Radians(float degrees) => degrees * (MathF.PI / 180f);

    /// <summary>
    /// The samples per pixel smooth edges take on a GPU offering <paramref name="max"/>: 4, or fewer when that is all
    /// it has; 0 when it has fewer than 2 (no smoothing: the plain path). Same as DrawnUI for Rust's msaa_samples.
    /// </summary>
    public static int MsaaSamples(int max) => max < 2 ? 0 : Math.Min(max, 4);

    /// <summary>
    /// How many of a slot's images get a texture unit on GL: as many as fit in <paramref name="childUnits"/> with the
    /// empty unit and, when a slot reads iMaterialImage, its unit. The others read the empty unit, said once in the log (<see cref="Add3dSettings.LogEnabled"/>).
    /// </summary>
    internal static uint ChildImages(int images, bool readsMaterial, uint childUnits)
    {
        var fit = childUnits - 1 - (readsMaterial ? 1u : 0u);
        if (images > fit && !_saidImages)
        {
            _saidImages = true;
            if (Add3dSettings.LogEnabled)
                Super.Log($"[SkiaModel3D] a shader slot reads {images} images; {fit} fit with OpenGL (iMaterialImage takes one), the others read nothing");
        }
        return Math.Min((uint)images, fit);
    }

    static bool _saidImages;

    /// <summary>
    /// The sample count a device with <paramref name="counts"/> (bit n set = it has n samples) takes for
    /// <paramref name="asked"/> (0, 2, 4): itself, else the other multisampled one, else 1. <paramref name="down"/> (the
    /// HDR cap lowered it): never more than asked (Mali has 1 and 4: 2 gives 1). DrawnUI for Rust's sample_choice.
    /// </summary>
    public static int SampleChoice(uint counts, int asked, bool down)
    {
        if (asked < 2)
            return 1;
        var (first, other) = asked == 2 ? (2, down ? 1 : 4) : (4, 2);
        return (counts & first) != 0 ? first : (counts & other) != 0 ? other : 1;
    }

    /// <summary>Rotations around x, y, z in degrees, as glam's EulerRot::XYZ (x * y * z).</summary>
    public static Quaternion Euler(float x, float y, float z) =>
        Quaternion.CreateFromAxisAngle(Vector3.UnitX, Radians(x))
        * Quaternion.CreateFromAxisAngle(Vector3.UnitY, Radians(y))
        * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, Radians(z));

    /// <summary>A right-handed perspective with OpenGL's -1..1 depth (System.Numerics' own maps to 0..1).</summary>
    public static Matrix4x4 PerspectiveGl(float fovY, float aspect, float near, float far)
    {
        var f = 1f / MathF.Tan(fovY * 0.5f);
        return new Matrix4x4(
            f / aspect, 0, 0, 0,
            0, f, 0, 0,
            0, 0, (far + near) / (near - far), -1,
            0, 0, 2 * far * near / (near - far), 0);
    }

    /// <summary>A right-handed orthographic projection with OpenGL's -1..1 depth.</summary>
    public static Matrix4x4 OrthographicGl(float left, float right, float bottom, float top, float near, float far)
    {
        return new Matrix4x4(
            2 / (right - left), 0, 0, 0,
            0, 2 / (top - bottom), 0, 0,
            0, 0, -2 / (far - near), 0,
            -(right + left) / (right - left), -(top + bottom) / (top - bottom), -(far + near) / (far - near), 1);
    }

    /// <summary>A point through a projective matrix, divided by w.</summary>
    public static Vector3 Project(in Matrix4x4 m, Vector3 p)
    {
        var v = Math3D.Transform(new Vector4(p, 1), m);
        return new Vector3(v.X, v.Y, v.Z) / v.W;
    }
}

/// <summary>
/// One object to draw: its scene, every node's world matrix (the object's place included), the nodes hidden and the
/// materials changed.
/// </summary>
internal struct RenderItem
{
    public MorphWeights3D[] Morph;
#if !WORLD3D_STANDALONE
    public InstancedMesh3D Batch;
#endif
    public Scene3D Scene;
    public Matrix4x4[] Pose;
    /// <summary>Its pose the frame before, for motion blur (null = it was not there: no blur).</summary>
    public Matrix4x4[] Before;
    public bool[] Hidden;
    public MaterialOverride[] Materials;
    /// <summary>World to the lights' space: field space for a layer's object, the model's own axes renamed for a model.</summary>
    public Matrix4x4 Field;
    /// <summary>iMouse of its slots (fragCoord units).</summary>
    public Vector4 Mouse;
    /// <summary>Who drew it, for a pick's answer (Picked.Item): a layer's object by its place among the layer's objects.</summary>
    public int Key;
    /// <summary>A blob shadow under it (<see cref="Blobs3D"/>) in place of drawing into the shadow maps.</summary>
    public bool Blob;
#if !WORLD3D_STANDALONE
    /// <summary>The object's own mark, the same one frame after frame (<see cref="Ready3D"/>).</summary>
    public Ready3D.Seen Seen;

    /// <summary>Not in this frame: its programs or its model are on their way, a pass must not ask for either.</summary>
    public readonly bool LeftOut => Seen is { Picture: 0 };
#endif
}

/// <summary>
/// Blob shadows: one triangle strip of every disc on the ground, in field space (x, y, then the disc's corner and darkness
/// packed as corner + darkness * 0.999), the ground's height in field space and field space to the world (as the shadow
/// floor's). Same as DrawnUI for Rust's <c>render::Blobs</c>.
/// </summary>
internal sealed class Blobs3D
{
    public readonly List<float> Strip = new();
    public float Z;
    public Matrix4x4 GroundToWorld;

    /// <summary>Corners in <see cref="Strip"/>.</summary>
    public int Corners => Strip.Count / 3;

    /// <summary>Adds a disc of <paramref name="radius"/> around field point (x, y), <paramref name="darkness"/> at its middle; discs join through two repeated vertices.</summary>
    public void Push(float x, float y, float radius, float darkness)
    {
        var dark = Math.Clamp(darkness, 0, 1) * 0.999f;
        var s = Strip;
        if (s.Count >= 3)
        {
            float lx = s[^3], ly = s[^2], lz = s[^1];
            s.Add(lx); s.Add(ly); s.Add(lz);
            s.Add(x - radius); s.Add(y - radius); s.Add(dark);
        }
        for (var c = 0; c < 4; c++)
        {
            s.Add(x + (c % 2 == 1 ? radius : -radius));
            s.Add(y + (c >= 2 ? radius : -radius));
            s.Add(c + dark);
        }
    }
}

/// <summary>
/// The SkSL slots of a control (each material may set its own over them) and what they read: the virtual size
/// (fragCoord = uv * size, iResolution = size), iTime in seconds, the app's uniforms and the images given for
/// <c>uniform shader</c> children.
/// </summary>
internal sealed class ShaderInputs
{
    public Slots Slots = Slots.Empty;
    public Vector2 Size = new(512, 512);
    public float Time;
    public readonly List<(string Name, float[] Values)> Uniforms = new();
    public readonly List<(string Name, Texture3D Image)> Images = new();
    /// <summary>The app's lights as set, for the shadows they cast; empty = the look's own light.</summary>
    public IReadOnlyList<Light> Lights = Array.Empty<Light>();

    public void SetUniform(string name, float[] values)
    {
        for (var i = 0; i < Uniforms.Count; i++)
            if (Uniforms[i].Name == name)
            {
                Uniforms[i] = (name, values);
                return;
            }
        Uniforms.Add((name, values));
    }

    public void SetImage(string name, Texture3D image)
    {
        Images.RemoveAll(i => i.Name == name);
        if (image != null)
            Images.Add((name, image));
    }

    /// <summary>The app's lights; none = the look's own light again.</summary>
    public void SetLights(IReadOnlyList<Light> lights)
    {
        Lights = lights?.ToArray() ?? Array.Empty<Light>();
        Slots = Slots.WithLit(Lights.Count > 0);
        foreach (var (name, values) in DrawnUi.Draw.Lights.Uniforms(Lights))
            SetUniform(name, values);
    }

    /// <summary>A slot reads <paramref name="name"/> (iTime: the surface moves with time).</summary>
    public bool Reads(string name, MaterialOverride[] materials)
    {
        if (Slots.Reads(name))
            return true;
        if (materials != null)
            foreach (var m in materials)
                if (m.Shaders != null && m.Shaders.Reads(name))
                    return true;
        return false;
    }
}

/// <summary>A light casting shadows.</summary>
internal struct Caster
{
    /// <summary>Its index among the app's lights as the light library counts them (Sky not counted); -1 = the look's own key light.</summary>
    public int Light;
    /// <summary>Field space to its depth map's clip space.</summary>
    public Matrix4x4 ViewProj;
    /// <summary>How far a point moves along its normal before the test, field units: about a texel and a half of the map there.</summary>
    public float Bias;
}

/// <summary>
/// A control's shadows: the lights casting them, how soft their edges are, and the floor under the objects that shows
/// only their shadows. Everything in field space (the lights' space). Same as DrawnUI for Rust's <c>render::Shadows</c>.
/// </summary>
internal sealed class Shadows3D
{
    /// <summary>Lights casting shadows at most, per control: the first sun and the first spot.</summary>
    public const int MaxCasters = 2;

    /// <summary>The look's own key light, toward it, in world space.</summary>
    public static readonly Vector3 OwnLight = Vector3.Normalize(new Vector3(0.4f, 0.8f, 0.6f));

    public Caster[] Casters;
    /// <summary>The side of each depth map, texels: about 1.5 per pixel of the control, 512 to 2048.</summary>
    public int Map;
    /// <summary>Edge softness: the depth map read at 4 x 4 points this many texels apart.</summary>
    public float Soft;
    /// <summary>Compared taps per side built into the programs that read these maps (1 to 4); 0 = the renderer's default.</summary>
    public int Grid;
    /// <summary>The floor's darkness under a full shadow (0 = no floor), its corners in field space, field space to world.</summary>
    public float Ground;
    public Vector3[] GroundQuad;
    public Matrix4x4 GroundToWorld;

    /// <summary>
    /// The shadows of objects within <paramref name="lo"/>..<paramref name="hi"/> (field space) lit by
    /// <paramref name="lights"/> (field space; empty = the look's own key light, <paramref name="ownLight"/> toward
    /// it): a shadow map for the first directional light and the first spot. <paramref name="soft"/> 0 (hard) to 1;
    /// <paramref name="ground"/> the floor's darkness, 0 = none. <paramref name="reach"/> &gt; 0: how far from the camera
    /// (<paramref name="viewProj"/>) the sun's shadows go (<c>ShadowReach</c>); 0 = the sun's map covers the whole model.
    /// </summary>
    public static Shadows3D Of(IReadOnlyList<Light> lights, Vector3 ownLight, Vector3 lo, Vector3 hi, float soft, float ground, in Matrix4x4 groundToWorld, int width, int height, float reach = 0, in Matrix4x4 viewProj = default)
    {
        var center = (lo + hi) * 0.5f;
        var radius = MathF.Max((hi - lo).Length() * 0.5f, 1e-4f);
        // With a reach the sun's map covers what the camera sees up to it, when that is less than the model.
        (Vector3 At, float R)? near = null;
        if (reach > 0 && Matrix4x4.Invert(groundToWorld, out var field) && ReachSphere(viewProj, reach, field) is { } s && s.R < radius)
            near = s;
        // A reach's map covers far less than the model: 1024 is already sharper, and a quarter of the fill.
        var map = Math.Clamp((int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(1, Math.Max(width, height) * 3 / 2)), 512, near != null ? 1024 : 2048);
        float Bias(float extent) => extent / map * 1.5f;
        static Vector3 Up(Vector3 d) => MathF.Abs(d.Z) < 0.95f ? Vector3.UnitZ : Vector3.UnitY;
        static Vector3 Unit(Vector3 v, Vector3 or) => v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : or;
        Caster Sun(Vector3 toLight, int light)
        {
            var l = Unit(toLight, Vector3.UnitZ);
            var (at, r) = near ?? (center, radius);
            if (near != null)
            {
                // On whole texels of the map across the light: the shadows' edges hold still while the camera moves.
                var turn = Matrix4x4.CreateLookAt(Vector3.Zero, -l, Up(l));
                Matrix4x4.Invert(turn, out var back);
                var texel = 2 * r / map;
                var c = Math3D.Transform(at, turn);
                at = Math3D.Transform(new Vector3(MathF.Round(c.X / texel) * texel, MathF.Round(c.Y / texel) * texel, c.Z), back);
            }
            // Back far enough toward the light to keep every caster of the model in the map.
            var distance = MathF.Max(r * 3, Vector3.Dot(center - at, l) + radius + r * 0.5f);
            var view = Matrix4x4.CreateLookAt(at + l * distance, at, Up(l));
            // Deep enough to reach the floor where long shadows fall.
            return new Caster { Light = light, ViewProj = view * Math3D.OrthographicGl(-r, r, -r, r, r * 0.5f, distance + r * 11), Bias = Bias(2 * r) };
        }
        Caster Spot(Vector3 position, Vector3 direction, float range, float outer, int light)
        {
            var d = Unit(direction, -Vector3.UnitZ);
            var distance = (center - position).Length();
            var far = range > 0 ? range : distance + radius * 8;
            // Most of a map's depth steps lie close to its near end: as far out as is safe, they fall on the model. Not up
            // to the model itself: these are its bounds at rest, animated and moved parts reach out of them.
            var gap = Vector3.Dot(center - position, d) - radius;
            var near = Math.Clamp(MathF.Max(radius * 0.01f, gap * 0.25f), far * 0.002f, far * 0.1f);
            var fov = Math3D.Radians(Math.Clamp(outer * 2 + 4, 10, 160));
            var view = Matrix4x4.CreateLookAt(position, position + d, Up(d));
            return new Caster { Light = light, ViewProj = view * Math3D.PerspectiveGl(fov, 1, near, far), Bias = Bias(2 * MathF.Max(distance, radius) * MathF.Tan(fov * 0.5f)) };
        }
        var casters = new List<Caster>();
        bool haveSun = false, haveSpot = false;
        var index = 0;
        foreach (var light in lights)
        {
            if (index == DrawnUi.Draw.Lights.Max)
                break;
            if (light.Kind == LightKind.Sky)
                continue;
            if (light.Kind == LightKind.Directional && !haveSun)
            {
                haveSun = true;
                casters.Add(Sun(-light.Direction, index));
            }
            else if (light.Kind == LightKind.Spot && !haveSpot)
            {
                haveSpot = true;
                casters.Add(Spot(light.Position, light.Direction, light.Range, light.Outer, index));
            }
            index++;
        }
        if (lights.Count == 0)
            casters.Add(Sun(ownLight, -1));
        float x = center.X, y = center.Y, z = lo.Z, r = radius * 6;
        return new Shadows3D
        {
            Casters = casters.ToArray(),
            Map = map,
            // Reads up to 3 texels apart stay smooth (each is itself a 2 x 2 comparison); farther, steps show.
            Soft = 0.5f + 2.5f * Math.Clamp(soft, 0, 1),
            Ground = ground,
            GroundQuad = new[] { new Vector3(x - r, y - r, z), new Vector3(x + r, y - r, z), new Vector3(x + r, y + r, z), new Vector3(x - r, y + r, z) },
            GroundToWorld = groundToWorld,
        };
    }

    /// <summary>
    /// The sphere (field space, <paramref name="field"/> from the camera's world) around what
    /// <paramref name="viewProj"/> sees up to <paramref name="reach"/> from its camera; null for a camera without a place.
    /// </summary>
    static (Vector3 At, float R)? ReachSphere(in Matrix4x4 viewProj, float reach, in Matrix4x4 field)
    {
        var e = Math3D.Eye(viewProj);
        if (e.W == 0 || reach <= 0 || !Matrix4x4.Invert(viewProj, out var inverse))
            return null;
        var eye = new Vector3(e.X, e.Y, e.Z);
        Vector3 At(float x, float y, float z)
        {
            var p = Math3D.Transform(new Vector4(x, y, z, 1), inverse);
            return new Vector3(p.X, p.Y, p.Z) / p.W;
        }
        var ahead = At(0, 0, 1) - eye;
        ahead = ahead.LengthSquared() > 0 ? Vector3.Normalize(ahead) : Vector3.Zero;
        float Depth(Vector3 p) => Vector3.Dot(p - eye, ahead);
        var end = MathF.Min(reach, Depth(At(0, 0, 1)));
        var center = Math3D.Transform(eye + ahead * end * 0.5f, field);
        var radius = 0f;
        foreach (var (x, y) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) })
        {
            Vector3 n = At(x, y, -1), f = At(x, y, 1);
            var t = Math.Clamp((end - Depth(n)) / MathF.Max(Depth(f) - Depth(n), 1e-6f), 0, 1);
            radius = MathF.Max(radius, Vector3.Distance(Math3D.Transform(n, field), center));
            radius = MathF.Max(radius, Vector3.Distance(Math3D.Transform(Math3D.Lerp(n, f, t), field), center));
        }
        return (center, radius);
    }

    /// <summary>
    /// The box around lo..hi moved by <paramref name="m"/>: the middle moved, the half sizes through the matrix's
    /// absolute values (the exact box of the moved corners for a matrix without projection), in floats: per object
    /// per frame, and the interpreter's vector calls are slow.
    /// </summary>
    public static (Vector3 Lo, Vector3 Hi) Moved(in Matrix4x4 m, Vector3 lo, Vector3 hi)
    {
        float cx = (lo.X + hi.X) * 0.5f, cy = (lo.Y + hi.Y) * 0.5f, cz = (lo.Z + hi.Z) * 0.5f;
        float ex = (hi.X - lo.X) * 0.5f, ey = (hi.Y - lo.Y) * 0.5f, ez = (hi.Z - lo.Z) * 0.5f;
        var x = cx * m.M11 + cy * m.M21 + cz * m.M31 + m.M41;
        var y = cx * m.M12 + cy * m.M22 + cz * m.M32 + m.M42;
        var z = cx * m.M13 + cy * m.M23 + cz * m.M33 + m.M43;
        var sx = ex * MathF.Abs(m.M11) + ey * MathF.Abs(m.M21) + ez * MathF.Abs(m.M31);
        var sy = ex * MathF.Abs(m.M12) + ey * MathF.Abs(m.M22) + ez * MathF.Abs(m.M32);
        var sz = ex * MathF.Abs(m.M13) + ey * MathF.Abs(m.M23) + ez * MathF.Abs(m.M33);
        return (new Vector3(x - sx, y - sy, z - sz), new Vector3(x + sx, y + sy, z + sz));
    }
}

/// <summary>A control's shadows as set: on, the floor's darkness (0 = no floor), 0 = hard edges .. 1 = very soft, how far from the camera the sun's shadows go (0 = the whole model).</summary>
internal struct ShadowSettings
{
    public bool On;
    public float Ground;
    public float Soft;
    public float Reach;
    /// <summary>Shadow-map samples per pixel the control asks for (1, 4, 9, 16); null follows Add3dSettings.ShadowSamples.</summary>
    public int? Samples;

    public static ShadowSettings Default => new() { Ground = 0.35f, Soft = 0.5f };
}

/// <summary>How a control draws its objects: the look, and an outline around every shape.</summary>
internal struct RenderStyle
{
    public bool DisableAutoInstance;
    public Look Look;
    /// <summary>Outline width in pixels (0 = none).</summary>
    public float Outline;
    /// <summary>Outline color, sRGB, premultiplied by the shader.</summary>
    public Vector4 OutlineColor;
    /// <summary>Only this object (item Key) is outlined, and only its node Node (-1 = every node); null = every shape.</summary>
    public (int Object, int Node)? OutlineTarget;
    public readonly bool Outlines(int key, int node) => OutlineTarget is not { } t || t.Object == key && (t.Node < 0 || t.Node == node);
    /// <summary>Samples per pixel asked for (smooth edges); 1 or 0 = none. The renderer uses at most what the GPU offers.</summary>
    public int Samples;
    /// <summary>Tone mapping and exposure (1 = as lit).</summary>
    public ToneMapping Tone;
    public float Exposure;
    /// <summary>Distance fog.</summary>
    public Fog Fog;
    /// <summary>A glow around the bright parts; null = none.</summary>
    public Bloom? Bloom;
    /// <summary>Motion blur; null = none.</summary>
    public MotionBlur? MotionBlur;
    /// <summary>Ambient occlusion; null = none. <see cref="AoRadius"/>: its radius in world units.</summary>
    public AmbientOcclusion? AmbientOcclusion;
    public float AoRadius;
    /// <summary>Light shafts; null = none. <see cref="LightsToWorld"/>: the lights' space back to world, for directions.</summary>
    public LightShafts? LightShafts;
    public PostChain3D PostChain;
    public DepthOfField? DepthOfField;
    public Matrix4x4 LightsToWorld;
    /// <summary>The mirror floor; null = none.</summary>
    public Mirror? Mirror;
    /// <summary>The camera of the frame before (null = no frame before: no blur this frame).</summary>
    public Matrix4x4? Before;
    /// <summary>Light and reflections from a panorama, with <see cref="Env"/> its data once read (null = the lights' sky).</summary>
    public Environment3D? Environment;
    public EnvData Env;
    /// <summary>Set by the renderer while it draws for <see cref="Bloom"/>: surfaces write linear light, the last pass tone maps.</summary>
    public bool Hdr;
    /// <summary>Set by the renderer while it draws a velocity image (motion blur) with the scene.</summary>
    public bool Velocity;
    /// <summary>
    /// Set by the renderer: what opaque surfaces write into the scene's second target (<c>u_velocity</c>), 1 the velocity,
    /// <see cref="DepthOut"/> the depth (ambient occlusion, light shafts), 3 both, 0 nothing.
    /// </summary>
    public int SecondOut;

    /// <summary>
    /// <c>u_velocity</c> for the depth: 1 - z (0 = nothing drawn) as two half floats, the value cut to 8 bits and the rest
    /// relative to it: about 19 bits, kept whole when a multisampled edge averages two neighbours.
    /// </summary>
    public const int DepthOut = 2;

    public static int Second(bool motion, bool ao) => (motion ? 1 : 0) | (ao ? DepthOut : 0);

    /// <summary>Drawn in a half-float frame with passes after it (bloom, motion blur, ambient occlusion, light shafts).</summary>
    public readonly bool WantsPost => Bloom != null || MotionBlur != null || AmbientOcclusion != null || LightShafts != null;

    /// <summary>The scene's depth is drawn into the second target: ambient occlusion and light shafts read it.</summary>
    public readonly bool WantsDepth => AmbientOcclusion != null || LightShafts != null;
    /// <summary>The SkSL slots of the surfaces and their inputs; null = plain surfaces.</summary>
    public ShaderInputs Shaders;
    /// <summary>Shadows cast by the lights, with the floor that shows them; null = none.</summary>
    public Shadows3D Shadows;
    /// <summary>Soft dark discs on the ground under objects that cast no map shadow (<see cref="ShadowQuality3D.Blob"/>); null = none.</summary>
    public Blobs3D Blobs;
    /// <summary>
    /// A point to pick on the GPU after the frame: what a movement slot moved is where the GPU drew it, not where the
    /// CPU ray finds it. Answered in <see cref="Renderer3D.Picks"/>.
    /// </summary>
    public PickRequest? Pick;
}

/// <summary>Motion blur: a control's camera and node poses of the frame before.</summary>
internal sealed class Before3D
{
    public Matrix4x4 ViewProj;
    /// <summary>null = no frame before.</summary>
    public Matrix4x4[] Pose;

    /// <summary>After a frame: keeps its camera and poses (forgets them without blur); true when they moved since the frame before.</summary>
    public bool Keep(bool blur, in Matrix4x4 viewProj, Matrix4x4[] pose)
    {
        if (!blur || pose == null)
        {
            Pose = null;
            return false;
        }
        var moved = Pose != null && (ViewProj != viewProj || !Pose.AsSpan().SequenceEqual(pose));
        if (Pose == null || Pose.Length != pose.Length)
            Pose = new Matrix4x4[pose.Length];
        pose.CopyTo(Pose, 0);
        ViewProj = viewProj;
        return moved;
    }
}

/// <summary>A 3D control whose canvas has no view to draw on yet: said once in the log (<see cref="Add3dSettings.LogEnabled"/>), then tried again.</summary>
internal sealed class MissingView3D
{
    const int RetryMs = 100;
    bool _said;
    volatile bool _waiting;

    /// <summary>The control painted while its canvas had no platform view (or no GPU device yet): another frame, soon but not
    /// at the display's rate, in case the view never comes.</summary>
    public void AskAgain(DrawnUi.Draw.SkiaControl control)
    {
        if (!_said)
        {
            _said = true;
            if (Add3dSettings.LogEnabled)
                DrawnUi.Draw.Super.Log($"[{control.GetType().Name}] the canvas has no platform view yet: 3D frame skipped, asking for another one");
        }

        if (_waiting)
            return;

        _waiting = true;
        System.Threading.Tasks.Task.Delay(RetryMs).ContinueWith(_ =>
        {
            _waiting = false;
            control.Update();
        });
    }
}

/// <summary>A control's frame: the texture it draws into with its depth buffer, and the image Skia shows of it.</summary>
internal sealed class RenderTarget
{
    /// <summary>The GPU context its objects belong to; another one means they are gone.</summary>
    public object Context;
    public uint Frame, Color, Depth;
    /// <summary>GL, smooth edges on: the multisampled frame drawn into, resolved into Frame's texture; 0 when off.</summary>
    public uint MsaaFrame, MsaaColor;
    /// <summary>GL, smooth edges and a second target on: the multisampled velocity / depth, resolved into the post frame's; 0 when off.</summary>
    public uint MsaaVelocity;
    /// <summary>GL: the format of the second target it was made with (velocity, depth), 0 = none.</summary>
    public uint Second;
    /// <summary>Samples per pixel the frame was made with (1 = none), and the count asked for it.</summary>
    public int Samples = 1, SamplesAsked = 1;
    /// <summary>GL: made for bloom (a half-float scene, then the passes after it, in <see cref="Post"/>).</summary>
    public bool Hdr;
    public object Post;
    public object Behind;
    public bool BehindHdr;
    /// <summary>The objects of a renderer other than GL (Vulkan, Metal), null on GL.</summary>
    public object Native;
    public int Width, Height;
    public SkiaSharp.SKImage Image;
    /// <summary>The last frame was skipped, the canvas had no platform view (or no GPU device yet): the control asks for another one.</summary>
    public bool NoView;
    public readonly MissingView3D Missing = new();
#if !WORLD3D_STANDALONE
    /// <summary>Programs still being built: what this control leaves out meanwhile.</summary>
    public readonly Ready3D Ready = new();
#endif
    /// <summary>The control's type, for log lines.</summary>
    public readonly string Owner;

    public RenderTarget(string owner = null)
    {
        Owner = owner;
    }

    /// <summary>GL, with shadows: per casting light, a frame and its depth texture, their side, and what they show (null = to draw).</summary>
    public uint[] ShadowFrames, ShadowDepths;
    public int ShadowMapSize;
    public long? ShadowKey;
    /// <summary>GL: a pick read back without waiting (Renderer3D.PickPending), and the pixel buffer it reads into.</summary>
    public object PickPending;
    public uint PickBuffer;
}

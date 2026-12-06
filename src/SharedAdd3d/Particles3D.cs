#nullable disable
using System.Numerics;
using DrawnUi.Draw;

namespace DrawnUi.Add3d;

/// <summary>Outside <see cref="Particles3D"/>, where its <c>Color</c> method hides the type.</summary>
static file class ParticleColors
{
    /// <summary>Pale blue grey.</summary>
    public static readonly Color Rain = Color.FromRgb(190, 205, 225);
}

/// <summary>What falls (<see cref="Particles3D"/>).</summary>
public enum ParticleKind
{
    /// <summary>Flakes drifting down, swaying.</summary>
    Snow,
    /// <summary>Thin streaks falling fast, leaning with the wind.</summary>
    Rain,
    /// <summary>Strips of colored paper fluttering down, flipping and spinning.</summary>
    Confetti,
}

/// <summary>
/// Snow, rain or confetti over a 3D control (<c>Particles</c> on <see cref="SkiaModel3D"/> and <see cref="SkiaScene3D"/>): how many,
/// where, how fast, the wind. Placed every frame on the GPU from time alone, one quad each that faces the camera (a
/// flake) or lies along its fall (a drop); nothing per particle on the CPU.
/// <code>
/// new SkiaModel3D { Source = "city.glb", Particles = Particles3D.Snow(4000).Wind(20, 0) }
/// </code>
/// Units are the scene's own (a model's units; a layer's points: x across, y the height over the ground, z down the
/// field). By default the particles fill the box around the scene, raised a quarter of its height, and their size and
/// speed follow that box: give <see cref="Area"/>, <see cref="Size"/> and <see cref="Speed"/> to set them. Same as
/// DrawnUI for Rust's <c>Particles3D</c>.
/// </summary>
public sealed record Particles3D
{
    Particles3D(ParticleKind kind, int count, Color color, float opacity)
    {
        Kind = kind;
        Count = Math.Max(0, count);
        _color = color;
        _opacity = opacity;
    }

    /// <summary><paramref name="count"/> snowflakes, white.</summary>
    public static Particles3D Snow(int count) => new(ParticleKind.Snow, count, Colors.White, 0.95f);

    /// <summary><paramref name="count"/> raindrops, pale blue grey streaks.</summary>
    public static Particles3D Rain(int count) => new(ParticleKind.Rain, count, ParticleColors.Rain, 0.45f);

    /// <summary><paramref name="count"/> strips of paper in bright colors (pink, yellow, green, blue, violet).</summary>
    public static Particles3D Confetti(int count) => new(ParticleKind.Confetti, count, Colors.White, 1);

    public ParticleKind Kind { get; }

    public int Count { get; }

    (Vector3 Min, Vector3 Max)? _area;
    float? _speed, _size;
    Vector2 _wind;
    Color _color;
    float _opacity;

    /// <summary>The box they fall through, lowest corner and highest; they come in at the top and wrap around its sides.</summary>
    public Particles3D Area(Vector3 min, Vector3 max) => this with { _area = (min, max) };

    /// <summary>How fast they fall, units per second (each particle a little faster or slower).</summary>
    public Particles3D Speed(float unitsPerSecond) => this with { _speed = MathF.Max(0, unitsPerSecond) };

    /// <summary>The wind along x and z, units per second: snow drifts with it, rain leans into it.</summary>
    public Particles3D Wind(float x, float z) => this with { _wind = new Vector2(x, z) };

    /// <summary>A flake's width or a drop's length, in units.</summary>
    public Particles3D Size(float units) => this with { _size = MathF.Max(0, units) };

    public Particles3D Color(Color color) => this with { _color = color };

    /// <summary>0 to 1.</summary>
    public Particles3D Opacity(float opacity) => this with { _opacity = Math.Clamp(opacity, 0, 1) };

    /// <summary>The key of the particles among a control's render items: never picked, never shadowing.</summary>
    internal const int Key = int.MaxValue;

    /// <summary>The box they fall through, given or made from the scene's.</summary>
    (Vector3 Lo, Vector3 Hi) AreaIn(Vector3 lo, Vector3 hi)
    {
        if (_area is { } a)
            return (a.Min, a.Max);
        var size = hi - lo;
        var height = MathF.Max(MathF.Max(size.Y, MathF.Max(size.X, size.Z) * 0.5f), 1e-3f);
        return (lo, new Vector3(hi.X, lo.Y + height * 1.25f, hi.Z));
    }

    /// <summary>The slot that places a particle: from its id (its texture coordinate), time and the box.</summary>
    const string Move = """
        uniform float iTime;
        uniform float2 iResolution;
        uniform float3 iParticleLow;
        uniform float3 iParticleBox;
        uniform float4 iParticleMotion;
        uniform float3 iParticleVary;
        uniform float3 iParticleRight;
        uniform float3 iParticleUp;
        uniform float2 iParticleLook;
        float hash(float2 p) { return fract(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }
        half4 main(float2 fragCoord) {
            float2 cell = fragCoord / iResolution * iParticleVary.z;
            float2 id = (floor(cell) + 0.5) / iParticleVary.z;
            // the corner, -1 to 1 across the particle (v down)
            float2 p = (fract(cell) - 0.5) / 0.45;
            float h = hash(id);
            float k = hash(id.yx + 0.31);
            if (iParticleLook.y > 1.5) {
                // confetti: the strip flips about its length and spins in view
                float flip = iTime * (3.0 + 5.0 * hash(id + 0.71)) + h * 6.2832;
                float spin = iTime * (0.6 + 1.6 * k) * (k > 0.5 ? 1.0 : -1.0) + k * 6.2832;
                p.y *= cos(flip);
                p = float2(p.x * cos(spin) - p.y * sin(spin), p.x * sin(spin) + p.y * cos(spin));
            }
            float t = iTime * (iParticleVary.x + iParticleVary.y * k);
            float fall = fract(h + t * iParticleMotion.x / iParticleBox.y);
            float sx = t * iParticleMotion.y + iParticleMotion.w * sin(t * 1.7 + h * 6.2832);
            float sz = t * iParticleMotion.z + iParticleMotion.w * cos(t * 1.3 + k * 6.2832);
            float3 at = iParticleLow + float3(fract(hash(id + 0.17) + sx / iParticleBox.x) * iParticleBox.x, (1.0 - fall) * iParticleBox.y,
                fract(hash(id + 0.53) + sz / iParticleBox.z) * iParticleBox.z);
            // the corner, spread across the camera's view (a flake) or along the fall (a drop)
            return half4(at + iParticleRight * p.x - iParticleUp * p.y, 0.0);
        }
        """;

    /// <summary>
    /// The slot that shapes a particle (a soft round flake, a streak thinning at its ends) and fades it in at the top,
    /// out at the bottom and where it wraps around a side.
    /// </summary>
    const string Fade = """
        uniform float iTime;
        uniform float2 iResolution;
        uniform float3 iParticleBox;
        uniform float4 iParticleMotion;
        uniform float3 iParticleVary;
        uniform float2 iParticleLook;
        float hash(float2 p) { return fract(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }
        half4 main(float2 fragCoord) {
            float2 cell = fragCoord / iResolution * iParticleVary.z;
            float2 id = (floor(cell) + 0.5) / iParticleVary.z;
            // the place on the particle, -1 to 1 across it
            float2 p = (fract(cell) - 0.5) / 0.45;
            float h = hash(id);
            float k = hash(id.yx + 0.31);
            float t = iTime * (iParticleVary.x + iParticleVary.y * k);
            float fall = fract(h + t * iParticleMotion.x / iParticleBox.y);
            float sx = t * iParticleMotion.y + iParticleMotion.w * sin(t * 1.7 + h * 6.2832);
            float sz = t * iParticleMotion.z + iParticleMotion.w * cos(t * 1.3 + k * 6.2832);
            float ex = fract(hash(id + 0.17) + sx / iParticleBox.x);
            float ez = fract(hash(id + 0.53) + sz / iParticleBox.z);
            float edge = min(min(ex, 1.0 - ex), min(ez, 1.0 - ez));
            // a flake: round, soft at its rim; a streak: soft across, thinning toward both ends;
            // confetti: a strip with crisp edges
            float shape = iParticleLook.y > 1.5 ? 1.0 - smoothstep(0.85, 1.0, max(abs(p.x), abs(p.y)))
                : iParticleLook.y > 0.5 ? (1.0 - smoothstep(0.2, 1.0, abs(p.x))) * (1.0 - smoothstep(0.3, 1.0, abs(p.y)))
                : 1.0 - smoothstep(0.35, 1.0, length(p));
            float a = iParticleLook.x * shape * smoothstep(0.0, 0.05, fall) * (1.0 - smoothstep(0.9, 1.0, fall)) * smoothstep(0.0, 0.03, edge);
            return half4(a);
        }
        """;

    /// <summary>The slot that colors confetti: one of five bright colors per strip, darker while it turns its edge to the viewer.</summary>
    const string Tint = """
        uniform float iTime;
        uniform float2 iResolution;
        uniform float3 iParticleVary;
        float hash(float2 p) { return fract(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }
        half4 main(float2 fragCoord) {
            float2 id = (floor(fragCoord / iResolution * iParticleVary.z) + 0.5) / iParticleVary.z;
            float h = hash(id);
            float flip = iTime * (3.0 + 5.0 * hash(id + 0.71)) + h * 6.2832;
            float n = floor(hash(id + 0.91) * 5.0);
            half3 c = n < 1.0 ? half3(1.0, 0.39, 0.52) : n < 2.0 ? half3(1.0, 0.77, 0.24) : n < 3.0 ? half3(0.30, 0.79, 0.55)
                : n < 4.0 ? half3(0.36, 0.55, 1.0) : half3(0.70, 0.40, 1.0);
            return half4(c * (0.55 + 0.45 * abs(cos(flip))), 1.0);
        }
        """;

    /// <summary>
    /// The material of the particles: the movement and fade slots alone (a control's own slots never paint them), and
    /// confetti's colors; shared by every control.
    /// </summary>
    static readonly MaterialOverride[] Falling =
    {
        new() { Shaders = new Slots { Alone = true }.Set(Slot.Movement, Move).Set(Slot.Alpha, Fade) },
    };
    static readonly MaterialOverride[] Paper =
    {
        new() { Shaders = new Slots { Alone = true }.Set(Slot.Movement, Move).Set(Slot.Alpha, Fade).Set(Slot.Color, Tint) },
    };

    /// <summary>The material of these particles (<see cref="Falling"/>, <see cref="Paper"/>).</summary>
    internal MaterialOverride[] Materials => Kind == ParticleKind.Confetti ? Paper : Falling;

    /// <summary>Ready to draw over a scene whose box is lo..hi; <paramref name="old"/> is kept when its mesh still fits.</summary>
    internal Built Build(Vector3 lo, Vector3 hi, Built old)
    {
        var (a, b) = AreaIn(lo, hi);
        var span = Vector3.Max(b - a, new Vector3(1e-3f));
        var (size, speed) = Kind switch
        {
            ParticleKind.Snow => (_size ?? MathF.Max(span.X, span.Z) / 160, _speed ?? span.Y / 9),
            ParticleKind.Rain => (_size ?? span.Y / 14, _speed ?? span.Y / 0.8f),
            _ => (_size ?? MathF.Max(span.X, span.Z) / 60, _speed ?? span.Y / 6),
        };
        var built = old != null && old.Count == Count && old.Color == _color && old.Kind == Kind ? old : new Built(Count, _color, Kind);
        built.Set("iParticleLow", a.X, a.Y, a.Z);
        built.Set("iParticleBox", span.X, span.Y, span.Z);
        var (vary, sway) = Kind switch
        {
            ParticleKind.Snow => (new Vector2(0.6f, 0.8f), size * 4),
            ParticleKind.Rain => (new Vector2(0.9f, 0.2f), 0f),
            _ => (new Vector2(0.7f, 0.6f), size * 3),
        };
        built.Set("iParticleMotion", speed, _wind.X, _wind.Y, sway);
        built.Set("iParticleVary", vary.X, vary.Y, Mesh3D.ParticleGrid(Count));
        built.Set("iParticleLook", _opacity, (float)Kind);
        built.Half = Kind switch
        {
            ParticleKind.Snow => new Vector2(size * 0.5f),
            ParticleKind.Rain => new Vector2(size * 0.04f, size * 0.5f),
            _ => new Vector2(size * 0.5f, size * 0.22f),
        };
        built.Fall = Kind == ParticleKind.Rain ? Vector3.Normalize(new Vector3(_wind.X, -MathF.Max(speed, 1e-4f), _wind.Y)) : null;
        return built;
    }

    /// <summary>
    /// The particles made ready for a control: their scene (rebuilt when count or color change), its pose, and the
    /// slots' inputs, applied to the control's own (<see cref="Apply"/>) every frame.
    /// </summary>
    internal sealed class Built
    {
        public readonly int Count;
        public readonly Color Color;
        public readonly ParticleKind Kind;
        public readonly Scene3D Scene;
        public readonly Matrix4x4[] Pose;
        public readonly bool[] Hidden;
        /// <summary>Half the width and height, the fall in mesh units (rain; null = snow), see <see cref="Face"/>.</summary>
        public Vector2 Half;
        public Vector3? Fall;
        readonly int _node;
        readonly List<(string Name, float[] Values)> _uniforms = new();

        public Built(int count, Color color, ParticleKind kind)
        {
            Count = count;
            Color = color;
            Kind = kind;
            Scene = new Model3D().Part("particles", Mesh3D.Particles(count), color).ToScene();
            Pose = new Matrix4x4[Scene.Nodes.Length];
            Array.Fill(Pose, Matrix4x4.Identity);
            Hidden = new bool[Scene.Nodes.Length];
            _node = Math.Max(0, Array.FindIndex(Scene.Nodes, n => n.Mesh >= 0));
        }

        /// <summary>A uniform's values, kept in one array per name (no allocation once made).</summary>
        public void Set(string name, float x, float y, float z = float.NaN, float w = float.NaN)
        {
            var n = float.IsNaN(z) ? 2 : float.IsNaN(w) ? 3 : 4;
            var i = _uniforms.FindIndex(u => u.Name == name);
            if (i < 0)
            {
                _uniforms.Add((name, new float[n]));
                i = _uniforms.Count - 1;
            }
            var v = _uniforms[i].Values;
            v[0] = x;
            v[1] = y;
            if (n > 2)
                v[2] = z;
            if (n > 3)
                v[3] = w;
        }

        /// <summary>
        /// Turns the quads for this frame's camera: a flake faces it, a drop lies along its fall and turns about it
        /// toward the camera. <see cref="Pose"/> must be set first.
        /// </summary>
        public void Face(in Matrix4x4 viewProj)
        {
            var toWorld = Pose[_node];
            toWorld.Translation = Vector3.Zero;
            Matrix4x4.Invert(toWorld, out var toMesh);
            // the screen's right and up in the world (clip x and y, row vectors), and the way toward the viewer
            var right = Unit(new Vector3(viewProj.M11, viewProj.M21, viewProj.M31), Vector3.UnitX);
            var up = Unit(new Vector3(viewProj.M12, viewProj.M22, viewProj.M32), Vector3.UnitY);
            var toward = Vector3.Cross(right, up);
            if (Fall is { } fall)
            {
                var along = Unit(Vector3.TransformNormal(-fall, toWorld), up);
                var side = Unit(Vector3.Cross(along, toward), right);
                // the same turn as right and up, so the quad faces the camera
                if (Vector3.Dot(Vector3.Cross(side, along), toward) < 0)
                    side = -side;
                (right, up) = (side, along);
            }
            var r = Vector3.TransformNormal(right, toMesh) * Half.X;
            var u = Vector3.TransformNormal(up, toMesh) * Half.Y;
            Set("iParticleRight", r.X, r.Y, r.Z);
            Set("iParticleUp", u.X, u.Y, u.Z);
        }

        static Vector3 Unit(Vector3 v, Vector3 otherwise) => v.LengthSquared() > 1e-12f ? Vector3.Normalize(v) : otherwise;

        /// <summary>Into the control's slot inputs (their names start with iParticle: never the app's).</summary>
        public void Apply(ShaderInputs inputs)
        {
            foreach (var (name, values) in _uniforms)
                inputs.SetUniform(name, values);
        }
    }
}

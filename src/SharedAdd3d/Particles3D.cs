#nullable disable
using System.Numerics;
using DrawnUi.Draw;

namespace DrawnUi.Add3d;

/// <summary>Outside <see cref="Particles3D"/>, where its <c>Color</c> method hides the type.</summary>
static file class ParticleColors
{
    /// <summary>Pale blue grey.</summary>
    public static readonly Color Rain = Color.FromRgb(190, 205, 225);

    /// <summary>Grey.</summary>
    public static readonly Color Smoke = Color.FromRgb(150, 150, 155);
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
    /// <summary>Flames rising from the bottom of the box, turning to smoke near its top.</summary>
    Fire,
    /// <summary>Puffs rising from the bottom of the box, growing and thinning out.</summary>
    Smoke,
}

/// <summary>
/// Snow, rain, confetti, fire or smoke over a 3D control (<c>Particles</c> on <see cref="SkiaModel3D"/> and <see cref="SkiaScene3D"/>): how many,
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

    /// <summary>
    /// <paramref name="count"/> flames rising from the bottom of the box (its <see cref="Area"/>), narrowing as they climb
    /// and turning to dark smoke near the top. The flames glow: they stay bright in the dark.
    /// </summary>
    public static Particles3D Fire(int count) => new(ParticleKind.Fire, count, Colors.Black, 0.9f);

    /// <summary>
    /// <paramref name="count"/> puffs of grey smoke rising from the bottom of the box (its <see cref="Area"/>), growing and
    /// thinning out; <see cref="Color"/> tints them.
    /// </summary>
    public static Particles3D Smoke(int count) => new(ParticleKind.Smoke, count, ParticleColors.Smoke, 0.45f);

    bool Rises => Kind is ParticleKind.Fire or ParticleKind.Smoke;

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

    /// <summary>Kinds one control draws at once (<see cref="And"/>); more are left out, with a log.</summary>
    public const int MaxKinds = 8;

    /// <summary>Other kinds drawn with these (<see cref="And"/>), each with its own settings.</summary>
    Particles3D[] _more = Array.Empty<Particles3D>();

    /// <summary>
    /// Draws <paramref name="other"/> together with these: fire and smoke, rain and snow, each with its own settings (set
    /// them on each before joining). Up to <see cref="MaxKinds"/> sets. Same as DrawnUI for Rust's <c>and</c>.
    /// <code>
    /// Particles = Particles3D.Fire(300).Area(lo, hi).And(Particles3D.Smoke(90).Area(lo2, top))
    /// </code>
    /// </summary>
    public Particles3D And(Particles3D other)
    {
        if (other == null)
            return this;
        return this with { _more = [.. _more, other with { _more = Array.Empty<Particles3D>() }, .. other._more] };
    }

    /// <summary>These and the sets joined with <see cref="And"/>, at most <see cref="MaxKinds"/>.</summary>
    internal int Sets => Math.Min(1 + _more.Length, MaxKinds);

    /// <summary>Joined past <see cref="MaxKinds"/>: some are left out.</summary>
    internal bool OverMax => 1 + _more.Length > MaxKinds;

    internal Particles3D Set(int index) => index == 0 ? this : _more[index - 1];

    public bool Equals(Particles3D other) =>
        other is not null && Kind == other.Kind && Count == other.Count && _area == other._area && _speed == other._speed && _size == other._size
        && _wind == other._wind && Equals(_color, other._color) && _opacity == other._opacity && _more.AsSpan().SequenceEqual(other._more);

    public override int GetHashCode() => HashCode.Combine(Kind, Count, _wind, _opacity, _more.Length);

    /// <summary>The key of the particles among a control's render items: never picked, never shadowing.</summary>
    internal const int Key = int.MaxValue;

    /// <summary>The box they fall through, given or made from the scene's.</summary>
    (Vector3 Lo, Vector3 Hi) AreaIn(Vector3 lo, Vector3 hi)
    {
        if (_area is { } a)
            return (a.Min, a.Max);
        var size = hi - lo;
        if (Rises)
        {
            // a column on the middle of the scene's floor, a fifth as wide as the scene
            var c = (lo + hi) * 0.5f;
            var r = MathF.Max(MathF.Max(size.X, size.Z), 1e-3f) * 0.1f;
            var tall = MathF.Max(MathF.Max(size.Y, MathF.Max(size.X, size.Z) * 0.5f), 1e-3f) * (Kind == ParticleKind.Fire ? 1.6f : 1.5f);
            return (new Vector3(c.X - r, lo.Y, c.Z - r), new Vector3(c.X + r, lo.Y + tall, c.Z + r));
        }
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
        float hash(float2 p) { float3 q = fract(float3(p.xyx) * float3(443.897, 441.423, 437.195)); q += dot(q, q.yzx + 19.19); return fract((q.x + q.y) * q.z); }
        half4 main(float2 fragCoord) {
            float2 cell = fragCoord / iResolution * iParticleVary.z;
            float2 id = (floor(cell) + 0.5) / iParticleVary.z;
            // the corner, -1 to 1 across the particle (v down)
            float2 p = (fract(cell) - 0.5) / 0.45;
            float h = hash(id);
            float k = hash(id.yx + 0.31);
            float kind = iParticleLook.y;
            if (kind > 1.5 && kind < 2.5) {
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
            if (kind > 2.5) {
                // fire and smoke: born on the floor of the box, rising (life 0 to 1), carried by the wind;
                // a flame narrows and shrinks, then (fire's top, all of smoke) a puff spreads and grows
                float life = fall;
                float puff = kind > 3.5 ? 1.0 : smoothstep(0.15, 0.3, life);
                // a flame starts anywhere on a round hearth and leans in to a tip
                // fire's smoke spreads wider than a smoke column as it rises high
                float grow = kind > 3.5 ? 1.0 : 2.0;
                float spread = mix(max(1.0 - 3.8 * life, 0.12), 0.3 + 1.2 * grow * life, puff);
                float ang = hash(id + 0.17) * 6.2832;
                float2 off = float2(cos(ang), sin(ang)) * sqrt(hash(id + 0.53)) * 0.5 * iParticleBox.xz * spread;
                float2 drift = iParticleMotion.yz * life * iParticleBox.y / max(iParticleMotion.x, 1e-3)
                    + iParticleMotion.w * life * float2(sin(t * 1.7 + h * 6.2832), cos(t * 1.3 + k * 6.2832));
                float2 xz = iParticleLow.xz + iParticleBox.xz * 0.5 + off + drift;
                at = float3(xz.x, iParticleLow.y + life * iParticleBox.y, xz.y);
                p *= mix(1.0 - 1.35 * life, 0.4 + 1.6 * mix(1.0, 1.5, grow - 1.0) * life, puff);
            }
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
        float hash(float2 p) { float3 q = fract(float3(p.xyx) * float3(443.897, 441.423, 437.195)); q += dot(q, q.yzx + 19.19); return fract((q.x + q.y) * q.z); }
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
            float kind = iParticleLook.y;
            if (kind > 2.5) {
                // fire and smoke: a soft round puff, in as it is born, out as it reaches the top; fire's
                // smoke is thinner than its flame and thins on as it rises
                float life = fall;
                float smoke = kind > 3.5 ? 1.0 : 0.0;
                float puff = kind > 3.5 ? 1.0 : smoothstep(0.15, 0.3, life);
                float soft = 1.0 - smoothstep(0.0, 1.0, length(p));
                float flame = kind > 3.5 ? 1.0 : 1.0 - 0.55 * smoothstep(0.07, 0.2, life);
                float thin = mix(mix(1.0, 0.45, puff) * (1.0 - 0.6 * smoothstep(0.25, 0.8, life)), 1.0, smoke);
                return half4(iParticleLook.x * soft * soft * flame * thin
                    * smoothstep(0.0, mix(0.04, 0.08, smoke), life) * (1.0 - smoothstep(mix(0.75, 0.55, smoke), 1.0, life)));
            }
            // a flake: round, soft at its rim; a streak: soft across, thinning toward both ends;
            // confetti: a strip with crisp edges
            float shape = kind > 1.5 ? 1.0 - smoothstep(0.85, 1.0, max(abs(p.x), abs(p.y)))
                : kind > 0.5 ? (1.0 - smoothstep(0.2, 1.0, abs(p.x))) * (1.0 - smoothstep(0.3, 1.0, abs(p.y)))
                : 1.0 - smoothstep(0.35, 1.0, length(p));
            float a = iParticleLook.x * shape * smoothstep(0.0, 0.05, fall) * (1.0 - smoothstep(0.9, 1.0, fall)) * smoothstep(0.0, 0.03, edge);
            return half4(a);
        }
        """;

    /// <summary>The slot that colors confetti: one of five bright colors per strip, darker while it turns its edge to the viewer.</summary>
    const string Tint = """
        uniform float iTime;
        uniform float2 iResolution;
        uniform float3 iParticleBox;
        uniform float4 iParticleMotion;
        uniform float3 iParticleVary;
        float hash(float2 p) { float3 q = fract(float3(p.xyx) * float3(443.897, 441.423, 437.195)); q += dot(q, q.yzx + 19.19); return fract((q.x + q.y) * q.z); }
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
    /// The slot that draws fire on its black particles: a flame white-yellow at its birth, orange, then deep red, brighter
    /// at its heart, then thin grey smoke. Added after the scene's light and tone, so fire glows in the dark. The whole
    /// look lives in this one slot (no color slot): one life per fragment, the same on every GPU.
    /// </summary>
    const string Glow = """
        uniform float iTime;
        uniform float2 iResolution;
        uniform float3 iParticleBox;
        uniform float4 iParticleMotion;
        uniform float3 iParticleVary;
        float hash(float2 p) { float3 q = fract(float3(p.xyx) * float3(443.897, 441.423, 437.195)); q += dot(q, q.yzx + 19.19); return fract((q.x + q.y) * q.z); }
        half4 main(float2 fragCoord) {
            float2 cell = fragCoord / iResolution * iParticleVary.z;
            float2 id = (floor(cell) + 0.5) / iParticleVary.z;
            float2 p = (fract(cell) - 0.5) / 0.45;
            float h = hash(id);
            float k = hash(id.yx + 0.31);
            float life = fract(h + iTime * (iParticleVary.x + iParticleVary.y * k) * iParticleMotion.x / iParticleBox.y);
            half3 c = mix(half3(1.0, 0.92, 0.6), half3(1.0, 0.55, 0.12), smoothstep(0.02, 0.15, life));
            c = mix(c, half3(0.7, 0.12, 0.03), smoothstep(0.09, 0.2, life));
            float heart = 1.0 - 0.35 * smoothstep(0.0, 1.0, length(p));
            // then thin grey smoke
            float smoke = smoothstep(0.15, 0.3, life);
            return half4(mix(c * heart, half3(0.46 + 0.1 * k), smoke), 1.0);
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

    static readonly MaterialOverride[] Flames =
    {
        new() { Shaders = new Slots { Alone = true }.Set(Slot.Movement, Move).Set(Slot.Alpha, Fade).Set(Slot.Glow, Glow) },
    };

    /// <summary>The material of one set (<see cref="Falling"/>, <see cref="Paper"/>, <see cref="Flames"/>).</summary>
    MaterialOverride[] OwnMaterials => Kind switch { ParticleKind.Confetti => Paper, ParticleKind.Fire => Flames, _ => Falling };

    /// <summary>
    /// The material of set <paramref name="index"/>: a set after the first reads its own inputs (iParticle2Low...), so every
    /// set's values go to the renderer at once and each set's program reads its own.
    /// </summary>
    internal MaterialOverride[] MaterialsAt(int index)
    {
        var own = Set(index).OwnMaterials;
        if (index == 0)
            return own;
        lock (Renamed)
        {
            if (!Renamed.TryGetValue((own, index), out var m))
            {
                var prefix = $"iParticle{index + 1}";
                var slots = new Slots { Alone = true };
                var texts = own[0].Shaders.Texts;
                for (var i = 0; i < texts.Length; i++)
                    if (texts[i] is { } text)
                        slots = slots.Set((Slot)i, text.Replace("iParticle", prefix));
                Renamed[(own, index)] = m = new[] { new MaterialOverride { Shaders = slots } };
            }
            return m;
        }
    }

    static readonly Dictionary<(MaterialOverride[], int), MaterialOverride[]> Renamed = new();

    /// <summary>Every set's material, for warming the programs and their errors (the same array while these stay).</summary>
    internal MaterialOverride[] Materials
    {
        get
        {
            if (Sets == 1)
                return OwnMaterials;
            lock (AllMaterials)
            {
                if (!AllMaterials.TryGetValue(this, out var all))
                    AllMaterials.Add(this, all = Enumerable.Range(0, Sets).SelectMany(MaterialsAt).ToArray());
                return all;
            }
        }
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Particles3D, MaterialOverride[]> AllMaterials = new();

    /// <summary>Ready to draw over a scene whose box is lo..hi; <paramref name="old"/> is kept when its mesh still fits.</summary>
    internal Built Build(Vector3 lo, Vector3 hi, Built old, int index = 0)
    {
        var (a, b) = AreaIn(lo, hi);
        var span = Vector3.Max(b - a, new Vector3(1e-3f));
        var (size, speed) = Kind switch
        {
            ParticleKind.Snow => (_size ?? MathF.Max(span.X, span.Z) / 160, _speed ?? span.Y / 9),
            ParticleKind.Rain => (_size ?? span.Y / 14, _speed ?? span.Y / 0.8f),
            ParticleKind.Confetti => (_size ?? MathF.Max(span.X, span.Z) / 60, _speed ?? span.Y / 6),
            // a fire's life takes about two seconds: a short flame (its first fifth), then smoke rising
            // high; a smoke puff climbs its column in four
            ParticleKind.Fire => (_size ?? MathF.Max(span.X, span.Z) * 0.7f, _speed ?? span.Y / 2.2f),
            _ => (_size ?? MathF.Max(span.X, span.Z) * 0.8f, _speed ?? span.Y / 4),
        };
        var built = old != null && old.Count == Count && old.Color == _color && old.Kind == Kind && old.Index == index ? old : new Built(Count, _color, Kind, index);
        built.Set("iParticleLow", a.X, a.Y, a.Z);
        built.Set("iParticleBox", span.X, span.Y, span.Z);
        var (vary, sway) = Kind switch
        {
            ParticleKind.Snow => (new Vector2(0.6f, 0.8f), size * 4),
            ParticleKind.Rain => (new Vector2(0.9f, 0.2f), 0f),
            ParticleKind.Confetti => (new Vector2(0.7f, 0.6f), size * 3),
            ParticleKind.Fire => (new Vector2(0.8f, 0.4f), size * 0.15f),
            _ => (new Vector2(0.7f, 0.6f), size * 0.3f),
        };
        built.Set("iParticleMotion", speed, _wind.X, _wind.Y, sway);
        built.Set("iParticleVary", vary.X, vary.Y, Mesh3D.ParticleGrid(Count));
        built.Set("iParticleLook", _opacity, (float)Kind);
        built.Half = Kind switch
        {
            ParticleKind.Snow => new Vector2(size * 0.5f),
            ParticleKind.Rain => new Vector2(size * 0.04f, size * 0.5f),
            ParticleKind.Confetti => new Vector2(size * 0.5f, size * 0.22f),
            _ => new Vector2(size * 0.5f),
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
        public readonly Ready3D.Seen Seen = new();
        public readonly int Count;
        public readonly Color Color;
        public readonly ParticleKind Kind;
        public readonly Scene3D Scene;
        public readonly Matrix4x4[] Pose;
        public readonly bool[] Hidden;
        /// <summary>Half the width and height, the fall in mesh units (rain; null = snow), see <see cref="Face"/>.</summary>
        public Vector2 Half;
        public Vector3? Fall;
        /// <summary>The set's place (<see cref="And"/>): its inputs are named iParticle&lt;Index + 1&gt;... after the first.</summary>
        public readonly int Index;
        readonly int _node;
        readonly List<(string Name, string Named, float[] Values)> _uniforms = new();

        public Built(int count, Color color, ParticleKind kind, int index = 0)
        {
            Count = count;
            Color = color;
            Kind = kind;
            Index = index;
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
            var i = _uniforms.Count - 1;
            while (i >= 0 && _uniforms[i].Name != name)
                i--;
            if (i < 0)
            {
                _uniforms.Add((name, Index == 0 ? name : name.Replace("iParticle", $"iParticle{Index + 1}"), new float[n]));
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
            foreach (var (_, named, values) in _uniforms)
                inputs.SetUniform(named, values);
        }
    }
}

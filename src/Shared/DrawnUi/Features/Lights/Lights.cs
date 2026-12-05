using System.Numerics;

namespace DrawnUi.Draw;

/// <summary>The kinds of <see cref="Light"/>.</summary>
public enum LightKind
{
    /// <summary>Parallel rays shining toward <see cref="Light.Direction"/> (a sun).</summary>
    Directional,
    /// <summary>A bulb at <see cref="Light.Position"/>, fading out to nothing at <see cref="Light.Range"/> points (0 = no limit).</summary>
    Point,
    /// <summary>A point light shining toward <see cref="Light.Direction"/> in a cone: full inside <see cref="Light.Inner"/>
    /// degrees from its axis, fading to nothing at <see cref="Light.Outer"/>.</summary>
    Spot,
    /// <summary>Light from all around: <see cref="Light.Color"/> on surfaces facing up, <see cref="Light.Bottom"/> on those
    /// facing down.</summary>
    Sky,
}

/// <summary>
/// One light shared by 3D surfaces and 2D effects, in field space: points, x right, y down the field (toward the viewer:
/// nearer), z = height above the ground. A <c>SkiaScene3D</c> places its objects in its own points, so its field space
/// is its layer's points; 2D layers over the same field use the same numbers. A <c>SkiaModel3D</c> takes its lights
/// around the model as framed (center 0, radius 1) with the same axes: x right, y toward its front, z up.
/// Colors are sRGB; <see cref="Intensity"/> multiplies them. Same as DrawnUI for Rust's <c>drawnui::lights::Light</c>.
/// </summary>
public readonly record struct Light
{
    public LightKind Kind { get; init; }
    public Vector3 Position { get; init; }
    public Vector3 Direction { get; init; }
    /// <summary>The light's color; for <see cref="LightKind.Sky"/> the color from above.</summary>
    public Color Color { get; init; }
    /// <summary>For <see cref="LightKind.Sky"/>: the color from below.</summary>
    public Color Bottom { get; init; }
    public float Intensity { get; init; }
    public float Range { get; init; }
    public float Inner { get; init; }
    public float Outer { get; init; }

    public static Light Directional(Vector3 direction, Color color, float intensity = 1) =>
        new() { Kind = LightKind.Directional, Direction = direction, Color = color, Intensity = intensity };

    public static Light Point(Vector3 position, Color color, float intensity = 1, float range = 0) =>
        new() { Kind = LightKind.Point, Position = position, Color = color, Intensity = intensity, Range = range };

    public static Light Spot(Vector3 position, Vector3 direction, Color color, float intensity, float range, float inner, float outer) =>
        new() { Kind = LightKind.Spot, Position = position, Direction = direction, Color = color, Intensity = intensity, Range = range, Inner = inner, Outer = outer };

    public static Light Sky(Color top, Color bottom) => new() { Kind = LightKind.Sky, Color = top, Bottom = bottom };
}

/// <summary>
/// The light library shared by 3D surfaces and 2D effects: one SkSL text (<see cref="Sksl"/>) that 3D programs include
/// and 2D effects prepend to their own, so the same light on the same color gives the same pixel in 2D and 3D. Same
/// text as DrawnUI for Rust's <c>LIGHTS_SKSL</c>.
/// </summary>
public static class Lights
{
    /// <summary>Lights at most, per control or effect.</summary>
    public const int Max = 8;

    /// <summary>
    /// The library: uniforms and functions, valid SkSL. <c>lightSurface(position, normal, toEye, albedo, roughness)</c>
    /// is the Lit look with these lights, with an optional last <c>metal</c> argument (0..1, glTF metallic);
    /// <c>lightToon(position, normal, albedo)</c> the Toon look; <c>normalFromMap</c>, <c>fieldFromScreen</c>,
    /// <c>fieldToEye</c>, <c>toLinear</c> and <c>fromLinear</c> help 2D effects. Everything is linear color.
    /// </summary>
    public const string Sksl = """

uniform float iLightCount;
uniform float iLightKind[8];
uniform float3 iLightPosition[8];
uniform float3 iLightDirection[8];
uniform float3 iLightColor[8];
uniform float iLightRange[8];
uniform float2 iLightCone[8];
uniform float3 iSkyTop;
uniform float3 iSkyBottom;
uniform float2 iFieldOrigin;
uniform float iFieldScale;
uniform float iFieldTilt;

float3 toLinear(float3 c) { return pow(max(c, float3(0.0)), float3(2.2)); }
float3 fromLinear(float3 c) { return pow(max(c, float3(0.0)), float3(1.0 / 2.2)); }

// A ground point from a 2D pixel: `coord` in the same pixels as iFieldOrigin, `height` in points.
float3 fieldFromScreen(float2 coord, float height) {
    float2 p = (coord - iFieldOrigin) / iFieldScale;
    return float3(p.x, p.y + height * cos(radians(iFieldTilt)), height);
}

// Toward the viewer from a 2D layer, in field space.
float3 fieldToEye() {
    float t = radians(iFieldTilt);
    return float3(0.0, cos(t), sin(t));
}

// A sprite's normal map as drawn (rgb = n * 0.5 + 0.5: red right, green up on screen, blue toward
// the viewer), as a field-space normal under iFieldTilt (90 = seen from straight above).
float3 normalFromMap(half4 map) {
    float3 m = float3(map.rgb) * 2.0 - 1.0;
    float t = radians(iFieldTilt);
    return normalize(float3(m.x, m.z * cos(t) - m.y * sin(t), m.y * cos(t) + m.z * sin(t)));
}

// A light at `position`: the direction toward it and how much of it arrives (fall-off and cone).
// Its values are passed in: portable SkSL indexes uniform arrays only with the loop's own index.
float4 lightAt(float kind, float3 at, float3 direction, float range, float2 cone, float3 position) {
    float3 toLight = -direction;
    float amount = 1.0;
    if (kind > 0.5) {
        float3 d = at - position;
        float dist = length(d);
        toLight = d / max(dist, 0.0001);
        if (range > 0.0) {
            float f = saturate(1.0 - dist / range);
            amount = f * f;
        }
        if (kind > 1.5) {
            amount *= smoothstep(cone.y, cone.x, dot(-toLight, direction));
        }
    }
    return float4(normalize(toLight), amount);
}

// How much of light i reaches `position` past what stands in its way: 1 here; a 3D surface with
// shadows swaps in its shadow maps.
float lightShadow(int i, float3 position) { return 1.0; }

// The Lit look: the sky, then each light's diffuse and a highlight as glossy as the surface is
// smooth (roughness 1 = none). `metal` 0..1 (glTF metallic): the diffuse part fades to nothing
// (albedo * (1 - metal)) and the highlight takes the surface's color and grows, as add3d's own
// light shades metal. Linear in, linear out.
float3 lightSurface(float3 position, float3 normal, float3 toEye, float3 albedo, float roughness, float metal) {
    metal = saturate(metal);
    float3 matte = albedo * (1.0 - metal);
    float3 lit = matte * mix(iSkyBottom, iSkyTop, 0.5 + 0.5 * normal.z);
    float gloss = 1.0 - saturate(roughness);
    float3 shine = mix(float3(1.0), albedo, metal) * ((0.55 + 0.45 * metal) * gloss * gloss);
    for (int i = 0; i < 8; i++) {
        if (float(i) >= iLightCount) { break; }
        float4 l = lightAt(iLightKind[i], iLightPosition[i], iLightDirection[i], iLightRange[i], iLightCone[i], position);
        float diffuse = max(dot(normal, l.xyz), 0.0);
        if (diffuse <= 0.0 || l.w <= 0.0) { continue; }
        float3 light = iLightColor[i] * l.w * lightShadow(i, position);
        lit += matte * light * diffuse;
        if (gloss > 0.01) {
            float s = pow(max(dot(normal, normalize(l.xyz + toEye)), 0.0), mix(6.0, 90.0, gloss * gloss));
            lit += light * shine * s;
        }
    }
    return lit;
}

// The Lit look of a surface that is not metal.
float3 lightSurface(float3 position, float3 normal, float3 toEye, float3 albedo, float roughness) {
    return lightSurface(position, normal, toEye, albedo, roughness, 0.0);
}

// The Toon look: two tones, lit and shade, from the sky plus the strongest light arriving here.
float3 lightToon(float3 position, float3 normal, float3 albedo) {
    float best = 0.0;
    float3 color = float3(0.0);
    float tone = 1.0;
    for (int i = 0; i < 8; i++) {
        if (float(i) >= iLightCount) { break; }
        float4 l = lightAt(iLightKind[i], iLightPosition[i], iLightDirection[i], iLightRange[i], iLightCone[i], position);
        float strength = l.w * dot(iLightColor[i], float3(0.2126, 0.7152, 0.0722));
        if (strength > best) {
            best = strength;
            color = iLightColor[i] * l.w;
            // A shadowed surface takes the shade tone.
            float shade = lightShadow(i, position);
            tone = max(dot(normal, l.xyz), 0.0) * shade > 0.35 ? 1.0 : 0.62;
        }
    }
    return albedo * (0.5 * (iSkyTop + iSkyBottom) + color) * tone;
}

""";

    /// <summary>
    /// The shadow hook's definition in <see cref="Sksl"/>, exactly: a 3D program with shadow maps replaces this line with
    /// its own <c>lightShadow</c>; everywhere else every light reaches every surface.
    /// </summary>
    public const string ShadowHook = "float lightShadow(int i, float3 position) { return 1.0; }";

    static Vector3 Linear(Color c, float intensity) =>
        c == null ? Vector3.Zero : new(MathF.Pow(c.Red, 2.2f) * intensity, MathF.Pow(c.Green, 2.2f) * intensity, MathF.Pow(c.Blue, 2.2f) * intensity);

    static Vector3 Unit(Vector3 v) => v / MathF.Max(v.Length(), 1e-6f);

    /// <summary>
    /// The library's light uniforms for <paramref name="lights"/>: the first <see cref="Max"/> that are not
    /// <see cref="LightKind.Sky"/>; the last sky gives the sky light, none = no sky light.
    /// </summary>
    public static (string Name, float[] Values)[] Uniforms(IReadOnlyList<Light> lights)
    {
        var kind = new float[Max];
        var position = new float[Max * 3];
        var direction = new float[Max * 3];
        var color = new float[Max * 3];
        var range = new float[Max];
        var cone = new float[Max * 2];
        var top = new float[3];
        var bottom = new float[3];
        var n = 0;
        void Put(float[] into, int at, Vector3 v)
        {
            into[at] = v.X;
            into[at + 1] = v.Y;
            into[at + 2] = v.Z;
        }
        foreach (var light in lights ?? Array.Empty<Light>())
        {
            if (light.Kind == LightKind.Sky)
            {
                Put(top, 0, Linear(light.Color, 1));
                Put(bottom, 0, Linear(light.Bottom, 1));
                continue;
            }
            if (n == Max)
                continue;
            kind[n] = (int)light.Kind;
            Put(position, n * 3, light.Kind == LightKind.Directional ? Vector3.Zero : light.Position);
            Put(direction, n * 3, light.Kind == LightKind.Point ? new Vector3(0, 0, -1) : Unit(light.Direction));
            Put(color, n * 3, Linear(light.Color, light.Intensity));
            range[n] = light.Kind == LightKind.Directional ? 0 : light.Range;
            var (inner, outer) = light.Kind == LightKind.Spot ? (light.Inner, light.Outer) : (0f, 0f);
            cone[n * 2] = MathF.Cos(inner * MathF.PI / 180);
            cone[n * 2 + 1] = MathF.Cos(MathF.Max(outer, inner + 0.01f) * MathF.PI / 180);
            n++;
        }
        return new[]
        {
            ("iLightCount", new float[] { n }),
            ("iLightKind", kind),
            ("iLightPosition", position),
            ("iLightDirection", direction),
            ("iLightColor", color),
            ("iLightRange", range),
            ("iLightCone", cone),
            ("iSkyTop", top),
            ("iSkyBottom", bottom),
        };
    }

    /// <summary>
    /// Lights on a 2D effect whose text starts with <see cref="Sksl"/>: the lights and the field. <paramref name="origin"/>
    /// = where field (0, 0) is, in the pixels the effect passes to <c>fieldFromScreen</c>; <paramref name="scale"/> =
    /// those pixels per point; <paramref name="tilt"/> = the field's tilt in degrees (as <c>SkiaScene3D.Tilt</c>).
    /// </summary>
    public static SkiaShaderEffect SetLights(this SkiaShaderEffect effect, IReadOnlyList<Light> lights, SKPoint origin, float scale, float tilt)
    {
        foreach (var (name, values) in Uniforms(lights))
            effect.SetUniform(name, values);
        effect.SetUniform("iFieldOrigin", origin.X, origin.Y);
        effect.SetUniform("iFieldScale", scale);
        effect.SetUniform("iFieldTilt", tilt);
        return effect;
    }
}

using System.Numerics;

namespace Add3dGallery;

// The Wet street screen: a World3D scene (SkiaWorld3D) with a switch per effect. Three street lamps are spot lights whose
// beams show in the mist, neon signs stretch into streaks on the wet road, steam from a grate meets the ground softly.
public partial class ShadersPage
{
    SkiaWorld3D _wet;
    const float WetStretch = 1, WetFade = 0.3f, WetSteamFade = 0.4f;
    bool _wetSpots = true, _wetChanged;
    float _wetStretch = WetStretch, _wetFade = WetFade, _wetSteamFade = WetSteamFade;
    int _wetMist, _wetSteam;

    const float WetLampY = 4.2f;
    static readonly float[] WetLampX = { -7, 0, 7 };
    static readonly (Vector3 At, Vector3 Color)[] WetSigns =
    {
        (V(-9, 2.6f, -4.3f), V(1, 0.12f, 0.42f)),
        (V(-3.4f, 3.1f, -4.3f), V(0.1f, 0.65f, 1)),
        (V(3.2f, 2.5f, -4.3f), V(1, 0.45f, 0.08f)),
        (V(8.8f, 3, -4.3f), V(0.2f, 1, 0.55f)),
    };

    void BuildWetStreet(World3DGl world)
    {
        world.SetLighting(V(-0.4f, 0.8f, 0.5f), V(0.05f, 0.06f, 0.1f), V(0.03f, 0.04f, 0.08f), V(0.02f, 0.02f, 0.03f), V(0.006f, 0.008f, 0.02f));

        // The road and the wall behind it: wet asphalt, rough enough for streaks.
        var road = world.Add(Mesh3D.Cuboid(40, 0.2f, 16), V(0.035f, 0.037f, 0.042f), roughness: 0.42f, reflection: 0.9f);
        world.SetReceiver(road, planar: true);
        world.Add(Mesh3D.Cuboid(40, 7, 0.4f), V(0.09f, 0.075f, 0.07f), roughness: 0.85f);

        // Lamps: a post, an arm over the road, a glowing head.
        world.Add(Mesh3D.Cylinder(0.07f, WetLampY), V(0.03f, 0.03f, 0.035f), WetLampX.Length, metallic: 0.8f, roughness: 0.4f);
        world.Add(Mesh3D.RoundedCuboid(0.1f, 0.1f, 1.5f, 0.04f), V(0.03f, 0.03f, 0.035f), WetLampX.Length, metallic: 0.8f, roughness: 0.4f);
        var heads = world.Add(Mesh3D.RoundedCuboid(0.42f, 0.1f, 0.6f, 0.045f), Vector3.One, WetLampX.Length);
        world.SetEmissive(heads, V(1, 0.82f, 0.55f), 5);

        // Neon signs: each its own material.
        var signs = world.Count;
        foreach (var (_, color) in WetSigns)
            world.SetEmissive(world.Add(Mesh3D.RoundedCuboid(1.9f, 0.5f, 0.12f, 0.05f), color * 0.2f), color, 4);

        // Mist lying on the road, cut by the wall and the posts.
        _wetMist = world.Add(Mesh3D.Cuboid(39, 0.9f, 3), V(0.32f, 0.38f, 0.5f), roughness: 1);
        world.SetSurface(_wetMist, unlit: true, receivesShadow: false, castsShadow: false, alphaBlend: true);
        world.SetTint(_wetMist, new Vector4(1, 1, 1, 0.16f));

        _wetSteam = world.AddParticles(V(2.2f, 0.05f, 0.6f), new ParticleSystem3D(90, V(0.5f, 0.05f, 0.35f), V(0.12f, 0.75f, 0),
            V(0.12f, 0.2f, 0.1f), V(0.05f, 0.06f, 0), 3.2f, 0.5f, 1.7f, new Vector4(0.62f, 0.68f, 0.8f, 0.09f)));

        // The signs and lamp heads mirrored in the road.
        world.SetPlane([.. Enumerable.Range(heads, WetLampX.Length), .. Enumerable.Range(signs, WetSigns.Length)]);
        world.SetVolumetricFog(new VolumetricFog3D(Density: 0.018f, HeightFalloff: 0.16f, Start: 0.5f, Color: V(0.05f, 0.06f, 0.1f), Distance: 45, LightScatter: 0.7f));
        world.SetPostProcessing(new PostProcessing3D(Bloom: 0.4f, Threshold: 0.7f));
        _wetChanged = true;
    }

    /// <summary>Runs before each frame, where the world may be changed; the switches only leave a note.</summary>
    void WetStreetFrame(SkiaWorld3D view, float seconds)
    {
        if (!_wetChanged)
            return;
        _wetChanged = false;
        var world = view.World;
        world.SetSpotLights(_wetSpots
            ? WetLampX.Select(x => new SpotLight3D(V(x, WetLampY - 0.1f, 0), -Vector3.UnitY, V(1, 0.78f, 0.5f), Intensity: 14, Range: 9, InnerAngle: 20, OuterAngle: 36, FogScatter: 24)).ToArray()
            : []);
        view.ScreenReflectionStretch = _wetStretch;
        world.SetDepthFade(_wetMist, _wetFade);
        world.SetParticleDepthFade(_wetSteam, _wetSteamFade);

        // The scene's places, in the order it was built.
        var at = view.Transforms;
        var i = 0;
        at[i++] = Matrix4x4.CreateTranslation(0, -0.1f, 0);
        at[i++] = Matrix4x4.CreateTranslation(0, 3.5f, -4.6f);
        foreach (var x in WetLampX)
            at[i++] = Matrix4x4.CreateTranslation(x, WetLampY / 2, -1.4f);
        foreach (var x in WetLampX)
            at[i++] = Matrix4x4.CreateTranslation(x, WetLampY, -0.7f);
        foreach (var x in WetLampX)
            at[i++] = Matrix4x4.CreateTranslation(x, WetLampY, 0);
        foreach (var (place, _) in WetSigns)
            at[i++] = Matrix4x4.CreateTranslation(place);
        at[i] = Matrix4x4.CreateTranslation(0, 0.3f, -3.4f);
    }

    /// <summary>A slow drift along the road at eye height.</summary>
    void WetStreetCamera(float seconds)
    {
        var x = MathF.Sin(seconds * 0.1f) * 4;
        _wet.Camera = new Camera3D(V(x - 1.5f, 1.7f, 9), V(x + 0.5f, 1.5f, -2), 52, 0.1f, 80);
        _wet.Update();
    }

    /// <summary>For <see cref="PerfProbe"/>: the screen built with these settings, <c>spots=0,fade=0.3,steam=0,stretch=0</c> (any part).</summary>
    internal void ProbeWetStreet(string options)
    {
        foreach (var option in options.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = option.Split('=');
            var value = float.Parse(pair[1], System.Globalization.CultureInfo.InvariantCulture);
            switch (pair[0])
            {
                case "spots": _wetSpots = value > 0; break;
                case "fade": _wetFade = value; break;
                case "steam": _wetSteamFade = value; break;
                case "stretch": _wetStretch = value; break;
                default: throw new ArgumentException($"Unknown Wet street option {pair[0]}.");
            }
        }
        _screens.Find(s => s.Name == "Wet street").Load();
    }

    Button3D WetToggle(string caption, bool on, Action<bool> apply) => Toggle(caption, on, value =>
    {
        apply(value);
        _wetChanged = true;
        _wet.Update();
    });

    SkiaLayout WetStreetScreen() => Screen("Wet street",
        Sized(new SkiaWorld3D
        {
            Build = BuildWetStreet,
            Frame = WetStreetFrame,
            ScreenReflections = true,
            HorizontalOptions = LayoutOptions.Fill,
            HeightRequest = 520,
        }.View3D("A wet street at night, lamp beams in the mist, neon signs mirrored in the road and steam rising from a grate").Assign(out _wet), 0.55f, 340, 520),
        Switches(
            WetToggle("Spot lights", _wetSpots, on => _wetSpots = on),
            WetToggle("Streaks", _wetStretch > 0, on => _wetStretch = on ? WetStretch : 0),
            WetToggle("Soft edges", _wetFade > 0, on => (_wetFade, _wetSteamFade) = on ? (WetFade, WetSteamFade) : (0, 0))),
        "Lamp beams show in the mist, wet asphalt pulls lights into streaks, mist and steam meet the ground softly.");
}

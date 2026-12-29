using System.Numerics;

namespace Add3dGallery;

// The City and Sunset screens: one downtown glTF (118k triangles, 50 materials) in daylight and at sunset.
public partial class ShadersPage
{
    internal static readonly string CityUrl = Files + "city-1a8dddd9f3.glb";

    SkiaModel3D _city, _sunset;
    readonly Button3D[] _weather = new Button3D[3];

    /// <summary>The horizon's haze: the fog color and the bottom of the sky.</summary>
    static readonly Color Haze = Color.FromRgb(205, 216, 228);

    /// <summary>A slow circle around downtown (a full turn in about seven minutes), high over the low blocks, looking in past the middle.</summary>
    void CityCamera(float seconds)
    {
        var a = 0.8f + seconds * 0.015f;
        var (s, c) = MathF.SinCos(a);
        _city.Camera = new Camera3D(V(c * 310, 100, s * 310), V(c * 60, 0, s * 60), 45, 5, 3000);
    }

    SkiaLayout CityScreen() => Screen("Daylight city",
        Loading(Sized(new SkiaModel3D
        {
            Source = CityUrl,
            Lights =
            [
                Light.Sky(Color.FromRgb(110, 155, 225), Color.FromRgb(128, 122, 112)),
                Light.Directional(V(0.7f, -0.42f, -0.55f), Color.FromRgb(255, 232, 200), 2.6f),
            ],
            Shadows = true,
            ShadowSoftness = 0.2f,
            GroundShadow = 0,
            ToneMapping = ToneMapping.AcesFilmic,
            Exposure = 1.1f,
            Fog = Fog.Exp2(Haze, 0.0009f),
            HorizontalOptions = LayoutOptions.Fill,
            HeightRequest = 620,
            FillGradient = Sky([Color.FromRgb(58, 110, 190), Color.FromRgb(120, 162, 215), Haze, Haze], [0, 0.22f, 0.42f, 1]),
        }.View3D("A city from above in daylight, the camera drifting around downtown").Assign(out _city), 0.6f, 420, 620), "Loading the city…"),
        Switches(
            WeatherButton("Clear", 0), WeatherButton("Snow", 1), WeatherButton("Rain", 2),
            Toggle("Ambient occlusion", false, on => _city.AmbientOcclusion = on ? new AmbientOcclusion(0.02f, 1.5f) : null, 190)),
        "Sun shadows, sky reflections, ACES tone mapping, distance haze. 118k triangles, 50 materials.",
        "Textures: ambientCG (CC0). Cars: Riverside '88, Negotiator '80, Illinois '90, Fairheaven LT '80 and SW '84 by DanielZhabotinsky (CC BY 4.0).");

    /// <summary>The weather over downtown, falling through the box the camera drifts in, in meters: 0 clear, 1 snow, 2 rain.</summary>
    static Particles3D Weather(int index)
    {
        var (lo, hi) = (V(-450, 0, -450), V(450, 220, 450));
        return index switch
        {
            1 => Particles3D.Snow(20000).Area(lo, hi).Size(1.2f).Speed(12).Wind(4, 0),
            2 => Particles3D.Rain(30000).Area(lo, hi).Size(6).Speed(90).Wind(15, 0),
            _ => null,
        };
    }

    Button3D WeatherButton(string caption, int index) =>
        new Button3D(caption, index == 0 ? Theme.Accent : Theme.Quiet, 96) { AccessibilityIsPressed = index == 0 }
            .Assign(out _weather[index])
            .OnTapped(_ =>
            {
                _city.Particles = Weather(index);
                for (var i = 0; i < _weather.Length; i++)
                {
                    _weather[i].Fill = i == index ? Theme.Accent : Theme.Quiet;
                    _weather[i].AccessibilityIsPressed = i == index;
                }
            });

    /// <summary>The low sun's glow at the horizon: the fog color and the bottom of the sky.</summary>
    static readonly Color Glow = Color.FromRgb(236, 170, 110);

    static readonly LightShafts SunsetShafts = new(0.8f, 0.85f, 0.1f);

    /// <summary>Sideways at rooftop height outside downtown, looking in at the towers with the sun low behind them.</summary>
    void SunsetCamera(float seconds)
    {
        var x = MathF.Sin(seconds * 0.12f) * 70;
        _sunset.Camera = new Camera3D(V(x, 60, 340), V(x * 0.5f, 70, 0), 50, 2, 3000);
    }

    SkiaLayout SunsetScreen() => Screen("Sunset",
        Loading(Sized(new SkiaModel3D
        {
            Source = CityUrl,
            Lights =
            [
                Light.Sky(Color.FromRgb(70, 80, 120), Color.FromRgb(90, 60, 50)),
                // Low in front of the camera: the rays travel toward it (the lights' z is up).
                Light.Directional(V(-0.05f, 0.99f, -0.08f), Color.FromRgb(255, 196, 140), 2.4f),
            ],
            Shadows = true,
            ToneMapping = ToneMapping.AcesFilmic,
            Exposure = 1,
            Fog = Fog.Exp2(Glow, 0.0012f),
            LightShafts = SunsetShafts,
            HorizontalOptions = LayoutOptions.Fill,
            HeightRequest = 620,
            FillGradient = Sky([Color.FromRgb(40, 44, 92), Color.FromRgb(150, 96, 120), Glow, Glow], [0, 0.3f, 0.5f, 1]),
        }.View3D("A street at sunset, the low sun shining between the towers").Assign(out _sunset), 0.6f, 420, 620), "Loading the city…"),
        Switches(Toggle("Light shafts", true, on => _sunset.LightShafts = on ? SunsetShafts : null)),
        "The sun's light through the gaps between the towers, drawn from the scene's depth at a quarter of the size.");

    /// <summary>For <see cref="PerfProbe"/>: the City with one stage off, to find where its frame time goes.</summary>
    internal void ProbeCity(string stage)
    {
        switch (stage)
        {
            case "noshadow": _city.Shadows = false; break;
            case "nofog": _city.Fog = default; break;
            case "noaa": _city.Antialias = false; break;
            case "notone": _city.ToneMapping = ToneMapping.None; break;
            case "half": _city.HeightRequest /= 2; break;
        }
        Console.WriteLine($"[perf] city stage off: {stage}");
    }
}

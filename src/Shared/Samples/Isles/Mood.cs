using System.Numerics;
using static System.MathF;
using V = System.Numerics.Vector3;

namespace Isles;

/// <summary>Everything weather and time of day change in the scene, as numbers, so one state can fade into the next.</summary>
readonly record struct Mood
{
    public V Sun { get; init; }
    public V SunColor { get; init; }
    public V SkyTint { get; init; }
    public V Haze { get; init; }
    public V Mist { get; init; }

    /// <summary>Brightness of the hour, 1 = midday.</summary>
    public float Light { get; init; }

    /// <summary>Brightness of the fill light: the hour and the clouds.</summary>
    public float Ambient { get; init; }

    /// <summary>Share of sunlight that comes through the clouds.</summary>
    public float Direct { get; init; }

    public float AirDensity { get; init; }
    public float WaterReflection { get; init; }
    public float Rain { get; init; }
    public float Fog { get; init; }

    /// <summary>1 at night: buoy lamps shine brighter.</summary>
    public float Night { get; init; }

    public float Exposure { get; init; }
    public float Contrast { get; init; }
    public float Saturation { get; init; }
    public float Bloom { get; init; }
    public float Threshold { get; init; }

    /// <param name="hour">0 midday, 1 sundown, 2 night, 3 midnight, 5 sunrise.</param>
    /// <param name="weather">0 dry, 1 rain, 2 fog.</param>
    public static Mood Of(int hour, int weather, bool phone)
    {
        bool storm = weather == 1, fog = weather == 2;
        (V sun, V color, V skyTint, V mist, float light, float exposure) = hour switch
        {
            1 => (new V(-.78f, .28f, -.56f), new V(1, .49f, .21f), new V(1.7f, .58f, .26f), new V(.54f, .39f, .29f), .74f, -.25f),
            2 => (new V(-.57f, .57f, .58f), new V(.35f, .55f, 1), new V(.065f, .085f, .18f), new V(.039f, .072f, .13f), .265f, -.43f),
            3 => (new V(.28f, .78f, -.56f), new V(.23f, .45f, .95f), new V(.022f, .034f, .074f), new V(.013f, .029f, .058f), .147f, -.74f),
            5 => (new V(.72f, .29f, -.63f), new V(1, .69f, .43f), new V(1.56f, .78f, .67f), new V(.54f, .42f, .4f), .78f, -.14f),
            _ => (new V(-.45f, .82f, .37f), new V(1, .924f, .81f), V.One, new V(.38f, .51f, .59f), 1f, 0f)
        };
        bool night = light < .3f;
        return new()
        {
            Sun = V.Normalize(sun),
            SunColor = color,
            SkyTint = skyTint * (storm ? .4f : 1),
            Haze = fog ? new(.41f, .5f, .57f) : storm ? new(.25f, .33f, .4f) : new(.34f, .46f, .62f),
            Mist = mist,
            Light = light,
            Ambient = light * (storm ? .65f : 1),
            Direct = storm ? .29f : fog ? .19f : 1,
            AirDensity = fog ? (phone ? .016f : .0036f) : storm ? .013f : .0028f,
            WaterReflection = storm ? .97f : .84f,
            Rain = storm ? 1 : 0,
            Fog = fog ? 1 : 0,
            Night = night ? 1 : 0,
            Exposure = exposure,
            Contrast = night ? .963f : 1.05f,
            Saturation = storm ? .52f : fog ? .68f : 1.1f,
            Bloom = night ? .67f : .23f,
            Threshold = night ? .62f : .86f,
        };
    }

    public static Mood Lerp(in Mood a, in Mood b, float t)
    {
        return new()
        {
            Sun = V.Normalize(V.Lerp(a.Sun, b.Sun, t)),
            SunColor = V.Lerp(a.SunColor, b.SunColor, t),
            SkyTint = V.Lerp(a.SkyTint, b.SkyTint, t),
            Haze = V.Lerp(a.Haze, b.Haze, t),
            Mist = V.Lerp(a.Mist, b.Mist, t),
            Light = float.Lerp(a.Light, b.Light, t),
            Ambient = float.Lerp(a.Ambient, b.Ambient, t),
            Direct = float.Lerp(a.Direct, b.Direct, t),
            AirDensity = float.Lerp(a.AirDensity, b.AirDensity, t),
            WaterReflection = float.Lerp(a.WaterReflection, b.WaterReflection, t),
            Rain = float.Lerp(a.Rain, b.Rain, t),
            Fog = float.Lerp(a.Fog, b.Fog, t),
            Night = float.Lerp(a.Night, b.Night, t),
            Exposure = float.Lerp(a.Exposure, b.Exposure, t),
            Contrast = float.Lerp(a.Contrast, b.Contrast, t),
            Saturation = float.Lerp(a.Saturation, b.Saturation, t),
            Bloom = float.Lerp(a.Bloom, b.Bloom, t),
            Threshold = float.Lerp(a.Threshold, b.Threshold, t),
        };
    }
}

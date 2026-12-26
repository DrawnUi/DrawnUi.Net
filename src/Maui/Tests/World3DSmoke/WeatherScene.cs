using System.Numerics;
using DrawnUi.Add3d;

/// <summary>
/// A street that goes from a dry evening to rain, then to a night with lamps: each step turns on effects the scene has
/// not drawn yet, which is what makes a weather change pause without PrepareState.
/// </summary>
static class WeatherScene
{
    public static readonly Camera3D Camera = new(new(1.5f, 2.1f, 11), new(0, 1.5f, -4), 52, .1f, 200);

    public static readonly string[] Names = ["dry", "rain", "night"];

    const int Houses = 14;

    static int _road, _walls, _windows, _car, _posts, _bulbs, _rain;

    public static void Build(World3DGl w)
    {
        _road = w.Add(Mesh3D.Cuboid(9.4f, .1f, 60), new(.075f, .08f, .09f), roughness: .55f, reflection: .9f);
        _walls = w.Add(Mesh3D.RoundedCuboid(3.2f, 5, 3.4f, .12f), new(.42f, .36f, .31f), Houses, roughness: .85f);
        _windows = w.Add(Mesh3D.Cuboid(.06f, .9f, .7f), new(.16f, .2f, .25f), Houses * 3, metallic: .1f, roughness: .12f);
        _car = w.Add(Mesh3D.RoundedCuboid(1.7f, .75f, 3.6f, .3f), new(.55f, .03f, .025f), metallic: .3f, roughness: .3f, coat: .9f);
        _posts = w.Add(Mesh3D.Cylinder(.06f, 3.6f), new(.05f, .055f, .06f), 6, metallic: .8f, roughness: .4f);
        _bulbs = w.Add(Mesh3D.Sphere(.16f), new(.9f, .85f, .7f), 6, roughness: .3f);
        _rain = w.AddRain(new(0, 0, 0), new Rain3D(Count: 4000));
        Apply(w, 0);
    }

    public static void Place(Matrix4x4[] all, float seconds)
    {
        all[_road] = Matrix4x4.CreateTranslation(0, -.05f, -12);
        for (var i = 0; i < Houses; i++)
        {
            var side = i % 2 == 0 ? -1 : 1;
            var z = 2 - i / 2 * 5f;
            all[_walls + i] = Matrix4x4.CreateTranslation(side * 6.2f, 2.5f, z);
            for (var k = 0; k < 3; k++)
                all[_windows + i * 3 + k] = Matrix4x4.CreateTranslation(side * 4.6f, 3.2f, z - 1.05f + k * 1.05f);
        }

        for (var i = 0; i < 6; i++)
        {
            var place = new Vector3(i % 2 == 0 ? -3.9f : 3.9f, 0, 4.5f - i / 2 * 8f);
            all[_posts + i] = Matrix4x4.CreateTranslation(place + new Vector3(0, 1.8f, 0));
            all[_bulbs + i] = Matrix4x4.CreateTranslation(place + new Vector3(0, 3.7f, 0));
        }

        all[_car] = Matrix4x4.CreateRotationY(.12f) * Matrix4x4.CreateTranslation(-1.2f + MathF.Sin(seconds) * .25f, .55f, 1.5f);
    }

    /// <summary>The whole state, always set the same way: on the world, or inside PrepareState.</summary>
    public static void Apply(World3DGl w, int state)
    {
        var rain = state >= 1;
        var night = state == 2;
        if (night)
            w.SetLighting(new(-.4f, .8f, .5f), new(.1f, .13f, .22f), new(.03f, .04f, .07f), new(.015f), new(.012f, .017f, .035f), 1024, 14);
        else if (rain)
            w.SetLighting(new(-.4f, .8f, .5f), new(.7f), new(.3f, .33f, .37f), new(.12f), new(.3f, .34f, .39f), 1024, 14);
        else
            w.SetLighting(new(-.7f, .45f, .5f), new(3.1f, 2.3f, 1.6f), new(.28f, .33f, .42f), new(.13f), new(.5f, .56f, .66f), 1024, 14);

        // a dry road mirrors nothing
        w.DisabledFeatures = rain ? WorldFeatures3D.None : WorldFeatures3D.Ssr;
        w.SetVolumetricFog(rain ? new VolumetricFog3D(Density: .018f, Distance: 60, Divisor: 3, Color: night ? new(.05f, .07f, .12f) : null, SunColor: night ? new(.08f, .1f, .16f) : null) : null);
        w.SetPostProcessing(night ? new PostProcessing3D(Bloom: .35f, Threshold: .75f, Contrast: 1.05f) : null);
        w.SetRainState(_rain, default, 0, rain ? 1 : 0);
        w.SetEmissive(_bulbs, new(1, .72f, .38f), night ? 2.2f : 0);
        w.SetEmissive(_windows, new(1, .6f, .25f), night ? .45f : 0);
        if (!night)
        {
            w.SetPointLights([]);
            return;
        }

        Span<PointLight3D> lamps = stackalloc PointLight3D[6];
        for (var i = 0; i < 6; i++)
            lamps[i] = new(new(i % 2 == 0 ? -3.6f : 3.6f, 3.5f, 4.5f - i / 2 * 8f), new(1, .7f, .4f), .9f, 7);
        w.SetPointLights(lamps);
    }

    /// <summary>Rain falls by the scene's time, so it is set in every frame.</summary>
    public static void Tick(World3DGl w, int state, float seconds) => w.SetRainState(_rain, default, seconds, state >= 1 ? 1 : 0);
}

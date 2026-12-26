using System.Numerics;
using DrawnUi.Add3d;

/// <summary>
/// Every effect in one scene: fog, reflections, shadow, motion and focus blur, bloom. The same as Rust's
/// examples/worldcheck, number for number, so the two engines can be compared: change both or none.
/// </summary>
static class CombinedScene
{
    public static readonly Camera3D Camera = new(new(.3f, 1.8f, 2.2f), Vector3.Zero, 45, .05f, 100);

    public static void Build(World3DGl w)
    {
        w.Add(Mesh3D.Cylinder(.94f, .1f), new(.46f, .49f, .52f), metallic: .94f, roughness: .08f, coat: .9f, reflection: 1);
        w.Add(Mesh3D.Cuboid(.05f, .09f, .72f), new(.95f, .07f, .01f));
        w.SetLighting(new(-1, .8f, .1f), new(3f), new(.22f), new(.09f), new(.1f, .21f, .35f), 512, 3);
        w.SetSurface(0, reflection: 1);
        w.SetReceiver(0, true, .8f);
        w.SetProbe([1], new(0, .05f, .52f), 2, 64, 2);
        w.SetPlane([1], .05f, 2);
        w.SetObjectMotion(1);
        w.SetShutter(.012f);
        w.SetPostProcessing(new PostProcessing3D(Bloom: .35f, Threshold: .7f, FocusDistance: 2.55f, FocusRange: .25f, BlurPixels: 4));
        w.SetVolumetricFog(new VolumetricFog3D(Density: .04f, Start: 0, Distance: 8, Scale: 2, Divisor: 3));
    }

    /// <summary>Where the hand is in this frame.</summary>
    public static Matrix4x4 Hand(int frame) => Matrix4x4.CreateTranslation(0, .20f, .34f) * Matrix4x4.CreateRotationY(frame * .022f);

    /// <summary>The scene's time in this frame, seconds.</summary>
    public static float Time(int frame) => frame / 60f;
}

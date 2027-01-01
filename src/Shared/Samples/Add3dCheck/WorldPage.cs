namespace PkgTest;

using System.Numerics;
using System.Text;
using DrawnUi.Add3d;

/// <summary>
/// The newer parts of World3D in one view, to compare a phone or a Mac with Windows. From left to right: two animated
/// characters from a GLB file, a glass ball in front of a red cube, a chrome ball that shows the sky picture.
/// On the ground lies a mark (red left, green right); yellow stars rise in front on the left, gray smoke in front on the right, lit from the sun side.
/// </summary>
public static class WorldPage
{
    static byte[] Png(int size, Func<int, int, SKColor> color)
    {
        using var bitmap = new SKBitmap(size, size, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                bitmap.SetPixel(x, y, color(x, y));
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    // A soft round spot; four points make it a star.
    static byte[] Spot(SKColor color, bool star) => Png(64, (x, y) =>
    {
        float u = Math.Abs(x - 31.5f) / 32, v = Math.Abs(y - 31.5f) / 32;
        float a = star ? (MathF.Sqrt(u) + MathF.Sqrt(v) < 1 ? 1 : 0) : Math.Clamp(1.2f - 1.2f * MathF.Sqrt(u * u + v * v), 0, 1);
        return color.WithAlpha((byte)(255 * a));
    });

    // A sky as a Radiance .hdr file: blue on top, orange at the horizon, brown ground, one bright sun.
    static byte[] Sky()
    {
        const int w = 128, h = 64;
        var file = new List<byte>(Encoding.ASCII.GetBytes($"#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y {h} +X {w}\n"));
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float t = y / (h / 2f);
                var c = t < 1 ? Vector3.Lerp(new(.08f, .25f, .9f), new(1.1f, .55f, .2f), t * t) : new Vector3(.16f, .1f, .06f);
                if (Vector2.Distance(new(x, y), new(80, 14)) < 3)
                    c = new(40, 34, 22);
                float top = Math.Max(c.X, Math.Max(c.Y, c.Z));
                int e = (int)MathF.Floor(MathF.Log2(top)) + 1;
                float scale = 256 / MathF.Pow(2, e);
                file.AddRange([(byte)Math.Min(255, c.X * scale), (byte)Math.Min(255, c.Y * scale), (byte)Math.Min(255, c.Z * scale), (byte)(e + 128)]);
            }
        }

        return file.ToArray();
    }

    public static SkiaControl Create()
    {
        var status = new SkiaLabel("starting") { TextColor = Colors.White, FontSize = 13, Margin = new Thickness(12, 0) };
        ImportedModel3D[] mobs = [];
        int floor = 0, cube = 0, glass = 0, chrome = 0, stars = 0, smoke = 0;
        string failed = null;
        void Build(World3DGl w)
        {
            try
            {
                w.SetLighting(new(-.5f, 1, .6f), new(1.6f), new(.12f), new(.06f), new(.1f, .17f, .26f), 1024, 6);
                floor = w.Add(Mesh3D.Cuboid(11, .1f, 7), new(.35f, .37f, .4f), roughness: .6f);
                cube = w.Add(Mesh3D.RoundedCuboid(.9f, .9f, .9f, .08f), new(.8f, .04f, .03f), roughness: .45f);
                glass = w.Add(Mesh3D.Sphere(.75f), new(.7f, .9f, 1), roughness: .05f, reflection: 1);
                w.SetMaterial(glass, new Vector4(.7f, .9f, 1, .15f));
                w.SetSurface(glass, reflection: 1, alphaBlend: true, castsShadow: false);
                w.SetGlass(glass);
                chrome = w.Add(Mesh3D.Sphere(.8f), new(.95f), metallic: 1, roughness: .05f, reflection: 1);
                w.SetSurface(chrome, reflection: 1);
                w.SetSky(w.AddSky(Sky()));
                int marks = w.AddMarks(200);
                w.SetMapFile(marks, World3DGl.Map.Base, Png(64, (x, y) => (x < 32 ? SKColors.Red : SKColors.Lime).WithAlpha((byte)(x is < 3 or > 60 || y is < 3 or > 60 ? 0 : 255))));
                w.SetSurface(marks);
                w.PlaceMark(marks, new(new(0, 0, 2.2f), -Vector3.UnitY, -Vector3.UnitZ, 3, 1), floor);
                stars = w.AddParticles(new(-1.5f, .1f, 1.8f), new(14, new(.5f, 0, .2f), new(0, 1.1f, 0), new(.15f, .2f, .1f), default, 2.4f, .35f, .2f, new(1, .85f, .1f, 1))
                {
                    Sheet = new ParticleSheet3D(w.AddPicture(Spot(SKColors.White, true)), 1, 1) { Rotation = 40, Spin = 60 },
                });
                smoke = w.AddParticles(new(1.5f, .1f, 1.8f), new(40, new(.2f, 0, .2f), new(0, .8f, 0), new(.2f, .15f, .2f), default, 3, .5f, 1.3f, new(.8f, .8f, .8f, .5f))
                {
                    Sheet = new ParticleSheet3D(w.AddPicture(Spot(SKColors.White, false)), 1, 1) { Rotation = 180, Spin = 20 },
                    WorldSpace = true,
                    Lit = 1,
                });
                mobs = w.ImportGlbCopies(Add3dGallery.Theme.Mob, 2);
                for (int i = 0; i < 2; i++)
                {
                    var player = mobs[i].Animator;
                    player.Play(player.Clip(i == 0 ? "CharacterArmature|Walk" : "CharacterArmature|Idle") ?? 0);
                }
            }
            catch (Exception e)
            {
                failed = e.Message;
                Console.WriteLine("CHECK2 build: " + e);
                throw;
            }
        }

        int frames = 0;
        float last = 0;
        World3DGl.FrameStats? stats = null;
        var world = new SkiaWorld3D
        {
            HorizontalOptions = LayoutOptions.Fill,
            HeightRequest = 420,
            Build = Build,
            Camera = new(new(0, 3.4f, 8.6f), new(0, .7f, 0), 45, .1f, 60),
        };
        world.Frame = (s, t) =>
        {
            s.Transforms[floor] = Matrix4x4.CreateTranslation(0, -.05f, 0);
            s.Transforms[cube] = Matrix4x4.CreateRotationY(.6f) * Matrix4x4.CreateTranslation(.2f, .45f, -1.3f);
            s.Transforms[glass] = Matrix4x4.CreateTranslation(.2f, .75f, .3f);
            s.Transforms[chrome] = Matrix4x4.CreateTranslation(2.1f, .8f, 0);
            for (int i = 0; i < mobs.Length; i++)
            {
                var (min, max) = mobs[i].Bounds;
                float scale = 1.3f / (max.Y - min.Y);
                s.Transforms[mobs[i].Root] = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(-3 + i * 1.5f, -min.Y * scale, 0);
            }

            s.World?.AdvanceAnimations(Math.Clamp(t - last, 0, .1f));
            last = t;
            s.World?.SetParticleState(stars, new(-1.5f, .1f, 1.8f), t);
            s.World?.SetParticleState(smoke, new(1.5f, .1f, 1.8f), t);
            Interlocked.Increment(ref frames);
            stats = s.World?.Stats;
        };

        async Task Report()
        {
            for (int i = 0; i < 20; i++)
            {
                await Task.Delay(1000);
                status.Text = $"World3D · {failed ?? (stats is { Batches: > 0 } ? "drawing" : "not drawn")} · {stats?.Batches} draws, {stats?.ShadowBatches} shadow draws, {frames} frames";
                Console.WriteLine("CHECK2 " + status.Text);
            }
        }

        _ = Report();
        return new SkiaStack
        {
            BackgroundColor = Colors.DarkSlateGray,
            VerticalOptions = LayoutOptions.Fill,
            Padding = new Thickness(0, 44, 0, 0),
            Children = { status, world.UpdateNonStop() },
        };
    }
}

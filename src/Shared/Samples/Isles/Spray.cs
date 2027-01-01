using System.Numerics;
using static System.MathF;

namespace Isles;

public sealed partial class IslesPage
{
    int mistLeft, mistRight, dropsLeft, dropsRight;

    void InstallSpray(World3DGl w)
    {
        int puffs = w.AddPicture(SplashSheet(true)), drops = w.AddPicture(SplashSheet(false));

        int Emit(int side, ParticleSystem3D system) => w.AddParticles(SprayOrigin(side), system with { Seed = (uint)(32 + side) }, boat);

        // White water the hull throws up: large soft pictures that grow and thin out.
        ParticleSystem3D Mist(int side) => new(Phone ? 40 : 130, new(.08f, .05f, 1.1f), new(side * 1.5f, 1.25f, 6.6f),
            new(.55f, .5f, 1.5f), new(0, -3.3f, 0), .72f, .16f, .9f, new(.8f, .95f, 1, .8f))
        {
            Sheet = new ParticleSheet3D(puffs, 2, 2)
            {
                Loops = 0,
                RandomStart = true,
                Rotation = 180,
                Spin = 70,
                FadeIn = .12f,
                FadeOut = .7f,
            },
            Lit = .5f,
            DepthFade = Phone ? 0 : .22f,
        };

        // Beads and strings of water that fly further out and fall back.
        ParticleSystem3D Drops(int side) => new(Phone ? 60 : 150, new(.1f, .04f, .65f), new(side * 2.9f, 2.1f, 7.6f),
            new(1.25f, 1.05f, 2.1f), new(0, -9.8f, 0), .62f, .13f, .34f, new(.84f, .96f, 1, .95f))
        {
            Sheet = new ParticleSheet3D(drops, 2, 2)
            {
                Loops = 0,
                RandomStart = true,
                Rotation = 180,
                Spin = 160,
                FadeIn = .05f,
                FadeOut = .35f,
            },
            Lit = .5f,
        };

        mistLeft = Emit(-1, Mist(-1));
        mistRight = Emit(1, Mist(1));
        dropsLeft = Emit(-1, Drops(-1));
        dropsRight = Emit(1, Drops(1));
    }

    static Vector3 SprayOrigin(int side) => new(side * 1.1f, .05f, .5f);

    /// <summary>More water at speed, and more on the side the hull leans into while it turns.</summary>
    void UpdateSpray(World3DGl w)
    {
        float force = Math.Clamp((speed - 3) / 15, .02f, 1) * (.3f + .7f * mood.Ambient);
        float Side(int side) => force * Math.Clamp(.75f - .45f * side * steer, .2f, 1);

        w.SetParticleState(mistLeft, SprayOrigin(-1), time, Side(-1));
        w.SetParticleState(mistRight, SprayOrigin(1), time, Side(1));
        w.SetParticleState(dropsLeft, SprayOrigin(-1), time, Side(-1));
        w.SetParticleState(dropsRight, SprayOrigin(1), time, Side(1));
    }

    /// <summary>Four different splashes on one picture, drawn once: clouds of fine spray, or beads and strings of water.</summary>
    static byte[] SplashSheet(bool mist)
    {
        const int cell = 128;
        using var surface = SKSurface.Create(new SKImageInfo(cell * 2, cell * 2, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        var rng = new Random(mist ? 7 : 19);
        using var paint = new SKPaint { IsAntialias = true };

        void Dot(float x, float y, float radius, float alpha, float soft)
        {
            paint.Color = SKColors.White.WithAlpha((byte)(255 * alpha));
            using var blur = soft > 0 ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, soft) : null;
            paint.MaskFilter = blur;
            canvas.DrawCircle(x, y, radius, paint);
            paint.MaskFilter = null;
        }

        for (int i = 0; i < 4; i++)
        {
            float cx = (i % 2 + .5f) * cell, cy = (i / 2 + .5f) * cell;
            (float X, float Y) Spot(float reach)
            {
                float angle = rng.NextSingle() * Tau, r = reach * Sqrt(rng.NextSingle());
                return (cx + Cos(angle) * r, cy + Sin(angle) * r);
            }

            if (mist)
            {
                for (int j = 0; j < 9; j++)
                {
                    var (x, y) = Spot(24);
                    Dot(x, y, 8 + 8 * rng.NextSingle(), .14f, 8);
                }

                for (int j = 0; j < 230; j++)
                {
                    var (x, y) = Spot(48);
                    Dot(x, y, .6f + 1.3f * rng.NextSingle(), .3f + .4f * rng.NextSingle(), .5f);
                }

                continue;
            }

            for (int j = 0; j < 34; j++)
            {
                var (x, y) = Spot(50);
                Dot(x, y, 1 + 3.6f * Pow(rng.NextSingle(), 3), .95f, .6f);
            }

            // Strings of water break into beads at their ends.
            for (int j = 0; j < 2; j++)
            {
                var (x, y) = Spot(40);
                float angle = rng.NextSingle() * Tau, bend = rng.NextSingle() - .5f;
                for (int k = 0; k < 16; k++)
                {
                    float t = k / 15f;
                    Dot(x, y, 2.2f * (1 - t) + .6f, .75f, .5f);
                    angle += bend * .16f;
                    x += Cos(angle) * 1.3f;
                    y += Sin(angle) * 1.3f;
                }
            }
        }

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}

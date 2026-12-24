using System.Numerics;
using System.Runtime.InteropServices;

namespace Add3dGallery;

// The Wet street screen: a World3D scene (SkiaWorld3D) with a switch per effect. The street lamps are spot lights whose
// beams show in the mist, neon signs and shop windows mirror in the wet road, banks of mist and steam meet the road, the
// posts and the fronts softly.
public partial class ShadersPage
{
    SkiaWorld3D _wet;
    // The mist fades over a long way: seen at eye height, the road runs almost along the view.
    const float WetFade = 4.5f, WetSteamFade = 0.8f;
    bool _wetSpots = true, _wetReflections = true, _wetProbe, _wetChanged, _wetFrozen;
    float _wetScale = 1;
    int _wetMirror = 1;
    float _wetFade = WetFade, _wetSteamFade = WetSteamFade;
    int _wetMist, _wetSteam;
    readonly List<Matrix4x4> _wetPlaces = new();

    /// <summary>Half the road's width, the house fronts' distance from the middle, the street's near and far ends.</summary>
    const float WetRoad = 3.6f, WetWall = 5.4f, WetNear = 8, WetFar = -52;
    const float WetLampY = 4.6f;

    // Street lamps, right and left in turn.
    static readonly (float Side, float Z)[] WetLamps = { (1, -5.5f), (-1, -12.5f), (1, -19.5f), (-1, -26.5f), (1, -33.5f) };

    // Neon signs that stand out from the fronts: where, the letters' height, the glow.
    static readonly (string Text, float Side, float Y, float Z, float Size, Vector3 Color)[] WetSigns =
    {
        ("HOTEL", -1, 4.1f, -4.5f, 0.38f, V(1, 0.05f, 0.2f)),
        ("BAR", 1, 3.9f, -3.6f, 0.46f, V(0.03f, 0.45f, 1)),
        ("CAFE", -1, 3.7f, -11.5f, 0.46f, V(1, 0.32f, 0.03f)),
        ("CINEMA", 1, 4.9f, -13, 0.44f, V(0.95f, 0.08f, 0.55f)),
        ("JAZZ", -1, 4.5f, -20, 0.55f, V(0.1f, 0.95f, 0.35f)),
    };

    /// <summary>The street's pictures, each decoded or drawn once.</summary>
    sealed class WetPictures
    {
        public readonly Texture3D Asphalt = Texture3D.Decode(Theme.Asphalt), AsphaltNormal = Texture3D.Decode(Theme.AsphaltNormal);
        public readonly (Texture3D Color, Texture3D Normal)[] Brick =
        {
            (Texture3D.Decode(Theme.BrickRed), Texture3D.Decode(Theme.BrickRedNormal)),
            (Texture3D.Decode(Theme.BrickDark), Texture3D.Decode(Theme.BrickDarkNormal)),
        };
        public readonly Texture3D Puddles = WetPuddles(), Mist = WetMistImage();
        public readonly Texture3D WarmRoom = WetRoom(new SKColor(255, 190, 110), 0), CoolRoom = WetRoom(new SKColor(140, 190, 255), 1);
        public readonly Texture3D Shop = WetShop(new SKColor(255, 176, 92), 3), Bar = WetShop(new SKColor(255, 116, 70), 8), Books = WetShop(new SKColor(255, 214, 150), 21);
    }

    /// <summary>Made on a background thread, kept for the app's life: a new GPU context builds the street again from them.</summary>
    static readonly Lazy<Task<WetPictures>> WetPicturesReady = new(() => Task.Run(() => new WetPictures()));

    static Matrix4x4 WetAt(float x, float y, float z) => Matrix4x4.CreateTranslation(x, y, z);

    /// <summary>On a house front, facing the road; <paramref name="side"/> -1 = left, 1 = right.</summary>
    static Matrix4x4 WetOnFront(float side, float y, float z) =>
        Matrix4x4.CreateRotationY(-side * MathF.PI / 2) * Matrix4x4.CreateTranslation(side * WetWall, y, z);

    /// <summary>Adds a mesh with its places; returns the first one's index.</summary>
    int WetAdd(World3DGl world, Mesh3D mesh, Vector3 color, IReadOnlyList<Matrix4x4> places, float metallic = 0, float roughness = 0.5f, float reflection = 0)
    {
        _wetPlaces.AddRange(places);
        return world.Add(mesh, color, places.Count, metallic, roughness, reflection: reflection);
    }

    void BuildWetStreet(World3DGl world, WetPictures pictures)
    {
        _wetPlaces.Clear();
        Matrix4x4[] here = { Matrix4x4.Identity };
        world.SetLighting(V(-0.3f, 0.9f, 0.35f), V(0.07f, 0.09f, 0.16f), V(0.055f, 0.07f, 0.12f), V(0.02f, 0.02f, 0.03f), V(0.008f, 0.012f, 0.028f));
        var length = WetNear - WetFar;

        // The road: asphalt, wet all over, with puddles that lie flat and mirror sharply.
        var road = WetAdd(world, new WetShape().Quad(V(-WetRoad, 0, WetNear), V(2 * WetRoad, 0, 0), V(0, 0, -length), 2.6f).Mesh(),
            V(0.2f, 0.21f, 0.235f), here, roughness: 0.5f, reflection: 0.95f);
        world.SetMap(road, World3DGl.Map.Base, pictures.Asphalt);
        world.SetMap(road, World3DGl.Map.Normal, pictures.AsphaltNormal);
        world.SetMap(road, World3DGl.Map.Wear, pictures.Puddles);
        world.SetWetness(road, 1, 0.08f, 0.45f, 0.92f, new Vector2(0.27f, 0.27f));
        world.SetReceiver(road, planar: true);

        // Pavements with a kerb.
        var paving = new WetShape();
        foreach (var side in new[] { -1f, 1f })
            paving.Box(V(side * (WetRoad + 1), 0.06f, (WetNear + WetFar) / 2), V(2, 0.16f, length), 1.9f);
        var pavement = WetAdd(world, paving.Mesh(), V(0.4f, 0.4f, 0.43f), here, roughness: 0.55f);
        world.SetMap(pavement, World3DGl.Map.Base, pictures.Asphalt);
        world.SetMap(pavement, World3DGl.Map.Normal, pictures.AsphaltNormal);

        BuildWetHouses(world, pictures, out var glass);

        // Lamps: a post, an arm over the road, a glowing head.
        var iron = V(0.02f, 0.022f, 0.027f);
        WetAdd(world, Mesh3D.Cylinder(0.065f, WetLampY), iron, WetLamps.Select(l => WetAt(l.Side * (WetRoad + 0.25f), WetLampY / 2, l.Z)).ToList(), metallic: 0.8f, roughness: 0.35f);
        WetAdd(world, Mesh3D.Cylinder(0.12f, 0.7f), iron, WetLamps.Select(l => WetAt(l.Side * (WetRoad + 0.25f), 0.45f, l.Z)).ToList(), metallic: 0.8f, roughness: 0.35f);
        WetAdd(world, Mesh3D.RoundedCuboid(1.5f, 0.09f, 0.09f, 0.04f), iron, WetLamps.Select(l => WetAt(l.Side * (WetRoad - 0.4f), WetLampY, l.Z)).ToList(), metallic: 0.8f, roughness: 0.35f);
        var heads = WetAdd(world, Mesh3D.RoundedCuboid(0.62f, 0.09f, 0.26f, 0.04f), V(0.2f, 0.18f, 0.15f), WetLamps.Select(l => WetAt(l.Side * (WetRoad - 1), WetLampY - 0.07f, l.Z)).ToList());
        world.SetEmissive(heads, V(1, 0.8f, 0.5f), 4);

        // Neon signs: a dark board on two arms, a tube around it, the letters.
        var mirrored = new List<int>(glass);
        mirrored.AddRange(Enumerable.Range(heads, WetLamps.Length));
        var lights = new List<PointLight3D>();
        foreach (var (text, side, y, z, size, color) in WetSigns)
        {
            var letters = WetLetters(text, size, out var width, out var height);
            float w = width + 0.36f, h = height + 0.34f;
            var at = V(side * (WetWall - 0.12f - w / 2), y, z);
            // each sign colors the front and the pavement around it
            lights.Add(new PointLight3D(at + V(0, -0.1f, 0.8f), color, 2.6f, 5.5f));
            WetAdd(world, Mesh3D.RoundedCuboid(w, h, 0.12f, 0.05f), V(0.012f, 0.012f, 0.018f), new[] { Matrix4x4.CreateTranslation(at) }, roughness: 0.35f);
            var ring = new WetShape();
            foreach (var up in new[] { -1f, 1f })
                ring.Box(V(0, up * (h / 2 - 0.06f), 0.08f), V(w - 0.12f, 0.028f, 0.03f), 1).Box(V(up * (w / 2 - 0.06f), 0, 0.08f), V(0.028f, h - 0.12f, 0.03f), 1);
            var tube = WetAdd(world, ring.Mesh(), color * 0.1f, new[] { Matrix4x4.CreateTranslation(at) });
            world.SetEmissive(tube, color, 1.3f);
            var glow = WetAdd(world, letters, color * 0.1f, new[] { Matrix4x4.CreateTranslation(at + V(0, 0, 0.09f)) });
            world.SetEmissive(glow, color, 2.2f);
            mirrored.Add(tube);
            mirrored.Add(glow);
        }

        // Banks of mist across the street: they cut the road, the kerbs, the posts and the fronts.
        _wetMist = WetAdd(world, new WetShape().Quad(V(-5.6f, 0, 0), V(11.2f, 0, 0), V(0, 2.1f, 0)).Mesh(), V(0.3f, 0.33f, 0.42f),
            new[] { WetAt(0, -0.35f, -25), WetAt(0.4f, -0.35f, -16), WetAt(-0.3f, -0.35f, -7.4f) }, roughness: 1);
        world.SetSurface(_wetMist, unlit: true, receivesShadow: false, castsShadow: false, alphaBlend: true, doubleSided: true);
        world.SetMap(_wetMist, World3DGl.Map.Base, pictures.Mist, false);

        // Steam from a grate by the left front: dense, against the wall and the pavement.
        WetAdd(world, Mesh3D.RoundedCuboid(0.9f, 0.04f, 0.7f, 0.015f), iron, new[] { WetAt(-4.7f, 0.15f, -7.2f) }, metallic: 0.9f, roughness: 0.4f);
        _wetSteam = world.AddParticles(V(-4.7f, 0.2f, -7.2f), new ParticleSystem3D(90, V(0.36f, 0.05f, 0.28f), V(0.14f, 0.7f, 0.08f),
            V(0.2f, 0.2f, 0.18f), V(0.07f, 0.03f, 0.02f), 4.2f, 0.6f, 2.8f, new Vector4(0.4f, 0.42f, 0.48f, 0.13f)));

        world.SetPointLights(lights.ToArray());
        world.SetPlane(mirrored.ToArray(), divisor: _wetMirror);
        if (_wetProbe)
        {
            // Where a reflection has nothing on the screen to show, the road takes the houses from this cube instead.
            // The signs and the lit panes stay out of it: they have their own mirror image.
            world.SetSurface(road, reflection: 1);
            world.SetReceiver(road, planar: true, probe: 1);
            world.SetProbe(Enumerable.Range(0, world.Count).Where(i => i != road && (i < _wetMist || i >= _wetMist + 3)).Except(mirrored).ToArray(),
                V(0, 1.4f, -6), 24, 128, 1);
        }
        world.SetVolumetricFog(new VolumetricFog3D(Density: 0.02f, HeightFalloff: 0.12f, Start: 0.5f, Color: V(0.035f, 0.045f, 0.085f), Distance: 60, LightScatter: 0.8f));
        world.SetPostProcessing(new PostProcessing3D(Bloom: 0.42f, Threshold: 0.72f));
        _wetChanged = true;
    }

    /// <summary>Both sides of the street: brick houses, their windows and shops. <paramref name="glass"/> = the lit panes, for the mirror.</summary>
    void BuildWetHouses(World3DGl world, WetPictures pictures, out List<int> glass)
    {
        Matrix4x4[] here = { Matrix4x4.Identity };
        const float house = 10;
        WetShape[] walls = { new(), new() };
        var trim = new WetShape();
        List<Matrix4x4> windows = new(), warm = new(), cool = new(), dark = new(), shops = new(), bars = new(), books = new();
        for (var i = 0; i < 12; i++)
        {
            var side = i % 2 == 0 ? -1f : 1f;
            var row = i / 2;
            var middle = WetNear - house * (row + 0.5f);
            var high = 10.5f + (i * 7 % 5) * 0.9f;
            // the houses stand a little in front of or behind each other, so each has its own edge
            var front = WetWall + (i * 3 % 4) * 0.05f;
            walls[(i + row) % 2].Box(V(side * (front + 1.5f), high / 2, middle), V(3, high, house - 0.02f), 2.2f);
            trim.Box(V(side * (front - 0.06f), high - 0.25f, middle), V(0.5f, 0.4f, house), 1)
                .Box(V(side * (front - 0.02f), 3.35f, middle), V(0.22f, 0.22f, house), 1)
                .Box(V(side * (front - 0.02f), 0.36f, middle), V(0.12f, 0.5f, house), 1);
            (i % 3 == 0 ? shops : i % 3 == 1 ? bars : books).Add(WetOnFront(side, 1.75f, middle));
            for (var floor = 0; floor < 3; floor++)
            for (var column = -1; column <= 1; column++)
            {
                var at = WetOnFront(side, 4.9f + floor * 2.5f, middle + column * 3);
                windows.Add(at);
                var pick = (i * 5 + floor * 7 + (column + 1) * 11) % 9;
                (pick is 0 or 4 ? warm : pick == 7 ? cool : dark).Add(at);
            }
        }

        for (var i = 0; i < 2; i++)
        {
            var wall = WetAdd(world, walls[i].Mesh(), i == 0 ? V(0.62f, 0.56f, 0.55f) : V(1, 0.95f, 0.95f), here, roughness: 0.62f);
            world.SetMap(wall, World3DGl.Map.Base, pictures.Brick[i].Color);
            world.SetMap(wall, World3DGl.Map.Normal, pictures.Brick[i].Normal);
        }
        WetAdd(world, trim.Mesh(), V(0.17f, 0.165f, 0.16f), here, roughness: 0.6f);

        // A window: frame, cross bars and a sill, standing out from the wall.
        var frame = new WetShape()
            .Box(V(0, 0.86f, 0.05f), V(1.42f, 0.12f, 0.2f), 1).Box(V(0, -0.88f, 0.09f), V(1.6f, 0.12f, 0.32f), 1)
            .Box(V(-0.64f, 0, 0.05f), V(0.1f, 1.7f, 0.16f), 1).Box(V(0.64f, 0, 0.05f), V(0.1f, 1.7f, 0.16f), 1)
            .Box(V(0, 0, 0.04f), V(0.05f, 1.7f, 0.1f), 1).Box(V(0, 0.2f, 0.04f), V(1.24f, 0.05f, 0.1f), 1);
        WetAdd(world, frame.Mesh(), V(0.13f, 0.13f, 0.135f), windows, roughness: 0.5f);
        var pane = new WetShape().Quad(V(-0.62f, -0.84f, 0.03f), V(1.24f, 0, 0), V(0, 1.68f, 0)).Mesh();
        WetAdd(world, pane, V(0.012f, 0.016f, 0.026f), dark, metallic: 0.2f, roughness: 0.12f);

        // A shop: a wooden front around one wide pane.
        var shopFront = new WetShape()
            .Box(V(0, 1.42f, 0.1f), V(6.7f, 0.42f, 0.34f), 1).Box(V(0, -1.32f, 0.06f), V(6.5f, 0.5f, 0.24f), 1)
            .Box(V(-3.2f, 0, 0.06f), V(0.24f, 2.6f, 0.26f), 1).Box(V(3.2f, 0, 0.06f), V(0.24f, 2.6f, 0.26f), 1)
            .Box(V(-1.06f, 0.05f, 0.05f), V(0.09f, 2.4f, 0.14f), 1).Box(V(1.06f, 0.05f, 0.05f), V(0.09f, 2.4f, 0.14f), 1);
        WetAdd(world, shopFront.Mesh(), V(0.03f, 0.045f, 0.05f), shops.Concat(bars).Concat(books).ToList(), roughness: 0.35f);
        var window = new WetShape().Quad(V(-3.1f, -1.1f, 0.04f), V(6.2f, 0, 0), V(0, 2.35f, 0)).Mesh();

        glass = new List<int>();
        AddLit(pane, warm, pictures.WarmRoom, 0.75f, glass);
        AddLit(pane, cool, pictures.CoolRoom, 0.55f, glass);
        AddLit(window, shops, pictures.Shop, 0.72f, glass);
        AddLit(window, bars, pictures.Bar, 0.7f, glass);
        AddLit(window, books, pictures.Books, 0.66f, glass);

        void AddLit(Mesh3D mesh, List<Matrix4x4> places, Texture3D light, float strength, List<int> mirrored)
        {
            var first = WetAdd(world, mesh, V(0.01f, 0.01f, 0.012f), places, roughness: 0.15f);
            world.SetMap(first, World3DGl.Map.Emissive, light, false);
            world.SetEmissive(first, Vector3.One, strength);
            mirrored.AddRange(Enumerable.Range(first, places.Count));
        }
    }

    /// <summary>Runs before each frame, where the world may be changed; the switches only leave a note.</summary>
    void WetStreetFrame(SkiaWorld3D view, float seconds)
    {
        if (!_wetChanged)
            return;
        _wetChanged = false;
        var world = view.World;
        world.SetSpotLights(_wetSpots
            ? WetLamps.Select(l => new SpotLight3D(V(l.Side * (WetRoad - 1), WetLampY - 0.14f, l.Z), Vector3.Normalize(V(-l.Side * 0.12f, -1, 0)), V(1, 0.74f, 0.44f),
                Intensity: 5, Range: 8.5f, InnerAngle: 5, OuterAngle: 40, FogScatter: 14)).ToArray()
            : []);
        world.SetDepthFade(_wetMist, _wetFade);
        world.SetParticleDepthFade(_wetSteam, _wetSteamFade);
        _wetPlaces.CopyTo(view.Transforms);
    }

    /// <summary>The page shows at once; the street is built in the first frame after its pictures are ready.</summary>
    static async void WetStreetWhenReady(ShadersPage page, SkiaWorld3D view)
    {
        try
        {
            var pictures = await WetPicturesReady.Value.ConfigureAwait(false);
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                view.Build = world => page.BuildWetStreet(world, pictures);
                try
                {
                    // the street's shaders are prepared while the page keeps drawing; the street shows when they are ready
                    await view.WarmUpAsync();
                }
                catch (Exception e)
                {
                    // the street still draws, building each shader when it is first needed
                    Super.Log($"[Wet street] shaders not prepared ahead: {e.Message}");
                }

                page._wetLoading.IsVisible = false;
                page._wetReady = true;
            });
        }
        catch (Exception e)
        {
            Super.Log($"[Wet street] {e}");
        }
    }

    /// <summary>For <see cref="PerfProbe"/>: the street has drawn.</summary>
    internal bool ProbeWetDrawn => _wetReady;

    bool _wetReady;
    SkiaLayer _wetLoading;

    /// <summary>A slow drift up and down the street at eye height.</summary>
    void WetStreetCamera(float seconds)
    {
        if (_wetFrozen)
            seconds = 6;
        _wet.SimulationTime = _wetFrozen ? seconds : null;
        float x = MathF.Sin(seconds * 0.13f), z = MathF.Sin(seconds * 0.09f);
        _wet.Camera = new Camera3D(V(0.5f + x * 0.9f, 1.55f, 5 - z * 1.6f), V(0.15f - x * 0.5f, 1.95f, -12), 56, 0.1f, 90);
        _wet.Update();
    }

    /// <summary>A sign's letters as one solid shape, centered.</summary>
    static Mesh3D WetLetters(string text, float height, out float width, out float tall)
    {
        using var font = new SKFont(SkiaFontManager.Instance.GetFont(Theme.Title) ?? SKTypeface.Default, 100);
        using var path = font.GetTextPath(text);
        var scale = height / path.Bounds.Height;
        path.Transform(SKMatrix.CreateScale(scale, scale));
        width = path.Bounds.Width;
        tall = path.Bounds.Height;
        return Mesh3D.Extrude(path, 0.05f);
    }

    /// <summary>Where the road is under water, in alpha: 0.35 = damp asphalt, 1 = a puddle. Repeats without a seam.</summary>
    static Texture3D WetPuddles()
    {
        const int size = 256;
        var random = new Random(5);
        var waves = Enumerable.Range(0, 14).Select(i => (X: random.Next(-5, 6), Y: random.Next(1, 6), Phase: random.NextSingle() * MathF.Tau)).ToArray();
        using var map = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var pixels = new SKColor[size * size];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var sum = 0f;
            foreach (var wave in waves)
                sum += MathF.Sin((wave.X * x + wave.Y * y) * MathF.Tau / size + wave.Phase) / (1 + 0.25f * (Math.Abs(wave.X) + wave.Y));
            var depth = Math.Clamp((sum - 0.1f) / 0.5f, 0, 1);
            pixels[y * size + x] = new SKColor(255, 255, 255, (byte)(255 * (0.35f + 0.65f * depth * depth * (3 - 2 * depth))));
        }
        map.Pixels = pixels;
        using var image = SKImage.FromBitmap(map);
        return Texture3D.FromImage(image);
    }

    static Texture3D WetDraw(int width, int height, Action<SKCanvas> draw)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        draw(surface.Canvas);
        using var image = surface.Snapshot();
        return Texture3D.FromImage(image);
    }

    /// <summary>A bank of mist: soft puffs, thick along the ground, gone at the top and the sides.</summary>
    static Texture3D WetMistImage() => WetDraw(512, 128, canvas =>
    {
        var random = new Random(11);
        for (var i = 0; i < 90; i++)
        {
            var x = 60 + random.NextSingle() * 392;
            var y = 118 - MathF.Pow(random.NextSingle(), 1.8f) * 78;
            var r = 22 + random.NextSingle() * 34;
            using var paint = new SKPaint();
            paint.Shader = SKShader.CreateRadialGradient(new SKPoint(0, 0), r, new[] { SKColors.White.WithAlpha(34), SKColors.White.WithAlpha(0) }, SKShaderTileMode.Clamp);
            canvas.Save();
            canvas.Translate(x, y);
            canvas.Scale(1.7f, 0.75f);
            canvas.DrawCircle(0, 0, r, paint);
            canvas.Restore();
        }
    });

    /// <summary>A lit room behind a window: the lamp's light on the wall and curtains at the sides.</summary>
    static Texture3D WetRoom(SKColor light, int seed) => WetDraw(128, 176, canvas =>
    {
        using var paint = new SKPaint { IsAntialias = true };
        paint.Shader = SKShader.CreateRadialGradient(new SKPoint(64, 58), 130, new[] { light, WetDim(light, 0.42f), WetDim(light, 0.14f) }, SKShaderTileMode.Clamp);
        canvas.DrawRect(0, 0, 128, 176, paint);
        paint.Shader = null;
        for (var i = 0; i < 9; i++)
        {
            paint.Color = WetDim(light, i % 2 == 0 ? 0.5f : 0.36f).WithAlpha(215);
            var w = seed == 0 ? 5 : 3.4f;
            canvas.DrawRect(i * w, 0, w, 176, paint);
            canvas.DrawRect(128 - (i + 1) * w, 0, w, 176, paint);
        }
    });

    /// <summary>A shop or bar behind its pane: shelves full of bottles and boxes, hanging lamps, a counter.</summary>
    static Texture3D WetShop(SKColor light, int seed) => WetDraw(512, 192, canvas =>
    {
        var random = new Random(seed);
        // a little out of focus behind the glass
        using var soft = SKImageFilter.CreateBlur(1.1f, 1.1f);
        using var layer = new SKPaint { ImageFilter = soft };
        canvas.SaveLayer(layer);
        using var paint = new SKPaint { IsAntialias = true };
        paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, 192), new[] { WetDim(light, 0.62f), WetDim(light, 0.36f), WetDim(light, 0.12f) }, SKShaderTileMode.Clamp);
        canvas.DrawRect(0, 0, 512, 192, paint);
        paint.Shader = null;
        for (var shelf = 0; shelf < 3; shelf++)
        {
            var y = 62 + shelf * 32;
            for (float x = 14; x < 498;)
            {
                var w = 4 + random.NextSingle() * 9;
                var h = 11 + random.NextSingle() * 15;
                paint.Color = SKColor.FromHsl(random.Next(8, 52) + (random.Next(7) == 0 ? 100 : 0), 35 + random.Next(30), 8 + random.Next(26));
                canvas.DrawRoundRect(x, y - h, w, h, 1.5f, 1.5f, paint);
                x += w + 1.5f + (random.Next(8) == 0 ? 16 : 0);
            }
            paint.Color = WetDim(light, 0.1f);
            canvas.DrawRect(8, y, 496, 3, paint);
        }
        paint.Color = WetDim(light, 0.05f);
        canvas.DrawRect(0, 150, 512, 42, paint);
        for (var i = 0; i < 5; i++)
        {
            var x = 52 + i * 102;
            paint.Shader = SKShader.CreateRadialGradient(new SKPoint(x, 30), 62, new[] { SKColors.White, light.WithAlpha(150), light.WithAlpha(0) }, new[] { 0, 0.16f, 1 }, SKShaderTileMode.Clamp);
            canvas.DrawCircle(x, 30, 62, paint);
            paint.Shader = null;
        }
        // people at the counter
        for (var i = 0; i < 3; i++)
        {
            var x = 70 + i * 160 + random.Next(70);
            paint.Color = new SKColor(10, 7, 8);
            canvas.DrawOval(x, 104, 9, 11, paint);
            canvas.DrawRoundRect(x - 19, 115, 38, 90, 15, 15, paint);
        }
        canvas.Restore();
    });

    static SKColor WetDim(SKColor color, float by) => new((byte)(color.Red * by), (byte)(color.Green * by), (byte)(color.Blue * by), 255);

    /// <summary>Flat faces and boxes joined into one mesh; an image repeats every so many units, or covers a face once.</summary>
    sealed class WetShape
    {
        readonly List<Vector3> _positions = new(), _normals = new();
        readonly List<Vector2> _uvs = new();
        readonly List<uint> _indices = new();

        /// <summary>From its bottom left corner along <paramref name="right"/> and <paramref name="up"/>; <paramref name="tile"/> 0 = the image once.</summary>
        // `in`: see Mesh3D.Quad (dotnet/runtime#135197)
        public WetShape Quad(in Vector3 corner, in Vector3 right, in Vector3 up, float tile = 0)
        {
            var first = (uint)_positions.Count;
            var normal = Vector3.Normalize(Vector3.Cross(right, up));
            float w = tile > 0 ? right.Length() / tile : 1, h = tile > 0 ? up.Length() / tile : 1;
            _positions.AddRange(new[] { corner, corner + right, corner + right + up, corner + up });
            _normals.AddRange(new[] { normal, normal, normal, normal });
            _uvs.AddRange(new[] { new Vector2(0, h), new Vector2(w, h), new Vector2(w, 0), new Vector2(0, 0) });
            _indices.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
            return this;
        }

        public WetShape Box(in Vector3 center, in Vector3 size, float tile)
        {
            Vector3 x = new(size.X, 0, 0), y = new(0, size.Y, 0), z = new(0, 0, size.Z);
            var low = center - size / 2;
            return Quad(low + z, x, y, tile).Quad(low + x, -x, y, tile)
                .Quad(low + x + z, -z, y, tile).Quad(low, z, y, tile)
                .Quad(low + y + z, x, -z, tile);
        }

        public Mesh3D Mesh() => Mesh3D.FromIndexed(CollectionsMarshal.AsSpan(_positions), CollectionsMarshal.AsSpan(_normals),
            CollectionsMarshal.AsSpan(_indices), CollectionsMarshal.AsSpan(_uvs));
    }

    /// <summary>For <see cref="PerfProbe"/>: the screen built with these settings, <c>spots=0,fade=0.3,steam=0,ssr=0,probe=1,mirror=2,scale=40,freeze=1,seconds=60</c> (any part;
    /// ssr = screen reflections, probe = a reflection cube where those have no data (off by default), mirror = the signs' mirror image at 1/2 of the size, scale = the 3D at that percent of the full size;
    /// freeze holds the camera, the mist and the steam still, so two captures differ only by a setting).</summary>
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
                case "ssr": _wetReflections = value > 0; break;
                case "probe": _wetProbe = value > 0; break;
                case "mirror": _wetMirror = (int)value; break;
                case "scale": _wetScale = value / 100; break;
                case "seconds": PerfProbe.MeasureSeconds = value; break;
                case "freeze": _wetFrozen = value > 0; break;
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
        Sized(new SkiaLayer
        {
            HeightRequest = 520,
            Children =
            {
                WetStreetView(),
                // over the 3D view, which stays drawn under it while its shaders are prepared
                GalleryPage.Loading("Loading the street…").WithVisibility(true).Assign(out _wetLoading),
            }
        }, 0.55f, 340, 520),
        Switches(
            WetToggle("Spot lights", _wetSpots, on => _wetSpots = on),
            WetToggle("Soft edges", _wetFade > 0, on => (_wetFade, _wetSteamFade) = on ? (WetFade, WetSteamFade) : (0, 0))),
        "Lamp beams show in the mist, wet asphalt mirrors the signs, mist and steam meet the ground softly.");

    SkiaControl WetStreetView() =>
        new SkiaWorld3D
        {
            Frame = WetStreetFrame,
            ScreenReflections = _wetReflections,
            // a start option can hold the 3D at a part of the full size
            AdaptiveResolution = _wetScale < 1,
            MinimumScale = _wetScale,
            MaximumScale = _wetScale,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
        }.View3D("A wet street at night, lamp beams in the mist, neon signs mirrored in the road and steam rising from a grate").Assign(out _wet).Adapt(view => WetStreetWhenReady(this, view));
}

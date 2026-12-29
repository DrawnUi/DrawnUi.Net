using System.Numerics;

namespace Add3dGallery;

// The Studio, Street, Glow, Motion and Crowd screens (ports of the Rust example's studio.rs, street.rs, glow.rs, motion.rs and crowd.rs).
public partial class ShadersPage
{
    /// <summary>A file from <see cref="Files"/>; null when it could not be read (the screen stays as it was).</summary>
    static async Task<byte[]> Fetch(string file)
    {
        try
        {
            using var stream = await SkiaImageManager.OpenStreamAsync(Files + file);
            if (stream == null)
            {
                Console.WriteLine($"[Scenes] {file}: not loaded ({Files + file} gave no data)");
                return null;
            }
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            return copy.ToArray();
        }
        catch (Exception e)
        {
            Console.WriteLine($"[Scenes] {file}: {e.Message}");
            return null;
        }
    }

    /// <summary>A dark studio backdrop, top to bottom.</summary>
    static SkiaGradient Backdrop(Color top, Color bottom) => Sky([top, bottom], [0, 1]);

    /// <summary>A row of choices, one of them on: gold while on.</summary>
    static SkiaWrap Choices(string[] captions, int on, Action<int> apply, double width = 140) =>
        Choices(captions, on, apply, width, out _);

    static SkiaWrap Choices(string[] captions, int on, Action<int> apply, double width, out Action<int> select)
    {
        var buttons = new Button3D[captions.Length];
        select = Pick;
        void Pick(int index)
        {
            for (var i = 0; i < buttons.Length; i++)
            {
                buttons[i].Fill = i == index ? Theme.Accent : Theme.Quiet;
                buttons[i].AccessibilityIsPressed = i == index;
            }
            apply(index);
        }
        return Switches(captions.Select((c, i) => (SkiaControl)new Button3D(c, i == on ? Theme.Accent : Theme.Quiet, width) { AccessibilityIsPressed = i == on }
            .Assign(out buttons[i]).OnTapped(_ => Pick(i))).ToArray());
    }

    #region Studio

    SkiaModel3D _spheres, _vase;
    readonly EnvironmentImage[] _panoramas = new EnvironmentImage[2];
    int _panorama = 1;

    static Model3D Spheres()
    {
        var m = new Model3D();
        for (var i = 0; i < 5; i++)
        {
            var rough = i / 4f;
            var x = (i - 2) * 1.2f;
            m = m.Part($"paint{i}", Mesh3D.Sphere(0.5f), Color.FromRgb(200, 40, 40)).Surface(0, rough).At(x, 0.6f, 0)
                .Part($"gold{i}", Mesh3D.Sphere(0.5f), Color.FromRgb(255, 196, 86)).Surface(1, rough).At(x, -0.6f, 0);
        }
        return m;
    }

    /// <summary>The chosen panorama on both models (none while its file is on its way).</summary>
    void ApplyPanorama()
    {
        var image = _panorama > 0 ? _panoramas[_panorama - 1] : null;
        Environment3D? env = image == null ? null : new Environment3D(image, Background: true);
        _spheres.Environment = env;
        _vase.Environment = env;
    }

    SkiaLayout StudioScreen()
    {
        // Poly Haven (CC0) panoramas, 1k wide: plenty for reflections on a phone, read off the UI thread.
        string[] files = { "studio-e7cfda5f4e.hdr", "outdoor-fd94c84997.hdr" };
        for (var k = 0; k < files.Length; k++)
        {
            var at = k;
            _ = Task.Run(async () =>
            {
                if (await Fetch(files[at]) is not { } bytes)
                    return;
                var image = EnvironmentImage.FromHdr(bytes, 1024);
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    _panoramas[at] = image;
                    ApplyPanorama();
                });
            });
        }
        return Screen("Environment",
            Tiles(780,
                    new SkiaStack
                    {
                        WidthRequest = 460, Spacing = 6, HorizontalOptions = LayoutOptions.Center,
                        Children =
                        {
                            new SkiaModel3D(Spheres())
                            {
                                Camera = new Camera3D(V(0, 0, 7.4f), Vector3.Zero, 40, 0.1f, 100),
                                ToneMapping = ToneMapping.AcesFilmic,
                                WidthRequest = 460, HeightRequest = 280,
                                FillGradient = Backdrop(Color.FromRgb(30, 34, 52), Color.FromRgb(64, 70, 96)),
                            }.View3D("Two rows of spheres, red paint above and gold below, from polished on the left to matte on the right").Assign(out _spheres),
                            Caption("Polished to matte, left to right: red paint above, gold below."),
                        }
                    },
                    new SkiaStack
                    {
                        WidthRequest = 300, Spacing = 6, HorizontalOptions = LayoutOptions.Center,
                        Children =
                        {
                            new SkiaModel3D
                            {
                                Source = Files + "brass_vase-95f95e10af.glb",
                                ToneMapping = ToneMapping.AcesFilmic,
                                AutoRotate = 20,
                                WidthRequest = 300, HeightRequest = 280,
                                FillGradient = Backdrop(Color.FromRgb(30, 34, 52), Color.FromRgb(64, 70, 96)),
                            }.View3D("A brass vase turning slowly").Assign(out _vase),
                            Caption("Brass vase, Poly Haven (CC0)."),
                        }
                    }),
            Choices(["Lights only", "Studio", "Sky"], _panorama, i =>
            {
                _panorama = i;
                ApplyPanorama();
            }, 104),
            "The panorama lights the models from all around; polished parts mirror it.");
    }

    #endregion

    #region Street

    SkiaModel3D _street;
    static readonly Color[] LanternColors = { Color.FromRgb(255, 176, 92), Color.FromRgb(90, 200, 255), Color.FromRgb(255, 96, 200), Color.FromRgb(150, 255, 120) };
    const float StreetTile = 2, BulbY = 2.8f, BulbR = 0.22f, SideZ = 3.3f;
    const int Along = 14, Across = 4, PerSide = 12;

    /// <summary>The street's box: x and z from the tiles, y from under the tiles to the top of the balls.</summary>
    static (Vector3 Lo, Vector3 Hi) StreetBounds() => (V(-Along * StreetTile / 2, -0.2f, -Across * StreetTile / 2), V(Along * StreetTile / 2, BulbY + BulbR, Across * StreetTile / 2));

    /// <summary>A point of the street in the lights' space: the model framed in radius 1 around its middle, x right, y toward its front, z up.</summary>
    static Vector3 StreetLightAt(float x, float y, float z)
    {
        var (lo, hi) = StreetBounds();
        var mid = (lo + hi) / 2;
        var radius = (hi - lo).Length() / 2;
        return V((x - mid.X) / radius, (z - mid.Z) / radius, (y - mid.Y) / radius);
    }

    static (float X, float Z, Color Color) Lantern(int i)
    {
        int side = i / PerSide, k = i % PerSide;
        return (-12.1f + k * 2.2f + side * 1.1f, side == 0 ? -SideZ : SideZ, LanternColors[(k + side) % LanternColors.Length]);
    }

    /// <summary>The night: sky, a dim moon and every lantern's light, or only the first 8 lights.</summary>
    static Light[] StreetLights(bool all)
    {
        var (lo, hi) = StreetBounds();
        var radius = (hi - lo).Length() / 2;
        var lights = new List<Light>
        {
            Light.Sky(Color.FromRgb(26, 30, 56), Color.FromRgb(16, 14, 20)),
            Light.Directional(V(-0.3f, -0.4f, -0.8f), Color.FromRgb(140, 160, 220), 0.25f),
        };
        lights.AddRange(Enumerable.Range(0, PerSide * 2).Select(i =>
        {
            var (x, z, color) = Lantern(i);
            return Light.Point(StreetLightAt(x, BulbY, z), color, 6, 5 / radius);
        }));
        return (all ? lights : lights.Take(1 + 8)).ToArray();
    }

    static Model3D Street()
    {
        var m = new Model3D();
        // Many small tiles: each takes the lanterns nearest to it.
        for (var a = 0; a < Along; a++)
            for (var c = 0; c < Across; c++)
            {
                var road = c is 1 or 2;
                m = m.Part($"tile{a}_{c}", Mesh3D.RoundedCuboid(StreetTile - 0.04f, 0.2f, StreetTile - 0.04f, 0.03f), road ? Color.FromRgb(52, 52, 58) : Color.FromRgb(98, 94, 100))
                    .At((a + 0.5f) * StreetTile - Along * StreetTile / 2, -0.1f, (c + 0.5f) * StreetTile - Across * StreetTile / 2);
            }
        for (var i = 0; i < PerSide * 2; i++)
        {
            var (x, z, color) = Lantern(i);
            m = m.Part($"post{i}", Mesh3D.Cylinder(0.07f, BulbY - 0.15f), Color.FromRgb(36, 34, 40)).At(x, (BulbY - 0.15f) / 2, z)
                .Part($"bulb{i}", Mesh3D.Sphere(BulbR), color).Emissive(color, 5).At(x, BulbY, z);
        }
        return m;
    }

    /// <summary>A slow drive along the street, a little above it.</summary>
    void StreetCamera(float seconds)
    {
        var x = MathF.Sin(seconds * 0.12f) * 7;
        _street.Camera = new Camera3D(V(x - 6, 4.2f, 9.5f), V(x + 2, 0.8f, 0), 50, 0.1f, 100);
    }

    SkiaLayout StreetScreen() => Screen("Many lights",
        Sized(new SkiaModel3D(Street())
        {
            Lights = StreetLights(true),
            ToneMapping = ToneMapping.AcesFilmic,
            Bloom = new Bloom(0.9f, 0.3f, 1),
            HorizontalOptions = LayoutOptions.Fill,
            HeightRequest = 460,
            FillGradient = Backdrop(Color.FromRgb(8, 10, 24), Color.FromRgb(24, 26, 48)),
        }.View3D("A night street with 24 colored lanterns, each lighting the paving around it").Assign(out _street), 0.5f, 320, 460),
        Choices(["All 24 lights", "First 8 only"], 0, i => _street.Lights = StreetLights(i == 0)),
        "Each surface is lit by the 8 lights nearest to it, out of any number.");

    #endregion

    #region Glow

    SkiaModel3D _square;
    static readonly Color Warm = Color.FromRgb(255, 176, 92), Cool = Color.FromRgb(110, 200, 255);
    static readonly (float X, float Z)[] Lamps = { (-5, -3.5f), (5, -3.5f), (-5, 3.5f), (5, 3.5f), (0, -4.2f) };
    const float LampY = 2.55f, BrazierX = 2.8f, BrazierZ = 2.4f;

    /// <summary>A point of the square in the lights' space (the square's box: 14 x 3.3 x 10, its middle 1.35 up).</summary>
    static Vector3 SquareLightAt(float x, float y, float z) => V(x / 8.76f, z / 8.76f, (y - 1.35f) / 8.76f);

    static Light[] SquareLights()
    {
        var lights = new List<Light>
        {
            Light.Sky(Color.FromRgb(34, 40, 70), Color.FromRgb(20, 18, 24)),
            Light.Directional(V(-0.4f, -0.3f, -0.8f), Color.FromRgb(150, 170, 230), 0.35f),
        };
        lights.AddRange(Lamps.Select(l => Light.Point(SquareLightAt(l.X, LampY, l.Z), Warm, 3, 0.6f)));
        lights.Add(Light.Point(SquareLightAt(BrazierX, 1.3f, BrazierZ), Color.FromRgb(255, 120, 40), 2.2f, 0.5f));
        return lights.ToArray();
    }

    /// <summary>Off, a tight glow, a wide haze.</summary>
    static Bloom? GlowBloom(int index) => index switch
    {
        1 => new Bloom(1, 0.2f, 1),
        2 => new Bloom(1.4f, 0.85f, 0.8f),
        _ => null,
    };

    static Model3D Square()
    {
        Color stone = Color.FromRgb(92, 88, 96), iron = Color.FromRgb(40, 38, 44);
        var m = new Model3D().Part("ground", Mesh3D.RoundedCuboid(14, 0.3f, 10, 0.08f), stone).At(0, -0.15f, 0);
        for (var i = 0; i < Lamps.Length; i++)
            m = m.Part($"post{i}", Mesh3D.Cylinder(0.09f, 2.4f), iron).At(Lamps[i].X, 1.2f, Lamps[i].Z)
                .Part($"lamp{i}", Mesh3D.Sphere(0.26f), Warm).Emissive(Warm, 6).At(Lamps[i].X, LampY, Lamps[i].Z);
        m = m.Part("plinth", Mesh3D.RoundedCuboid(1.6f, 0.5f, 1.6f, 0.06f), stone).At(0, 0.25f, 0)
            .Part("ring", Mesh3D.Torus(1.1f, 0.07f), Cool).Emissive(Cool, 4).Turned(90, 0, 0).At(0, 1.75f, 0);
        // Crates catching the light, never glowing themselves.
        var crates = new[] { (-2.6f, 2.2f, 15f), (-3.4f, 1.4f, -10f), (3f, -1.8f, 30f) };
        for (var i = 0; i < crates.Length; i++)
            m = m.Part($"crate{i}", Mesh3D.RoundedCuboid(0.8f, 0.8f, 0.8f, 0.05f), Color.FromRgb(120, 86, 58)).Turned(0, crates[i].Item3, 0).At(crates[i].Item1, 0.4f, crates[i].Item2);
        // The brazier's bowl; its fire is particles.
        return m.Part("bowl", Mesh3D.Cylinder(0.45f, 0.35f), iron).At(BrazierX, 0.55f, BrazierZ).Part("leg", Mesh3D.Cylinder(0.08f, 0.4f), iron).At(BrazierX, 0.2f, BrazierZ);
    }

    void GlowCamera(float seconds)
    {
        var (s, c) = MathF.SinCos(0.6f + seconds * 0.08f);
        _square.Camera = new Camera3D(V(c * 11, 5.2f, s * 11), V(0, 1.2f, 0), 45, 0.1f, 100);
    }

    SkiaLayout GlowScreen() => Screen("Glow",
        Sized(new SkiaModel3D(Square())
        {
            Lights = SquareLights(),
            ToneMapping = ToneMapping.AcesFilmic,
            Bloom = GlowBloom(1),
            // The flames, and their smoke rising over them: two kinds on one control.
            Particles = Particles3D.Fire(300).Area(V(BrazierX - 0.35f, 0.7f, BrazierZ - 0.35f), V(BrazierX + 0.35f, 1.9f, BrazierZ + 0.35f)).Size(0.22f)
                .And(Particles3D.Smoke(90).Area(V(BrazierX - 0.3f, 1.6f, BrazierZ - 0.3f), V(BrazierX + 0.3f, 3.6f, BrazierZ + 0.3f)).Size(0.5f).Speed(0.5f).Wind(0.15f, 0)),
            HorizontalOptions = LayoutOptions.Fill,
            HeightRequest = 560,
            FillGradient = Backdrop(Color.FromRgb(10, 12, 28), Color.FromRgb(28, 30, 54)),
        }.View3D("A night square with glowing lanterns, a glowing ring and a burning brazier").Assign(out _square), 0.6f, 380, 560),
        Choices(["No bloom", "Tight", "Wide"], 1, i => _square.Bloom = GlowBloom(i), 104),
        "Emissive parts brighter than white and fire, drawn in half float; bloom adds their glow before ACES tone mapping.");

    #endregion

    #region Motion

    SkiaModel3D _motion;
    static readonly Color[] Balls = { Color.FromRgb(240, 90, 80), Color.FromRgb(250, 170, 60), Color.FromRgb(240, 220, 80), Color.FromRgb(90, 200, 120), Color.FromRgb(80, 160, 240), Color.FromRgb(170, 110, 230) };
    const float Track = 3.2f, BallSize = 0.35f, Lap = 1.4f, FanTurn = 0.35f;

    static Vector2 BallAt(int i, float seconds)
    {
        var (s, c) = MathF.SinCos((seconds / Lap + i / (float)Balls.Length) * MathF.Tau);
        return new Vector2(c * Track, s * Track);
    }

    static Model3D Race()
    {
        var steel = Color.FromRgb(180, 184, 196);
        var m = new Model3D().Part("floor", Mesh3D.RoundedCuboid(9, 0.2f, 9, 0.05f), Color.FromRgb(70, 74, 84)).At(0, -0.1f, 0)
            .Part("post", Mesh3D.Cylinder(0.08f, 1.4f), steel).At(0, 0.7f, 0)
            // The fan: two blades crossed on a hub that turns.
            .Part("hub", Mesh3D.Cylinder(0.16f, 0.12f), steel).At(0, 1.45f, 0);
        foreach (var (k, angle) in new[] { (0, 0f), (1, 90f) })
            m = m.Part($"blade{k}", Mesh3D.RoundedCuboid(2.6f, 0.06f, 0.32f, 0.03f), steel).Turned(0, angle, 0).Inside("hub");
        for (var i = 0; i < Balls.Length; i++)
        {
            var at = BallAt(i, 0);
            m = m.Part($"ball{i}", Mesh3D.Sphere(BallSize), Balls[i]).At(at.X, BallSize, at.Y);
        }
        return m;
    }

    void MotionFrame(float seconds)
    {
        for (var i = 0; i < Balls.Length; i++)
        {
            var at = BallAt(i, seconds);
            _motion.SetNodeTranslation($"ball{i}", at.X, BallSize, at.Y);
        }
        _motion.SetNodeRotation("hub", 0, seconds / FanTurn * 360 % 360, 0);
    }

    SkiaLayout MotionScreen() => Screen("Motion blur",
        Sized(new SkiaModel3D(Race())
        {
            Camera = new Camera3D(V(0, 6.5f, 8.5f), V(0, 0.4f, 0), 45, 0.1f, 100),
            ToneMapping = ToneMapping.AcesFilmic,
            Shadows = true,
            MotionBlur = new MotionBlur(),
            HorizontalOptions = LayoutOptions.Fill,
            HeightRequest = 460,
            FillGradient = Backdrop(Color.FromRgb(30, 34, 52), Color.FromRgb(64, 70, 96)),
        }.View3D("Six colored balls racing around a track and a spinning fan, with motion blur on or off").Assign(out _motion), 0.5f, 320, 460),
        Choices(["Blur off", "Blur on"], 1, i => _motion.MotionBlur = i == 1 ? new MotionBlur() : null),
        "Moving parts are smeared along their path between frames; the floor stays sharp.");

    #endregion

    #region Crowd

    SkiaScene3D _crowd;
    static readonly Vector2 Yard = new(1000, 520);
    static readonly int[] Counts = { 500, 2000, 5000, 10000 };
    const float Pan = 24;
    /// <summary>Barrel tints over the file's blue paint: as painted, faded, darker, rusty, sun-bleached.</summary>
    static readonly Color[] Tints = { Colors.White, Color.FromRgb(226, 230, 236), Color.FromRgb(170, 176, 190), Color.FromRgb(236, 206, 180), Color.FromRgb(214, 234, 255) };

    enum CrowdMode { Instanced, Automatic, Individual }
    CrowdMode _crowdMode;
    Action<int> _chooseMode, _chooseCount;
    int _crowdAsked = 2000, _crowdShown;
    (string Name, float X, float Y)[] _individual = [];

    internal void ProbeCrowd(string mode)
    {
        _chooseCount(Array.IndexOf(Counts, 5000));
        _chooseMode((int)(mode switch
        {
            "crowd-individual" => CrowdMode.Individual,
            "crowd-auto" => CrowdMode.Automatic,
            _ => CrowdMode.Instanced,
        }));
    }

    bool _barrelReady;
    InstancedMesh3D _barrels;
    float _pan;
    float _crowdLast = -1;
    uint _seed = 0x9E3779B9;

    float Random01()
    {
        _seed ^= _seed << 13;
        _seed ^= _seed >> 17;
        _seed ^= _seed << 5;
        return _seed / (float)uint.MaxValue;
    }

    /// <summary>Barrels across, a cell's side, and the width they pan over (the yard plus one cell).</summary>
    static (int Across, float Cell, float Span) Grid(int count)
    {
        var across = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(count * Yard.X / Yard.Y)));
        var cell = Yard.X / across;
        return (across, cell, Yard.X + cell);
    }

    /// <summary>Fills the yard once the model is here, then pans it every frame.</summary>
    void CrowdFrame(float seconds)
    {
        var dt = _crowdLast < 0 ? 0 : MathF.Min(seconds - _crowdLast, 0.1f);
        _crowdLast = seconds;
        if (!_barrelReady)
            return;
        var count = _crowdAsked;
        if (_crowdShown != count)
        {
            _seed = 0x9E3779B9;
            _crowd.ClearObjects();
            _crowd.AutoInstance = _crowdMode != CrowdMode.Individual;
            var copies = new MeshInstance3D[count];
            var (across, cell, span) = Grid(count);
            var step = span / across;
            for (var i = 0; i < count; i++)
            {
                var x = i % across * step + step * ((Random01() - 0.5f) * 0.3f) - cell * 0.5f;
                var y = i / across * cell + cell * (0.7f + (Random01() - 0.5f) * 0.3f);
                copies[i] = new(x, y, cell * 0.95f, Random01() * 360, Tints[(int)(Random01() * Tints.Length) % Tints.Length]);
            }
            if (_crowdMode == CrowdMode.Instanced)
            {
                _individual = [];
                _barrels = _crowd.AddInstances("yard", "barrel", copies);
            }
            else
            {
                _barrels = null;
                _individual = new (string, float, float)[count];
                for (int i = 0; i < count; i++)
                {
                    var b = copies[i];
                    var name = $"b{i}";
                    _crowd.Add(name, "barrel", b.X, b.Y, b.Size);
                    _crowd.SetFacing(name, b.Facing);
                    _crowd.SetMaterialColor(name, "barrel_03", b.Color);
                    _individual[i] = (name, b.X, b.Y);
                }
            }
            _pan = 0;
            _crowdShown = count;
        }
        var (_, cellSize, spanWidth) = Grid(count);
        _pan = (_pan + Pan * dt) % spanWidth;
        var left = -cellSize * 0.5f;
        if (_barrels != null)
            _barrels.PanX(_pan, left, spanWidth);
        else
            foreach (var (name, x, y) in _individual)
            {
                var at = x + _pan;
                _crowd.SetPosition(name, at - spanWidth * MathF.Floor((at - left) / spanWidth), y);
            }
    }

    SkiaLayout CrowdScreen()
    {
        _ = Task.Run(async () =>
        {
            if (await Fetch("barrel-ac47c9c9a3.glb") is not { } bytes)
                return;
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    _crowd.Model("barrel", bytes);
                    await _crowd.PrepareLevelsAsync("barrel");
                    _barrelReady = true;
                }
                catch (Exception e)
                {
                    Console.WriteLine($"[Scenes] barrel preparation failed: {e.Message}");
                }
            });
        });
        return Screen("Crowd",
            Fitted(Yard.X, Yard.Y,
                new SkiaScene3D
                {
                    Tilt = 52,
                    Shadows = true,
                    ToneMapping = ToneMapping.AcesFilmic,
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill,
                    FillGradient = Backdrop(Color.FromRgb(72, 74, 78), Color.FromRgb(112, 114, 116)),
                }.View3D("A yard full of steel barrels, panning slowly").Assign(out _crowd)),
            new SkiaStack
            {
                Spacing = 8,
                HorizontalOptions = LayoutOptions.Center,
                Children =
                {
                    Choices(["Instanced", "Auto", "Individual"], 0, i =>
                    {
                        _crowdMode = (CrowdMode)i;
                        _crowdShown = 0;
                    }, 94, out _chooseMode),
                    Choices(Counts.Select(c => c.ToString()).ToArray(), 1, i => _crowdAsked = Counts[i], 68, out _chooseCount),
                    Toggle("Ambient occlusion", false, on => _crowd.AmbientOcclusion = on ? new AmbientOcclusion(0.02f, 1.2f) : null, 190).CenterX(),
                }
            },
            "Instanced uses one GPU buffer. Auto groups separate objects. Individual draws each barrel separately. Steel barrel by Poly Haven (CC0).");
    }

    #endregion
}

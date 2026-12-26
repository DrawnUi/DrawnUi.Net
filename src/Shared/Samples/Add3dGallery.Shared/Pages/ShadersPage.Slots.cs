using System.Numerics;
using System.Reflection;

namespace Add3dGallery;

// The Slots and Lights screens (ports of the Rust example's slots.rs and lights.rs): one SkSL text drawn as a 2D effect
// and as a slot of a 3D model; one set of lights on 3D models and 2D sprites.
public partial class ShadersPage
{
    #region Slots

    /// <summary>Rings running out from the middle and a frame at the edge, in the control's own terms.</summary>
    const string GlowSksl = """
        uniform float iTime;
        uniform float2 iResolution;
        uniform float2 iOffset;

        half4 main(float2 fragCoord) {
            float2 p = (fragCoord - iOffset) / iResolution - 0.5;
            float r = length(p);
            float wave = 0.5 + 0.5 * sin(r * 40.0 - iTime * 4.0);
            float rings = pow(wave, 8.0) * smoothstep(0.5, 0.1, r);
            float edge = smoothstep(0.42, 0.5, max(abs(p.x), abs(p.y)));
            half3 c = half3(0.1, 0.9, 1.0) * rings + half3(1.0, 0.35, 0.8) * edge;
            return half4(c, max(max(c.r, c.g), c.b));
        }
        """;

    /// <summary>A glow the app drives: its level and tint are custom uniforms.</summary>
    const string LevelSksl = """
        uniform float2 iResolution;
        uniform float2 iOffset;
        uniform float uLevel;
        uniform float3 uTint;

        half4 main(float2 fragCoord) {
            float2 p = (fragCoord - iOffset) / iResolution;
            float bars = step(0.5, fract(p.x * 6.0)) * step(1.0 - uLevel, p.y);
            half3 c = half3(uTint) * bars;
            return half4(c, bars);
        }
        """;

    /// <summary>An image child, waved sideways: the control's own output in 2D, the given image on the 3D surface.</summary>
    const string ImageSksl = """
        uniform shader iImage1;
        uniform float iTime;
        uniform float2 iResolution;
        uniform float2 iImageResolution;
        uniform float2 iOffset;

        half4 main(float2 fragCoord) {
            float2 uv = (fragCoord - iOffset) / iResolution;
            uv.x += 0.03 * sin(uv.y * 18.0 + iTime * 3.0);
            return iImage1.eval(uv * iImageResolution);
        }
        """;

    /// <summary>A checker for the color slot, lit by the model's light.</summary>
    const string CheckerSksl = """
        uniform float2 iResolution;
        uniform float2 iOffset;

        half4 main(float2 fragCoord) {
            float2 p = (fragCoord - iOffset) / iResolution;
            float c = mod(floor(p.x * 8.0) + floor(p.y * 4.0), 2.0);
            return half4(mix(half3(0.95, 0.72, 0.2), half3(0.18, 0.36, 0.9), c), 1.0);
        }
        """;

    /// <summary>Round bumps as a normal map (rgb = n * 0.5 + 0.5, green up).</summary>
    const string BumpsSksl = """
        uniform float2 iResolution;
        uniform float2 iOffset;

        half4 main(float2 fragCoord) {
            float2 p = (fragCoord - iOffset) / iResolution * 6.2831853 * float2(8.0, 3.0);
            float2 slope = float2(cos(p.x) * sin(p.y), sin(p.x) * cos(p.y)) * 0.8;
            float3 n = normalize(float3(-slope.x, slope.y, 1.0));
            return half4(n * 0.5 + 0.5, 1.0);
        }
        """;

    /// <summary>Bands running around the ball, moving the vertices up and down.</summary>
    const string WaveSksl = """
        uniform float iTime;
        uniform float2 iResolution;
        uniform float2 iOffset;

        half4 main(float2 fragCoord) {
            float2 p = (fragCoord - iOffset) / iResolution;
            return half4(0.0, 0.07 * sin(p.x * 6.2831853 * 4.0 + iTime * 3.0), 0.0, 1.0);
        }
        """;

    /// <summary>Stripes cut out, and half see-through between them.</summary>
    const string StripesSksl = """
        uniform float iTime;
        uniform float2 iResolution;
        uniform float2 iOffset;

        half4 main(float2 fragCoord) {
            float2 p = (fragCoord - iOffset) / iResolution;
            float s = fract(p.y * 8.0 + iTime * 0.3);
            return half4(s < 0.35 ? 0.0 : (s < 0.6 ? 0.45 : 1.0));
        }
        """;

    /// <summary>A rim of light where the surface turns away from the viewer (3D inputs: iNormal, iViewDirection).</summary>
    const string RimSksl = """
        uniform float3 iNormal;
        uniform float3 iViewDirection;

        half4 main(float2 fragCoord) {
            float rim = pow(1.0 - saturate(dot(iNormal, iViewDirection)), 3.0);
            return half4(half3(0.3, 0.8, 1.0) * rim, 1.0);
        }
        """;

    /// <summary>Colors by height (3D input iPosition: z up, the model framed in radius 1): bands stay level while the ball turns.</summary>
    const string HeightSksl = """
        uniform float3 iPosition;

        half4 main(float2 fragCoord) {
            float h = saturate(iPosition.z + 0.5);
            float3 c = mix(float3(0.15, 0.3, 0.9), float3(0.95, 0.75, 0.2), h);
            return half4(c * (0.8 + 0.2 * step(0.5, fract(h * 6.0))), 1.0);
        }
        """;

    /// <summary>A smaller ball bouncing inside the big one's place (model units, y up; iPosition = the vertex).</summary>
    const string BounceSksl = """
        uniform float iTime;
        uniform float3 iPosition;
        half4 main(float2 fragCoord) {
            float h = abs(sin(iTime * 2.5));
            return half4(iPosition * -0.42 + float3(0.0, -0.25 + 0.5 * h, 0.0), 0.0);
        }
        """;

    /// <summary>Checker colors with a spot under the pointer: red while pressed, dark red where it was let go.</summary>
    const string TapSpotSksl = """
        uniform float2 iResolution;
        uniform float2 iOffset;
        uniform float4 iMouse;
        half4 main(float2 fragCoord) {
            float2 p = (fragCoord - iOffset) / iResolution;
            float c = mod(floor(p.x * 8.0) + floor(p.y * 4.0), 2.0);
            half3 color = mix(half3(0.95, 0.72, 0.2), half3(0.18, 0.36, 0.9), c);
            if (iMouse.x + iMouse.y > 0.0) {
                float2 d = p - iMouse.xy / iResolution;
                d.x = (fract(d.x + 0.5) - 0.5) * 2.0;
                half3 spot = iMouse.z + iMouse.w > 0.0 ? half3(0.9, 0.1, 0.2) : half3(0.45, 0.05, 0.1);
                color = mix(color, spot, 1.0 - smoothstep(0.05, 0.06, length(d)));
            }
            return half4(color, 1.0);
        }
        """;

    /// <summary>One text, a color per part: iMaterialIndex is the surface's material index.</summary>
    const string PerPartSksl = """
        uniform int iMaterialIndex;
        half4 main(float2 fragCoord) {
            return iMaterialIndex == 0 ? half4(0.95, 0.45, 0.2, 1.0) : half4(0.25, 0.75, 0.55, 1.0);
        }
        """;

    /// <summary>Stripes tinting the material's own image (iMaterialImage) instead of replacing it.</summary>
    const string TintSksl = """
        uniform shader iMaterialImage;
        uniform float2 iMaterialImageResolution;
        uniform float2 iResolution;
        uniform float2 iOffset;
        half4 main(float2 fragCoord) {
            float2 uv = (fragCoord - iOffset) / iResolution;
            half4 own = iMaterialImage.eval(uv * iMaterialImageResolution);
            half stripe = step(0.5, fract(uv.y * 10.0));
            return half4(own.rgb * mix(half3(1.0), half3(0.3, 0.7, 1.0), stripe), own.a);
        }
        """;

    const float SlotTile = 180;
    static readonly Color Dark = Color.FromRgb(28, 26, 34), White3D = Color.FromRgb(220, 220, 225);
    static readonly (float Level, float[] Tint)[] Levels = { (0.3f, [0.2f, 1, 0.5f]), (0.6f, [1, 0.8f, 0.2f]), (0.9f, [1, 0.3f, 0.6f]) };

    /// <summary>The picture of the image demo: an F, a red dot at the top right and a line at the bottom, so a flip shows at once.</summary>
    static readonly (float X, float Y, float W, float H, Color Color)[] Picture =
    {
        (40, 30, 22, 120, Color.FromRgb(250, 200, 40)),
        (40, 30, 80, 22, Color.FromRgb(250, 200, 40)),
        (40, 80, 60, 20, Color.FromRgb(250, 200, 40)),
        (135, 25, 25, 25, Color.FromRgb(240, 60, 60)),
        (20, 160, 140, 6, Color.FromRgb(120, 220, 255)),
    };
    static readonly Color PictureBack = Color.FromRgb(30, 50, 110);

    /// <summary>The 2D effects whose shaders read the time: redrawn every frame while the screen shows.</summary>
    readonly List<SkiaShaderEffect> _animated = new();
    SkiaModel3D _glowCube, _level3d;
    SkiaShaderEffect _level2d;
    bool _glowOn = true;
    int _level;

    static Texture3D PictureTexture()
    {
        const float scale = 2;
        using var surface = SKSurface.Create(new SKImageInfo((int)(SlotTile * scale), (int)(SlotTile * scale)));
        var canvas = surface.Canvas;
        canvas.Clear(PictureBack.ToSKColor());
        using var paint = new SKPaint();
        foreach (var (x, y, w, h, color) in Picture)
        {
            paint.Color = color.ToSKColor();
            canvas.DrawRect(SKRect.Create(x * scale, y * scale, w * scale, h * scale), paint);
        }
        using var image = surface.Snapshot();
        return Texture3D.FromImage(image);
    }

    static SkiaStack Tile(SkiaControl control, string text)
    {
        control.WidthRequest = SlotTile;
        control.HeightRequest = SlotTile;
        return new SkiaStack { WidthRequest = SlotTile, Spacing = 6, HorizontalOptions = LayoutOptions.Center, Children = { control, Caption(text) } };
    }

    static SkiaShaderEffect Effect(string code) => new()
    {
        ShaderCode = code,
        UseBackground = PostRendererEffectUseBackgroud.Never,
        AutoCreateInputTexture = false,
    };

    /// <summary>A 2D control drawing <paramref name="effect"/>, animated with the shader time.</summary>
    SkiaLayout Effect2D(SkiaShaderEffect effect)
    {
        _animated.Add(effect);
        return new SkiaLayout { BackgroundColor = Colors.Black, VisualEffects = { effect } };
    }

    static SkiaModel3D Turning(Model3D model, float yaw = 30, float pitch = 20) => new(model) { Yaw = yaw, Pitch = pitch, AutoRotate = 20 };

    SkiaLayout Image2D()
    {
        var wave = new SkiaShaderEffect { ShaderCode = ImageSksl };
        _animated.Add(wave);
        // The effect reads the control's own picture: its Image cache, drawn once, waved every frame.
        return new SkiaLayout
        {
            BackgroundColor = PictureBack,
            UseCache = SkiaCacheType.Image,
            Children = Picture.Select(p => (SkiaControl)new SkiaShape { WidthRequest = p.W, HeightRequest = p.H, Margin = new Thickness(p.X, p.Y, 0, 0), BackgroundColor = p.Color }).ToList(),
            VisualEffects = { wave },
        };
    }

    SkiaLayout SlotsScreen()
    {
        var cube = new Model3D().Part("box", Mesh3D.Cuboid(1, 1, 1), Dark);
        var ball = new Model3D().Part("ball", Mesh3D.Sphere(0.6f), White3D);
        var ring = new Model3D().Part("ring", Mesh3D.Torus(0.55f, 0.25f), White3D);
        var two = new Model3D().Part("left", Mesh3D.Sphere(0.4f), White3D).At(-0.5f, 0, 0).Part("right", Mesh3D.Sphere(0.4f), White3D).At(0.5f, 0, 0);
        var (level, tint) = Levels[0];
        var parts = Turning(two);
        parts.ColorShader = CheckerSksl;
        parts.SetMaterialGlowShader("right", GlowSksl);
        SkiaScene3D field;
        var column = new SkiaStack
        {
            Spacing = 14,
            Padding = new Thickness(20),
            Children =
            {
                new SkiaLabel("One SkSL text: 2D effects and 3D slots") { FontSize = 20, FontFamily = Theme.Title, TextColor = Theme.Ink, HorizontalOptions = LayoutOptions.Center, AccessibilityRole = Aria.RoleHeading },
                Tiles(SlotTile * 4 + 130 + 18 * 4,
                    Tile(Effect2D(Effect(GlowSksl)), "Glow, 2D effect"),
                    Tile(Turning(cube).Adapt(m => m.GlowShader = GlowSksl).Assign(out _glowCube), "Same glow on 3D cube"),
                    Tile(Effect2D(Effect(LevelSksl).SetUniform("uLevel", level).SetUniform("uTint", tint).Assign(out _level2d)), "Bars set by the app, 2D"),
                    Tile(Turning(cube).Adapt(m =>
                    {
                        m.GlowShader = LevelSksl;
                        m.SetShaderUniform("uLevel", level);
                        m.SetShaderUniform("uTint", tint);
                    }).Assign(out _level3d), "Same bars on 3D cube"),
                    new SkiaStack
                    {
                        Spacing = 10,
                        WidthRequest = 130,
                        VerticalOptions = LayoutOptions.Center,
                        Children =
                        {
                            new Button3D("Glow: on", Theme.Quiet, 130).OnTapped(me =>
                            {
                                _glowOn = !_glowOn;
                                me.Text = _glowOn ? "Glow: on" : "Glow: off";
                                _glowCube.GlowShader = _glowOn ? GlowSksl : null;
                            }),
                            new Button3D("Level", Theme.Quiet, 130).OnTapped(_ =>
                            {
                                _level = (_level + 1) % Levels.Length;
                                var (l, t) = Levels[_level];
                                _level3d.SetShaderUniform("uLevel", l);
                                _level3d.SetShaderUniform("uTint", t);
                                _level2d.SetUniform("uLevel", l).SetUniform("uTint", t);
                            }),
                        }
                    }),
                Tiles(SlotTile * 5 + 18 * 4,
                    Tile(Image2D(), "Waving image, 2D"),
                    Tile(Turning(cube, 15, 10).Adapt(m =>
                    {
                        m.ColorShader = ImageSksl;
                        m.SetShaderImage("iImage1", PictureTexture());
                    }), "Same image on 3D cube"),
                    Tile(Turning(ball).Adapt(m => m.ColorShader = CheckerSksl), "Checker colors 3D ball"),
                    Tile(Turning(ring).Adapt(m => m.NormalShader = BumpsSksl), "Bumps on 3D ring"),
                    Tile(Turning(ball).Adapt(m => m.MovementShader = WaveSksl), "Waves move 3D ball")),
                Tiles(SlotTile * 4 + 18 * 3,
                    Tile(Turning(ball).Adapt(m =>
                    {
                        m.ColorShader = CheckerSksl;
                        m.AlphaShader = StripesSksl;
                    }), "See-through stripes"),
                    Tile(parts, "Glow on one part (right ball)"),
                    new SkiaStack
                    {
                        Spacing = 6,
                        WidthRequest = SlotTile * 2 + 18,
                        HorizontalOptions = LayoutOptions.Center,
                        Children =
                        {
                            Fitted(SlotTile * 2 + 18, SlotTile,
                                new SkiaScene3D { Tilt = 25, NormalShader = BumpsSksl, HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill }
                                    .Model("orb", ball).Assign(out field)),
                            Caption("3D field: bumps on all, glow on one"),
                        }
                    }),
                Tiles(SlotTile * 4 + 18 * 3,
                    Tile(Turning(ball).Adapt(m =>
                    {
                        m.ColorShader = CheckerSksl;
                        m.GlowShader = RimSksl;
                    }), "Rim light, 3D ball"),
                    Tile(Turning(ball).Adapt(m => m.ColorShader = HeightSksl), "Colors by height, 3D ball"),
                    Tile(Turning(ball).Adapt(m =>
                    {
                        m.MovementShader = BounceSksl;
                        m.ColorShader = TapSpotSksl;
                    }), "Press and drag on the bouncing ball"),
                    Tile(Turning(two).Adapt(m => m.ColorShader = PerPartSksl), "One shader, a color per part")),
                new SkiaRow
                {
                    Spacing = 18,
                    HorizontalOptions = LayoutOptions.Center,
                    Children =
                    {
                        Tile(Turning(cube, 15, 10).Adapt(m =>
                        {
                            m.SetMaterialImage("box", PictureTexture());
                            m.ColorShader = TintSksl;
                        }), "Stripes tint the cube's own image"),
                    }
                },
            }
        };
        for (var i = 0; i < 3; i++)
            field.Add(((char)('a' + i)).ToString(), "orb", 70 + i * 120, 130, 90);
        field.SetMaterialGlowShader("b", "ball", GlowSksl);
        return column;
    }

    /// <summary>The 2D effects' time: redrawn every frame while the screen shows, over their controls' caches.</summary>
    void SlotsFrame(float seconds)
    {
        foreach (var effect in _animated)
            effect.UpdateUniforms();
    }

    #endregion

    #region Lights

    /// <summary>A ball drawn in 2D: its normal worked out per pixel, shaded by the light library. The 3D orb next to it is the same ball in the same light.</summary>
    const string BallSksl = """
        uniform float2 iResolution;
        uniform float2 iOffset;
        uniform float3 uAlbedo;

        half4 main(float2 fragCoord) {
            float2 q = ((fragCoord - iOffset) / iResolution * 2.0 - 1.0) / 0.8;
            float rr = dot(q, q);
            if (rr >= 1.0) { return half4(0.0); }
            float3 n = normalFromMap(half4(half3(float3(q.x, -q.y, sqrt(1.0 - rr)) * 0.5 + 0.5), 1.0));
            float3 lit = lightSurface(float3(0.0), n, fieldToEye(), toLinear(uAlbedo), 1.0);
            return half4(half3(fromLinear(lit)), 1.0);
        }
        """;

    /// <summary>A sprite and its normal map (iImage1, iImage2), lying on the field at its place.</summary>
    const string StoneSksl = """
        uniform shader iImage1;
        uniform shader iImage2;
        uniform float2 iResolution;
        uniform float2 iImageResolution;
        uniform float2 iOffset;
        uniform float2 uSize;
        uniform float uHeight;

        half4 main(float2 fragCoord) {
            float2 uv = (fragCoord - iOffset) / iResolution;
            half4 albedo = iImage1.eval(uv * iImageResolution);
            if (albedo.a <= 0.0) { return half4(0.0); }
            float3 n = normalFromMap(iImage2.eval(uv * iImageResolution));
            float3 at = fieldFromScreen(uv * uSize, uHeight);
            float3 lit = lightSurface(at, n, fieldToEye(), toLinear(float3(albedo.rgb) / albedo.a), 0.55);
            return half4(half3(fromLinear(lit)) * albedo.a, albedo.a);
        }
        """;

    const float LightTile = 220, ProofTilt = 45, FieldTilt = 60, StoneSize = 120, BulbW = 60;
    static readonly Vector2 LightField = new(780, 320);
    static readonly Color Albedo = Color.FromRgb(200, 120, 80);
    static readonly Vector2[] Stones = { new(70, 40), new(330, 170), new(590, 40) };
    static readonly Vector2[] Orbs = { new(110, 250), new(390, 95), new(670, 250) };

    static Light[] ProofLights() =>
    [
        Light.Sky(Color.FromRgb(70, 80, 110), Color.FromRgb(25, 20, 30)),
        Light.Directional(V(0.6f, 0.5f, -0.7f), Colors.White, 1),
    ];

    /// <summary>A warm bulb circling the field above the orbs (their tops stand 90 points high), reaching across the whole field, plus a dim sky.</summary>
    static Light[] FieldLights(float seconds)
    {
        var (s, c) = MathF.SinCos(seconds * 0.8f);
        return
        [
            Light.Sky(Color.FromRgb(30, 34, 52), Color.FromRgb(10, 8, 14)),
            Light.Point(V(LightField.X * (0.5f + 0.42f * c), LightField.Y * (0.55f + 0.33f * s), 120), Color.FromRgb(255, 210, 150), 2.4f, 800),
        ];
    }

    /// <summary>A 2D effect lit by <paramref name="lights"/>: the light library's text before its own.</summary>
    static T Lit<T>(T effect, string code, Light[] lights, Vector2 origin, float tilt) where T : SkiaShaderEffect
    {
        effect.ShaderCode = Lights.Sksl + code;
        effect.UseBackground = PostRendererEffectUseBackgroud.Never;
        effect.AutoCreateInputTexture = false;
        effect.SetLights(lights, new SKPoint(origin.X, origin.Y), 1, tilt);
        return effect;
    }

    /// <summary>A caption placed on the field, centered under the point (x, y).</summary>
    static SkiaLabel FieldCaption(string text, float x, float y) => new(text)
    {
        FontSize = 11, TextColor = Theme.Muted, WidthRequest = 140, HorizontalTextAlignment = DrawTextAlignment.Center, Margin = new Thickness(x - 70, y, 0, 0),
    };

    SkiaScene3D _lightsField;
    readonly StoneEffect[] _stones = new StoneEffect[3];
    SkiaLayout _bulb;
    bool _toon;

    SkiaLayout LightsScreen()
    {
        var ball = new Model3D().Part("ball", Mesh3D.Sphere(0.6f), Albedo);
        SkiaScene3D proof;
        var column = new SkiaStack
        {
            Spacing = 14,
            Padding = new Thickness(20),
            Children =
            {
                new SkiaLabel("One light for 3D and 2D") { FontSize = 20, FontFamily = Theme.Title, TextColor = Theme.Ink, HorizontalOptions = LayoutOptions.Center, AccessibilityRole = Aria.RoleHeading },
                Tiles(LightTile * 2 + 18,
                    new SkiaStack
                    {
                        WidthRequest = LightTile, Spacing = 6,
                        Children =
                        {
                            new SkiaScene3D { Tilt = ProofTilt, Lights = ProofLights(), WidthRequest = LightTile, HeightRequest = LightTile }.Model("ball", ball).Assign(out proof),
                            Caption("3D orb: sky + sun"),
                        }
                    },
                    new SkiaStack
                    {
                        WidthRequest = LightTile, Spacing = 6,
                        Children =
                        {
                            new SkiaLayout
                            {
                                WidthRequest = LightTile, HeightRequest = LightTile,
                                VisualEffects = { Lit(new SkiaShaderEffect(), BallSksl, ProofLights(), Vector2.Zero, ProofTilt).SetUniform("uAlbedo", Albedo.Red, Albedo.Green, Albedo.Blue) },
                            },
                            Caption("2D effect, same lights: same pixels"),
                        }
                    }),
                Fitted(LightField.X, LightField.Y, new SkiaLayout
                {
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill,
                    BackgroundColor = Color.FromRgb(14, 12, 18),
                    Children =
                    {
                        new SkiaLayout
                        {
                            HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill,
                            Children = Stones.Select((at, i) => (SkiaControl)new SkiaLayout
                            {
                                WidthRequest = StoneSize, HeightRequest = StoneSize, Margin = new Thickness(at.X, at.Y, 0, 0),
                                VisualEffects =
                                {
                                    Lit(new StoneEffect { PrimarySource = "stone.png", SecondarySource = "stone_normal.png" }, StoneSksl, FieldLights(0), -at, FieldTilt)
                                        .Assign(out _stones[i]).SetUniform("uSize", StoneSize, StoneSize).SetUniform("uHeight", 6),
                                },
                            }).ToList(),
                        },
                        new SkiaScene3D { Tilt = FieldTilt, Lights = FieldLights(0), HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill }
                            .Model("orb", ball).Assign(out _lightsField),
                        new SkiaLayout
                        {
                            HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill,
                            Children = Stones.Select(at => (SkiaControl)FieldCaption("2D stone (normal map)", at.X + StoneSize / 2, at.Y + StoneSize + 2))
                                .Concat(Orbs.Select(at => FieldCaption("3D orb", at.X, at.Y + 48))).ToList(),
                        },
                        new SkiaStack
                        {
                            WidthRequest = BulbW, Spacing = 2, HorizontalOptions = LayoutOptions.Start,
                            Children =
                            {
                                new SkiaShape { Type = ShapeType.Circle, WidthRequest = 14, HeightRequest = 14, HorizontalOptions = LayoutOptions.Center, BackgroundColor = Color.FromRgb(255, 230, 170) },
                                new SkiaLabel("light") { FontSize = 11, TextColor = Theme.Muted, HorizontalOptions = LayoutOptions.Center },
                            }
                        }.Assign(out _bulb),
                    }
                }),
                Tiles(600,
                    Caption("A point light over 3D orbs (SkiaScene3D) and 2D stones (sprite + normal map)"),
                    new Button3D("Look: Lit", Theme.Quiet, 130).OnTapped(me =>
                    {
                        _toon = !_toon;
                        me.Text = _toon ? "Look: Toon" : "Look: Lit";
                        _lightsField.Look = _toon ? Look.Toon : Look.Lit;
                    })),
            }
        };
        var radius = LightTile * 0.4f;
        proof.Add("ball", "ball", LightTile / 2, LightTile / 2 + radius * MathF.Cos(ProofTilt * MathF.PI / 180), radius * 2);
        for (var i = 0; i < Orbs.Length; i++)
            _lightsField.Add($"orb{i}", "orb", Orbs[i].X, Orbs[i].Y, 90);
        return column;
    }

    /// <summary>The moving light on the orbs, the stones and its marker.</summary>
    void LightsFrame(float seconds)
    {
        var lights = FieldLights(seconds);
        _lightsField.Lights = lights;
        for (var i = 0; i < Stones.Length; i++)
            _stones[i].SetLights(lights, new SKPoint(-Stones[i].X, -Stones[i].Y), 1, FieldTilt);
        var at = lights[1].Position;
        _bulb.TranslationX = at.X - BulbW / 2;
        _bulb.TranslationY = at.Y - at.Z * MathF.Cos(FieldTilt * MathF.PI / 180) - 7;
    }

    /// <summary>A sprite and its normal map from the gallery's own files.</summary>
    sealed class StoneEffect : ShaderDoubleTexturesEffect
    {
        protected override Task<SKBitmap> DecodePackageBitmapAsync(string fileName)
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(fileName);
            return Task.FromResult(stream == null ? null : SKBitmap.Decode(stream));
        }
    }

    #endregion
}

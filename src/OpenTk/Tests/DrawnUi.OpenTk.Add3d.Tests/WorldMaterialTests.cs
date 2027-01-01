#if WORLD_BRIDGE
using System.Numerics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Add3d;

[Collection("Post GL")]
public class WorldMaterialTests
{
    static NativeWindow Window(int size)
    {
        GLFWProvider.CheckForMainThread = false;
        var window = new NativeWindow(new NativeWindowSettings {
            StartVisible = false, StartFocused = false, ClientSize = new(size, size),
            API = ContextAPI.OpenGL, APIVersion = new Version(3, 3), Profile = ContextProfile.Core });
        window.MakeCurrent();
        return window;
    }

    static byte[] Read(World3DGl world, int size, Camera3D camera, Matrix4x4[] transforms)
    {
        var image = world.Render(size, size, camera, transforms);
        using var bitmap = new SKBitmap(size, size, SKColorType.Rgba8888, SKAlphaType.Opaque);
        Assert.True(image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));
        return bitmap.Bytes;
    }

    static Texture3D Solid(SKColor color)
    {
        using var bitmap = new SKBitmap(4, 4, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        return Texture3D.FromImage(image);
    }

    static (byte R, byte G, byte B) Center(byte[] rgba, int size)
    {
        int i = (size / 2 * size + size / 2) * 4;
        return (rgba[i], rgba[i + 1], rgba[i + 2]);
    }

    [Fact]
    public void Decal_map_and_material_hooks_change_the_surface()
    {
        using var window = Window(64);
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);
        var camera = new Camera3D(new Vector3(0, 0, 5), Vector3.Zero, 45, .1f, 50);
        Assert.Equal(0, world.Add(Mesh3D.Cuboid(2, 2, 2), Vector3.One));
        world.SetSurface(0, unlit: true);
        Matrix4x4[] transforms = [Matrix4x4.Identity];

        world.SetMap(0, World3DGl.Map.Decal, Solid(SKColors.Red));
        var red = Center(Read(world, 64, camera, transforms), 64);
        Assert.True(red.R > 180 && red.G < 70 && red.B < 70, $"decal {red}");

        world.SetMaterialHooks(0, """
            #define MATERIAL_DECAL
            uniform float greenAmount;
            vec4 materialDecal(vec2 uv, vec4 filtered) { return vec4(0., greenAmount, 0., 1.); }
            """);
        world.SetUniform(0, "greenAmount", 1f);
        var green = Center(Read(world, 64, camera, transforms), 64);
        Assert.True(green.G > 180 && green.R < 70 && green.B < 70, $"decal hook {green}");

        world.SetMaterialHooks(0, """
            #define MATERIAL_SURFACE
            void materialSurface(vec3 pos, vec2 uv, vec4 attr, vec4 instance, inout vec3 albedo, inout vec3 n, inout vec3 coat) {
                albedo = vec3(0., 0., 1.);
            }
            """);
        var blue = Center(Read(world, 64, camera, transforms), 64);
        Assert.True(blue.B > 180 && blue.R < 70 && blue.G < 70, $"surface hook {blue}");

        world.SetMaterialHooks(0, null);
        Assert.Equal(red, Center(Read(world, 64, camera, transforms), 64));
        Assert.Throws<ArgumentException>(() => world.SetUniform(0, "greenAmount", 1, 2, 3, 4, 5));
        Assert.Throws<ArgumentException>(() => world.SetUniform(0, "greenAmount", float.NaN));
        Assert.Throws<ArgumentException>(() => world.SetMaterialHooks(7, "#define MATERIAL_DECAL"));
    }

    [Fact]
    public void A_material_takes_its_look_from_SkSL()
    {
        using var window = Window(64);
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);
        var camera = new Camera3D(new Vector3(0, 0, 5), Vector3.Zero, 45, .1f, 50);
        world.Add(Mesh3D.Cuboid(2, 2, 2), Vector3.One);
        world.SetSurface(0, unlit: true);
        Matrix4x4[] transforms = [Matrix4x4.Identity];
        (byte R, byte G, byte B) Shown() => Center(Read(world, 64, camera, transforms), 64);
        var plain = Shown();

        // A material's own value, one of the scene, an array, a matrix and a constant.
        world.SetMaterialShader(0, new MaterialShader3D("""
            const bool PAINT = false;
            uniform float amount;
            uniform float3 tint;
            uniform float4 lamps[2];
            uniform float4x4 turn;
            void surface(inout Surface3D s) {
                s.color = float3(0.);
                if (PAINT) s.color = amount * tint * lamps[1].x * (turn * float4(0., 0., 0., 1.)).x;
            }
            """).Fixed("PAINT", true));
        world.SetUniform(0, "amount", 1f);
        world.SetSceneUniform("tint", 0, 1, 0);
        world.SetUniform(0, "lamps", new Vector4[] { default, Vector4.One });
        world.SetUniform(0, "turn", Matrix4x4.CreateTranslation(1, 0, 0));
        var green = Shown();
        Assert.True(green.G > 180 && green.R < 70 && green.B < 70, $"{green}");

        // A text that is there only with its picture.
        var moss = new MaterialShader3D("void surface(inout Surface3D s) { s.color = float3(0., 0., 1.); }")
            .When("moss", "uniform shader moss;\nvoid surface(inout Surface3D s) { s.color = moss.eval(float2(.5)).rgb; }");
        world.SetMaterialShader(0, moss);
        var blue = Shown();
        Assert.True(blue.B > 180 && blue.R < 70 && blue.G < 70, $"{blue}");
        world.SetMap(0, "moss", Solid(SKColors.Red));
        var red = Shown();
        Assert.True(red.R > 180 && red.G < 70 && red.B < 70, $"{red}");

        // A moved mesh: nothing of it is left at the center.
        world.SetMaterialShader(0, new MaterialShader3D("void vertex(inout Vertex3D v) { v.position.x += 20.; }"));
        Assert.NotEqual(plain, Shown());

        world.SetMaterialShader(0, null);
        Assert.Equal(plain, Shown());
        string Wrong(params string[] texts) => Assert.Throws<ArgumentException>(() => world.SetMaterialShader(0, new MaterialShader3D(texts))).Message;
        Assert.Contains("text 2, line 2", Wrong("float fine(float x) { return x; }", "void surface(inout Surface3D s) {\n s.color = nothing; }"));
        Assert.Contains("iPosition is a float3", Wrong("uniform float2 iPosition; void surface(inout Surface3D s) { s.color.rg = iPosition; }"));
        Assert.Throws<ArgumentException>(() => world.SetMaterialShader(7, moss));
        Assert.Throws<ArgumentException>(() => world.SetSceneUniform("tint", float.NaN));
        Assert.Equal(plain, Shown());
    }

    [Fact]
    public void Cutout_foliage_keeps_its_coverage_far_away()
    {
        const int size = 256;
        using var window = Window(size);
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);
        // Leaves: a white color map and a separate opacity map with 25% of its texels opaque, scattered as leaves are.
        byte[] Png(Func<int, int, byte> value)
        {
            using var bitmap = new SKBitmap(256, 256, SKColorType.Rgba8888, SKAlphaType.Opaque);
            for (int y = 0; y < 256; y++)
            for (int x = 0; x < 256; x++)
            {
                byte v = value(x, y);
                bitmap.SetPixel(x, y, new SKColor(v, v, v));
            }
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }
        var leaves = Texture3D.DecodeWithAlpha(Png((_, _) => 255), Png((x, y) => (uint)((x * 73856093) ^ (y * 19349663)) * 2654435761u % 100 < 25 ? (byte)255 : (byte)0));

        Assert.Equal(0, world.Add(Mesh3D.Cuboid(2, 2, .01f), new Vector3(1, 0, 0)));
        world.SetMap(0, World3DGl.Map.Base, leaves);
        world.SetSurface(0, alphaCutoff: .5f, doubleSided: true, unlit: true);
        Matrix4x4[] transforms = [Matrix4x4.Identity];

        double Covered(float distance, int half)
        {
            var rgba = Read(world, size, new Camera3D(new Vector3(0, 0, distance), Vector3.Zero, 45, .1f, 100), transforms);
            int hit = 0;
            for (int y = size / 2 - half; y < size / 2 + half; y++)
            for (int x = size / 2 - half; x < size / 2 + half; x++)
            {
                int i = (y * size + x) * 4;
                if (rgba[i] > 100 && rgba[i + 1] < 60) hit++;
            }
            return hit / (4.0 * half * half);
        }
        // Near: the base level, a quarter of the quad. Far (texture minified ~10x, mip level ~3): averaged alpha is
        // 0.25, under the 0.5 cutoff, so without coverage-preserving mipmaps the leaves would vanish.
        double near = Covered(3, 60), far = Covered(26, 8);
        Assert.InRange(near, .15, .60);
        Assert.True(far > .10 && far < .60, $"near {near:F3}, far {far:F3}");
    }
}
#endif

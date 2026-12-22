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
}
#endif

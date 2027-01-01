using System.Numerics;
using System.Text;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Add3d;

/// <summary>Transparent pictures keep the colors of the file, so their edges never turn dark.</summary>
[Collection("Post GL")]
public class PictureEdgeTests
{
    static readonly SKColor Yellow = new(255, 217, 26);

    static byte[] Picture(int width, int height, Func<int, int, byte> alpha)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                bitmap.SetPixel(x, y, Yellow.WithAlpha(alpha(x, y)));
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    static readonly byte[] Alphas = [0, 3, 128, 255];
    static readonly byte[] Expected = [255, 217, 26, 0, 255, 217, 26, 3, 255, 217, 26, 128, 255, 217, 26, 255];

    // Expected in a lossless WebP that keeps the colors under transparent pixels ("exact").
    static readonly byte[] Webp = [82, 73, 70, 70, 40, 0, 0, 0, 87, 69, 66, 80, 86, 80, 56, 76, 27, 0, 0, 0, 47, 3, 0, 0, 16, 31, 48, 217, 243, 63, 26, 4, 147, 52, 181, 221, 61, 246, 122, 28, 20, 195, 81, 242, 136, 254, 7, 0];

    [Fact]
    public void Transparent_pixels_keep_the_color_the_file_gives_them()
    {
        Assert.Equal(Expected, Scene3D.DecodeImage(Picture(4, 1, (x, _) => Alphas[x])).Rgba.ToArray());
        Assert.Equal(Expected, Scene3D.DecodeImage(Webp).Rgba.ToArray());
    }

    [Fact]
    public void A_picture_inside_a_glb_keeps_the_color_of_its_transparent_pixels()
    {
        var png = Picture(4, 1, (x, _) => Alphas[x]);
        using var bin = new MemoryStream();
        foreach (var v in new[] { 0f, 0, 0, 1, 0, 0, 0, 1, 0 })
            bin.Write(BitConverter.GetBytes(v));
        bin.Write(png);
        while (bin.Length % 4 != 0)
            bin.WriteByte(0);
        var json = Encoding.UTF8.GetBytes($$"""
            {"asset":{"version":"2.0"},"buffers":[{"byteLength":{{bin.Length}}}],"bufferViews":[{"buffer":0,"byteLength":36},{"buffer":0,"byteOffset":36,"byteLength":{{png.Length}}}],"accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3","min":[0,0,0],"max":[1,1,0]}],"images":[{"bufferView":1,"mimeType":"image/png"}],"textures":[{"source":0}],"materials":[{"alphaMode":"BLEND","pbrMetallicRoughness":{"baseColorTexture":{"index":0} } }],"meshes":[{"primitives":[{"attributes":{"POSITION":0},"material":0}]}],"nodes":[{"mesh":0}],"scenes":[{"nodes":[0]}]}
            """);
        Array.Resize(ref json, (json.Length + 3) / 4 * 4);
        for (int i = json.Length - 1; json[i] == 0; i--)
            json[i] = (byte)' ';
        using var glb = new MemoryStream();
        using var w = new BinaryWriter(glb);
        w.Write("glTF"u8);
        w.Write(2);
        w.Write(28 + json.Length + (int)bin.Length);
        w.Write(json.Length);
        w.Write("JSON"u8);
        w.Write(json);
        w.Write((int)bin.Length);
        w.Write("BIN\0"u8);
        w.Write(bin.ToArray());

        var scene = Scene3D.Load(glb.ToArray());

        Assert.Equal(Expected, scene.Images[0].Rgba.ToArray());
    }

#if WORLD_BRIDGE
    [Fact]
    public void A_star_has_no_pixel_darker_than_itself_or_the_ground_behind_it()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings
        {
            StartVisible = false,
            StartFocused = false,
            ClientSize = new(128, 128),
            API = ContextAPI.OpenGL,
            APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core,
        });
        window.MakeCurrent();
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);
        // Red is full in the star and in the wall behind it, so every mix of the two has full red.
        int wall = world.Add(Mesh3D.Cuboid(20, 20, .1f), Vector3.One);
        world.SetSurface(wall, unlit: true);
        var star = Picture(64, 64, (x, y) =>
            (byte)(MathF.Sqrt(MathF.Abs(x - 31.5f) / 32) + MathF.Sqrt(MathF.Abs(y - 31.5f) / 32) < 1 ? 255 : 0));
        int stars = world.AddParticles(Vector3.Zero, new ParticleSystem3D(1, Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero, 1, 1, 1, Vector4.One)
        {
            Sheet = new ParticleSheet3D(world.AddPicture(star), 1, 1)
            {
                FadeIn = 0,
                FadeOut = 0,
            },
        });
        world.SetParticleState(stars, Vector3.Zero, .5f);

        var image = world.Render(128, 128, new Camera3D(new(0, 0, 3), Vector3.Zero, 45, .05f, 100), [Matrix4x4.CreateTranslation(0, 0, -2)], 1, true, false);

        using var picture = new SKBitmap(128, 128, SKColorType.Rgba8888, SKAlphaType.Premul);
        Assert.True(image.ReadPixels(picture.Info, picture.GetPixels(), picture.RowBytes, 0, 0));
        Assert.True(picture.GetPixel(64, 64).Blue < 60, $"no star in the middle: {picture.GetPixel(64, 64)}");
        Assert.True(picture.GetPixel(4, 4).Blue > 240, $"no wall at the corner: {picture.GetPixel(4, 4)}");
        Assert.True(picture.Pixels.Min(p => p.Red) > 250, $"darkest red {picture.Pixels.Min(p => p.Red)}");
    }
#endif
}

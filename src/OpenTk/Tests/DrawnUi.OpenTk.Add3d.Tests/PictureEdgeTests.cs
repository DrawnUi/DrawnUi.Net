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
        var scene = Scene3D.Load(Glb("", "{\"source\":0}", Picture(4, 1, (x, _) => Alphas[x])));

        Assert.Equal(Expected, scene.Images[0].Rgba.ToArray());
    }

    /// <summary>One triangle whose color is texture 0, with these pictures in the file.</summary>
    static byte[] Glb(string extensions, string texture, params byte[][] pictures)
    {
        using var bin = new MemoryStream();
        foreach (var v in new[] { 0f, 0, 0, 1, 0, 0, 0, 1, 0 })
            bin.Write(BitConverter.GetBytes(v));
        var views = new StringBuilder("{\"buffer\":0,\"byteLength\":36}");
        foreach (var picture in pictures)
        {
            views.Append($",{{\"buffer\":0,\"byteOffset\":{bin.Length},\"byteLength\":{picture.Length}}}");
            bin.Write(picture);
            while (bin.Length % 4 != 0)
                bin.WriteByte(0);
        }

        var images = string.Join(",", pictures.Select((_, i) => $"{{\"bufferView\":{i + 1},\"mimeType\":\"image/png\"}}"));
        var json = Encoding.UTF8.GetBytes($$"""
            {"asset":{"version":"2.0"},{{extensions}}"buffers":[{"byteLength":{{bin.Length}}}],"bufferViews":[{{views}}],"accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3","min":[0,0,0],"max":[1,1,0]}],"images":[{{images}}],"textures":[{{texture}}],"materials":[{"alphaMode":"BLEND","pbrMetallicRoughness":{"baseColorTexture":{"index":0} } }],"meshes":[{"primitives":[{"attributes":{"POSITION":0},"material":0}]}],"nodes":[{"mesh":0}],"scenes":[{"nodes":[0]}]}
            """);
        var length = json.Length;
        Array.Resize(ref json, (length + 3) / 4 * 4);
        json.AsSpan(length).Fill((byte)' ');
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
        return glb.ToArray();
    }

    const string WebpTexture = "{\"source\":0,\"extensions\":{\"EXT_texture_webp\":{\"source\":1}}}";

    [Fact]
    public void A_glb_takes_its_webp_picture_instead_of_the_fallback()
    {
        var png = Picture(2, 2, (_, _) => 255);

        var both = Scene3D.Load(Glb("\"extensionsUsed\":[\"EXT_texture_webp\"],", WebpTexture, png, Webp));
        Assert.Equal(Expected, both.Images[both.Materials[0].Texture].Rgba.ToArray());
        Assert.Equal(1, both.Images[0].Width);

        var only = Scene3D.Load(Glb("\"extensionsUsed\":[\"EXT_texture_webp\"],\"extensionsRequired\":[\"EXT_texture_webp\"],", "{\"extensions\":{\"EXT_texture_webp\":{\"source\":0}}}", Webp));
        Assert.Equal(Expected, only.Images[only.Materials[0].Texture].Rgba.ToArray());
    }

    /// <summary>A JPEG, 16 x 8, left half red and right half blue, that says the camera was turned by this orientation.</summary>
    static byte[] Turned(byte orientation)
    {
        using var bitmap = new SKBitmap(16, 8, SKColorType.Rgba8888, SKAlphaType.Opaque);
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 16; x++)
                bitmap.SetPixel(x, y, x < 8 ? SKColors.Red : SKColors.Blue);
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 100);
        var jpeg = data.ToArray();
        byte[] exif = [0xFF, 0xE1, 0, 34, .. "Exif\0\0MM\0*"u8, 0, 0, 0, 8, 0, 1, 1, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0, 0, 0, 0, 0];
        return [.. jpeg[..2], .. exif, .. jpeg[2..]];
    }

    [Fact]
    public void A_jpeg_of_a_turned_camera_stands_upright()
    {
        var plain = Scene3D.DecodeImage(Turned(1));
        Assert.Equal((16, 8), (plain.Width, plain.Height));

        // 6 = turned a quarter to the right: what was left is on top.
        var turned = Scene3D.DecodeImage(Turned(6));
        Assert.Equal((8, 16), (turned.Width, turned.Height));
        var pixels = turned.Rgba.ToArray();
        Assert.True(pixels[0] > 200 && pixels[2] < 60, "red on top");
        Assert.True(pixels[^4] < 60 && pixels[^2] > 200, "blue below");
    }

    [Fact]
    public void A_lossy_webp_is_read_and_a_broken_file_is_refused()
    {
        using var bitmap = new SKBitmap(32, 32, SKColorType.Rgba8888, SKAlphaType.Opaque);
        bitmap.Erase(Yellow);
        using var data = bitmap.Encode(SKEncodedImageFormat.Webp, 60);
        var lossy = data.ToArray();
        Assert.Equal("VP8 "u8.ToArray(), lossy[12..16]);
        var read = Scene3D.DecodeImage(lossy);
        Assert.Equal((32, 32), (read.Width, read.Height));
        var pixel = read.Rgba.ToArray()[..4];
        Assert.True(Math.Abs(pixel[0] - 255) < 12 && Math.Abs(pixel[1] - 217) < 12 && Math.Abs(pixel[2] - 26) < 16 && pixel[3] == 255, string.Join(",", pixel));

        Assert.Null(Scene3D.DecodeImage("not a picture"u8.ToArray()));
        Assert.Null(Scene3D.DecodeImage(Picture(4, 1, (_, _) => 255)[..20]));
        Assert.Null(Scene3D.DecodeImage([]));
    }

#if WORLD_BRIDGE
    static NativeWindow Window()
    {
        GLFWProvider.CheckForMainThread = false;
        var window = new NativeWindow(new NativeWindowSettings
        {
            StartVisible = false,
            StartFocused = false,
            ClientSize = new(64, 64),
            API = ContextAPI.OpenGL,
            APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core,
        });
        window.MakeCurrent();
        return window;
    }

    /// <summary>The middle of a picture put on a wall that fills the view, no light on it.</summary>
    static SKColor OnAWall(GRContext gr, byte[] file)
    {
        using var world = new World3DGl(gr);
        int wall = world.Add(Mesh3D.Cuboid(20, 20, .1f), Vector3.One);
        world.SetSurface(wall, unlit: true);
        world.SetMapFile(wall, World3DGl.Map.Base, file);
        var image = world.Render(64, 64, new Camera3D(new(0, 0, 3), Vector3.Zero, 45, .05f, 100), [Matrix4x4.Identity], 1, true, false);
        using var picture = new SKBitmap(64, 64, SKColorType.Rgba8888, SKAlphaType.Premul);
        Assert.True(image.ReadPixels(picture.Info, picture.GetPixels(), picture.RowBytes, 0, 0));
        return picture.GetPixel(32, 32);
    }

    [Fact]
    public void The_world_reads_its_pictures_with_the_apps_decoder()
    {
        using var window = Window();
        using var gr = GRContext.CreateGl();
        using var bitmap = new SKBitmap(32, 32, SKColorType.Rgba8888, SKAlphaType.Opaque);
        bitmap.Erase(Yellow);
        SKColor Seen(SKEncodedImageFormat format, int quality)
        {
            using var data = bitmap.Encode(format, quality);
            return OnAWall(gr, data.ToArray());
        }

        // The world's tone curve brightens it, the same for every format.
        var png = Seen(SKEncodedImageFormat.Png, 100);
        Assert.True(png.Red > 240 && png.Green > 200 && png.Blue < 120, $"{png}");
        foreach (var (format, quality) in new[] { (SKEncodedImageFormat.Jpeg, 95), (SKEncodedImageFormat.Webp, 100), (SKEncodedImageFormat.Webp, 60) })
        {
            var seen = Seen(format, quality);
            Assert.True(Math.Abs(seen.Red - png.Red) < 12 && Math.Abs(seen.Green - png.Green) < 12 && Math.Abs(seen.Blue - png.Blue) < 24, $"{format} {quality}: {seen}, png {png}");
        }

        using var world = new World3DGl(gr);
        int box = world.Add(Mesh3D.Cuboid(1, 1, 1), Vector3.One);
        Assert.Throws<ArgumentException>(() => world.SetMapFile(box, World3DGl.Map.Base, "not a picture"u8.ToArray()));
        Assert.Throws<InvalidDataException>(() => world.AddPicture(Picture(4, 4, (_, _) => 255)[..20]));
    }

    [Fact]
    public void A_glb_with_many_pictures_is_read_beside_the_frames()
    {
        using var window = Window();
        using var gr = GRContext.CreateGl();
        var pictures = Enumerable.Range(0, 24).Select(i => i % 2 == 0 ? Picture(64 + i, 64, (x, _) => (byte)(x * 3)) : Webp).ToArray();
        var texture = "{\"extensions\":{\"EXT_texture_webp\":{\"source\":1}}}";
        var glb = Glb("\"extensionsUsed\":[\"EXT_texture_webp\"],\"extensionsRequired\":[\"EXT_texture_webp\"],", texture, pictures);

        // Several at a time, each with its own threads in the native library.
        var files = new GlbFile3D[4];
        Parallel.For(0, files.Length, i => files[i] = GlbFile3D.Read(glb));

        using var world = new World3DGl(gr);
        foreach (var file in files)
            Assert.NotEmpty(world.ImportGlb(file).Parts);
    }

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

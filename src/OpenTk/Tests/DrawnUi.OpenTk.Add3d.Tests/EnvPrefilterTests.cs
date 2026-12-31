using System.Text;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using Xunit;
using Xunit.Abstractions;

namespace DrawnUi.Add3d;

/// <summary>
/// The environment's blurred levels and rough bands drawn on the GPU (env_prefilter_fs) against the CPU filter, the reference, from the
/// same half-float panorama: each level and each band within a small tolerance.
/// </summary>
public unsafe class EnvPrefilterTests(ITestOutputHelper output)
{
    const uint FRAMEBUFFER = 0x8D40, COLOR_ATTACHMENT0 = 0x8CE0, TEXTURE_2D = 0x0DE1, RGBA = 0x1908, FLOAT = 0x1406;

    [Fact]
    public void The_gpu_draws_the_levels_and_bands_the_cpu_filter_makes()
    {
        // A test thread is not the process' first one; GLFW on Windows works from any one thread that keeps the window.
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings
        {
            StartVisible = false,
            StartFocused = false,
            ClientSize = new(64, 64),
            API = ContextAPI.OpenGL,
            APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core,
        });
        window.MakeCurrent();

        // A sky with a small sun far brighter than the rest (what makes a mirror's lobe hard to sum), a coloured horizon, a dark floor.
        var raw = EnvReader.Read(Panorama(512, 256), 512, 1, filter: false);
        Assert.False(raw.Filtered);
        var cpu = EnvReader.Filtered(raw);
        var made = new Renderer3D().Prefilter(raw);
        Assert.NotNull(made);
        var (levels, rough) = made.Value;

        var worst = 0f;
        for (var k = 1; k <= raw.RoughMip; k++)
            worst = MathF.Max(worst, Compare($"level {k}", Read(levels, k, cpu.Levels[k].W, cpu.Levels[k].H), cpu.Levels[k].Px));
        var bands = Read(rough, 0, cpu.Rough.W, cpu.Rough.H);
        var band = EnvReader.BandW * EnvReader.BandH * 4;
        for (var b = 0; b < EnvReader.RoughBands; b++)
            worst = MathF.Max(worst, Compare($"band {b}", bands.AsSpan(b * band, band).ToArray(), cpu.Rough.Px.AsSpan(b * band, band).ToArray()));
        output.WriteLine($"worst mean relative error {worst:P2}");
    }

    [Fact]
    public void A_studio_panel_adds_its_light_where_it_stands()
    {
        var plain = EnvReader.Read(Panorama(256, 128), 256, 1, filter: false);
        var lit = EnvReader.Read(Panorama(256, 128), 256, 2, filter: false,
            [new StudioPanel(90, -10, 20, 10, new(5, 4, 3))]);
        float[] a = EnvReader.Float(plain.Levels[0].Px), b = EnvReader.Float(lit.Levels[0].Px);
        for (var y = 0; y < 128; y++)
            for (var x = 0; x < 256; x++)
            {
                float longitude = (x + 0.5f) * 360 / 256 - 180, elevation = 90 - (y + 0.5f) * 180 / 128;
                float dx = MathF.Abs(longitude - 90), dy = MathF.Abs(elevation + 10);
                var added = b[(y * 256 + x) * 3] - a[(y * 256 + x) * 3];
                if (dx < 8.9f && dy < 3.9f)
                    Assert.InRange(added, 4.9f, 5.1f);
                else if (dx > 10 || dy > 5)
                    Assert.Equal(0, added);
            }
    }

    /// <summary>The mean difference relative to the level's mean light, within 0.5 %; each pixel's relative to its own light (at least the mean),
    /// within 2 % (half floats, and a sample whose source level rounds the other way at the edge of a step).</summary>
    float Compare(string what, float[] gpu, ushort[] cpuHalf)
    {
        var cpu = EnvReader.Float(cpuHalf);
        Assert.Equal(cpu.Length, gpu.Length / 4 * 3);
        var mean = cpu.Average();
        double diff = 0, most = 0;
        for (int i = 0, j = 0; i < cpu.Length; i += 3, j += 4)
            for (var c = 0; c < 3; c++)
            {
                var d = Math.Abs(gpu[j + c] - cpu[i + c]);
                diff += d;
                most = Math.Max(most, d / Math.Max(cpu[i + c], mean));
            }
        float meanError = (float)(diff / cpu.Length / mean), worstPixel = (float)most;
        output.WriteLine($"{what}: mean light {mean:F3}, mean error {meanError:P2}, worst pixel {worstPixel:P2}");
        Assert.True(meanError < 0.005f, $"{what}: mean error {meanError:P2}");
        Assert.True(worstPixel < 0.02f, $"{what}: worst pixel {worstPixel:P2}");
        return meanError;
    }

    static float[] Read(uint texture, int level, int w, int h)
    {
        uint frame;
        Gl.glGenFramebuffers(1, &frame);
        Gl.glBindFramebuffer(FRAMEBUFFER, frame);
        Gl.glFramebufferTexture2D(FRAMEBUFFER, COLOR_ATTACHMENT0, TEXTURE_2D, texture, level);
        var px = new float[w * h * 4];
        fixed (float* p = px)
            Gl.glReadPixels(0, 0, w, h, RGBA, FLOAT, p);
        Gl.glBindFramebuffer(FRAMEBUFFER, 0);
        Gl.glDeleteFramebuffers(1, &frame);
        return px;
    }

    /// <summary>A flat (not run-length coded) Radiance file of <paramref name="w"/> x <paramref name="h"/>.</summary>
    static byte[] Panorama(int w, int h)
    {
        var bytes = new List<byte>(Encoding.ASCII.GetBytes($"#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y {h} +X {w}\n"));
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w, v = (y + 0.5f) / h;
                var d = EnvReader.Direction(u, v);
                var sun = Math.Max(0, System.Numerics.Vector3.Dot(d, System.Numerics.Vector3.Normalize(new(0.3f, 0.8f, 0.5f))));
                float r, g, b;
                if (v < 0.5f)
                    (r, g, b) = (0.4f + 0.6f * v, 0.6f + 0.4f * v, 1.2f - 0.6f * v);
                else
                    (r, g, b) = (0.15f + 0.1f * MathF.Sin(u * 40), 0.12f, 0.1f);
                var spot = MathF.Pow(sun, 400) * 300 + (u is > 0.2f and < 0.25f && v is > 0.3f and < 0.45f ? 4 : 0);
                bytes.AddRange(Rgbe(r + spot, g + spot * 0.9f, b + spot * 0.7f));
            }
        return bytes.ToArray();
    }

    static byte[] Rgbe(float r, float g, float b)
    {
        var m = Math.Max(r, Math.Max(g, b));
        if (m < 1e-32f)
            return [0, 0, 0, 0];
        var e = (int)MathF.Ceiling(MathF.Log2(m) + 1e-6f);
        var f = 256 / MathF.ScaleB(1, e);
        return [(byte)Math.Min(255, r * f), (byte)Math.Min(255, g * f), (byte)Math.Min(255, b * f), (byte)(e + 128)];
    }
}

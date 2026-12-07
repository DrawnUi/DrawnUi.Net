using System.Numerics;
using System.Text;
using DrawnUi.Add3d;
using Xunit;

namespace DrawnUi.Net.Tests.Add3d;

/// <summary>Reading HDR panoramas (port of DrawnUI for Rust drawnui-add3d src/env.rs tests).</summary>
public class Environment3DTests
{
    /// <summary>A flat-coded panorama of <paramref name="w"/> x <paramref name="h"/>, all one RGBE pixel.</summary>
    static byte[] Flat(int w, int h, byte[] rgbe)
    {
        var bytes = new List<byte>(Encoding.ASCII.GetBytes($"#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y {h} +X {w}\n"));
        for (var i = 0; i < w * h; i++)
            bytes.AddRange(rgbe);
        return bytes.ToArray();
    }

    [Fact]
    public void An_even_light_all_around_lights_every_side_alike()
    {
        // every pixel 128 * 2^(129 - 136) = 1.0
        var data = EnvReader.Read(Flat(128, 64, [128, 128, 128, 129]), 1024, 1);
        Assert.Equal((128, 64), (data.Levels[0].W, data.Levels[0].H));
        Assert.Equal((1, 1), (data.Levels[^1].W, data.Levels[^1].H));
        // Blurring an even light leaves it even, in every level and band.
        Assert.Equal((1, 64, 32 * EnvReader.RoughBands), (data.RoughMip, data.Rough.W, data.Rough.H));
        foreach (var px in new[] { data.Levels[1].Px, data.Rough.Px })
            for (var i = 0; i < px.Length; i += 4)
                Assert.InRange(px[i], 0x3c00 - 2, 0x3c00 + 2);
        foreach (var d in new[] { Vector3.UnitY, Vector3.UnitX, -Vector3.UnitY, -Vector3.UnitZ })
        {
            var b = EnvReader.Basis(d);
            var e = 0f;
            for (var k = 0; k < 9; k++)
                e += data.Sh[k * 4] * b[k];
            Assert.InRange(e, 0.98f, 1.02f);
        }
    }

    [Fact]
    public void Run_length_rows_read_as_flat_ones()
    {
        // One row of 8, coded: per channel a run of 8 equal bytes.
        var bytes = new List<byte>(Encoding.ASCII.GetBytes("#?RADIANCE\n\n-Y 1 +X 8\n")) { 2, 2, 0, 8 };
        foreach (var v in new byte[] { 64, 128, 32, 129 })
            bytes.AddRange([128 + 8, v]);
        var (at, w, h) = EnvReader.Header(bytes.ToArray());
        var rgb = new float[w * 3];
        EnvReader.Scanline(bytes.ToArray(), at, w, rgb, 0);
        Assert.Equal((8, 1), (w, h));
        Assert.Equal(new[] { 0.5f, 1f, 0.25f }, rgb[..3]);
    }
}

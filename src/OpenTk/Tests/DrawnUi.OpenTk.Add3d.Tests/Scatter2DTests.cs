using System.Numerics;
using Xunit;

namespace DrawnUi.Add3d;

public class Scatter2DTests
{
    static bool Filter(ScatterPoint p) => MathF.Abs(p.X) > 2 && p.Random(13) > .2f;

    [Fact]
    public void Matches_DrawnUi_for_Rust_bit_for_bit()
    {
        // Golden values from drawnui-add3d's Scatter2D (seed 7, 2000 attempts, spacing 2.5, same filter).
        var points = new Scatter2D(7, new(-30, -40), new(10, 50), 2.5f).Generate(2000, Filter);
        Assert.Equal(281, points.Count);
        (int, uint, uint, uint)[] expected = [
            (0, 0xc1eea438, 0xc1accc99, 0x3c549f40), (1, 0x409df152, 0xc18c1ef8, 0x3eded2ba),
            (3, 0xc1cdaca4, 0x41c6df7a, 0x3e17cb80), (4, 0xc1e65368, 0x420e6a32, 0x3e8119de),
            (5, 0xc1442ab4, 0x40b7e2d0, 0x3e81e706), (6, 0x40d6035d, 0xc21cb783, 0x3f0a893a),
            (1994, 0xc0c62d7f, 0xc1a7d729, 0x3f2568f2), (1949, 0xc1703046, 0xc200931e, 0x3ed5a974)];
        var picked = points.Take(6).Concat(points.AsEnumerable().Reverse().Take(2)).ToArray();
        for (int i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i], (picked[i].Index, BitConverter.SingleToUInt32Bits(picked[i].X),
                BitConverter.SingleToUInt32Bits(picked[i].Z), BitConverter.SingleToUInt32Bits(picked[i].Random(5))));
    }

    [Fact]
    public void Spacing_matches_brute_force_and_rejection_is_stable()
    {
        Scatter2D Domain(float spacing) => new(0, new(-30, -40), new(10, 50), spacing);
        var result = Domain(2.5f).Generate(2000, Filter);
        var expected = new List<ScatterPoint>();
        foreach (var p in Domain(0).Generate(2000, Filter))
            if (expected.All(q => Math.Pow((double)p.X - q.X, 2) + Math.Pow((double)p.Z - q.Z, 2) >= 6.25))
                expected.Add(p);
        Assert.Equal(expected, result);
        Assert.True(result.Count > 200);
        Assert.All(result, p => Assert.True(p.X >= -30 && p.X < 10 && p.Z >= -40 && p.Z < 50));
        Assert.Equal(Domain(2.5f).Generate(500, Filter), result.Take(Domain(2.5f).Generate(500, Filter).Count));

        var unit = new Scatter2D(42, Vector2.Zero, Vector2.One, 0);
        var all = unit.Generate(100);
        Assert.NotEqual(all, new Scatter2D(43, Vector2.Zero, Vector2.One, 0).Generate(100));
        foreach (var p in unit.Generate(100, p => p.Index % 2 == 0))
        {
            Assert.Equal(all[p.Index], p);
            Assert.InRange(p.Random(uint.MaxValue), 0f, 0.99999994f);
            Assert.NotEqual(p.Random(0), p.Random(1));
        }
        Assert.Empty(unit.Generate(100, _ => false));
        Assert.Throws<ArgumentException>(() => new Scatter2D(5, Vector2.One, Vector2.Zero, 1));
        Assert.Throws<ArgumentException>(() => new Scatter2D(5, Vector2.Zero, Vector2.One, float.NaN));
    }
}

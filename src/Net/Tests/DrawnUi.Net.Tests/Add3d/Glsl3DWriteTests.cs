using Xunit;
using DrawnUi.Add3d;

namespace DrawnUi.Net.Tests.Add3d;

public class Glsl3DWriteTests
{
    [Fact]
    public void Metal_light_arrays_use_full_slots_but_read_the_original_components()
    {
        var widths = new Dictionary<string, uint>();
        var fs = Glsl3D.PadLightArrays("""
            uniform float iLightKind[8];
            uniform vec3 iLightColor[8];
            uniform float iLightRange[8];
            uniform float2 iLightCone[8];
            lightAt(iLightKind[i], iLightColor[i], iLightRange[0], iLightCone[i]);
            """, widths);
        Assert.Contains("uniform vec4 iLightKind[8];", fs);
        Assert.Contains("uniform vec4 iLightRange[8];", fs);
        Assert.Contains("uniform vec4 iLightCone[8];", fs);
        Assert.Contains("uniform vec3 iLightColor[8];", fs);
        Assert.Contains("lightAt(iLightKind[i].x, iLightColor[i], iLightRange[0].x, iLightCone[i].xy);", fs);
        Assert.Equal(1u, widths["iLightKind"]);
        Assert.Equal(1u, widths["iLightRange"]);
        Assert.Equal(2u, widths["iLightCone"]);
    }

    /// <summary>The GL rule, one value at a time: element i / per, column k / rows 16 bytes apart, row k % rows.</summary>
    static void Reference(Span<byte> block, Glsl3D.Member m, ReadOnlySpan<float> values)
    {
        var per = (int)Math.Max(1, m.Rows * m.Columns);
        for (var i = 0; i < values.Length; i++)
        {
            uint e = (uint)(i / per), k = (uint)(i % per);
            if (e >= m.Count)
                break;
            var at = (int)(m.Offset + e * m.Stride + k / m.Rows * 16 + k % m.Rows * 4);
            if (at + 4 <= block.Length)
                BitConverter.TryWriteBytes(block.Slice(at, 4), values[i]);
        }
    }

    [Theory]
    [InlineData(0u, 1u, 1u, 1u, 16u, 1)]    // float
    [InlineData(16u, 3u, 1u, 1u, 16u, 3)]   // vec3
    [InlineData(32u, 4u, 1u, 1u, 16u, 4)]   // vec4
    [InlineData(48u, 4u, 4u, 1u, 64u, 16)]  // mat4
    [InlineData(64u, 3u, 3u, 1u, 48u, 9)]   // mat3, columns 16 bytes apart
    [InlineData(0u, 1u, 1u, 8u, 16u, 6)]    // float[8], fewer values given
    [InlineData(16u, 4u, 4u, 2u, 64u, 32)]  // mat4[2]
    [InlineData(0u, 2u, 1u, 3u, 16u, 6)]    // vec2[3]
    public void Bulk_write_matches_the_per_value_rule(uint offset, uint rows, uint columns, uint count, uint stride, int n)
    {
        var m = new Glsl3D.Member(offset, false, rows, columns, count, stride);
        var values = Enumerable.Range(1, n).Select(i => i * 1.5f).ToArray();
        var expected = new byte[256];
        var actual = new byte[256];
        Reference(expected, m, values);
        Glsl3D.Write(actual, m, values);
        Assert.Equal(expected, actual);
    }
}

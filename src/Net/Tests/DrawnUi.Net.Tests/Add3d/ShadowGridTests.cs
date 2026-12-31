using DrawnUi.Add3d;
using Xunit;

namespace DrawnUi.Net.Tests.Add3d;

public class ShadowGridTests
{
    [Fact]
    public void Each_grid_is_its_own_program_and_built_into_the_text()
    {
        var plain = Slots.Empty.Variant(false, 1);
        Assert.False(Programs3D.HasShadowGrid(Programs3D.SlotTexts(plain).Fs));
        Assert.False(Programs3D.HasShadowGrid(Programs3D.GroundFs));
        for (var grid = 1; grid <= 4; grid++)
        {
            var slots = Slots.Empty.Variant(false, 1, grid);
            Assert.NotEqual(plain, slots);
            Assert.Same(slots, Slots.Empty.Variant(false, 1, grid));
            Assert.Equal(grid, slots.Variant(true, 1, grid).ShadowGrid);
            Assert.True(Programs3D.HasShadowGrid(Programs3D.SlotTexts(slots).Fs));
            Assert.Contains($"#define DUI_SHADOW_GRID_{grid}\n", Programs3D.SlotTexts(slots).Fs);
            Assert.True(Programs3D.HasShadowGrid(Programs3D.GroundFsOf(grid)));
            Assert.Contains($"#define DUI_SHADOW_GRID_{grid}", Programs3D.GroundFsOf(grid));
        }
    }

    [Fact]
    public void Without_shadow_maps_there_is_no_grid()
    {
        Assert.Equal(0, Slots.Empty.Variant(false, 0, 3).ShadowGrid);
        Assert.Equal(Programs3D.GroundFs, Programs3D.GroundFsOf(0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Shadow_maps_are_asked_for_a_point_inside_the_triangle_and_bumps_keep_their_own(bool gl)
    {
        var (vs, fs, _) = Programs3D.SlotTexts(Slots.Empty.Variant(false, 1, 2), glSurface: gl);
        Assert.Contains("#define DUI_SHADOWS 1\n", vs);
        Assert.Contains("#define DUI_SHADOWS 1\n", fs);
        Assert.Contains("\ncentroid out highp vec4 v_shadow0;", vs);
        Assert.Contains("\ncentroid in highp vec4 v_shadow0;", fs);
        Assert.Contains("\nin vec3 v_pos;", fs);
        Assert.DoesNotContain("#define DUI_SHADOWS", Programs3D.SlotTexts(Slots.Empty, glSurface: gl).Vs);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData(1, 1)]
    [InlineData(4, 2)]
    [InlineData(9, 3)]
    [InlineData(16, 4)]
    [InlineData(10, 3)]
    public void Samples_give_taps_per_side(int? samples, int grid) => Assert.Equal(grid, Programs3D.ShadowGridOf(samples));
}

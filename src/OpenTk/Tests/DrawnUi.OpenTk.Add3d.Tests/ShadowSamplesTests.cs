using Xunit;

namespace DrawnUi.Add3d;

public class ShadowSamplesTests
{
    [Theory]
    [InlineData(-3, 1)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 4)]
    [InlineData(4, 4)]
    [InlineData(6, 4)]
    [InlineData(7, 9)]
    [InlineData(9, 9)]
    [InlineData(12, 9)]
    [InlineData(13, 16)]
    [InlineData(16, 16)]
    [InlineData(1000, 16)]
    public void Snaps_to_the_nearest_grid(int asked, int used)
        => Assert.Equal(used, Add3dSettings.SnapShadowSamples(asked));

    [Fact]
    public void App_wide_value_snaps_and_null_restores_defaults()
    {
        var was = Add3dSettings.ShadowSamples;
        try
        {
            Add3dSettings.ShadowSamples = 8;
            Assert.Equal(9, Add3dSettings.ShadowSamples);
            Add3dSettings.ShadowSamples = null;
            Assert.Null(Add3dSettings.ShadowSamples);
        }
        finally
        {
            Add3dSettings.ShadowSamples = was;
        }
    }
}

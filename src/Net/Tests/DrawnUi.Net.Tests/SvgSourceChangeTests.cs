using DrawnUi.Controls;
using DrawnUi.Draw;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>SkiaSvg reports a file it cannot load, and an emptied Source shows nothing.</summary>
public class SvgSourceChangeTests
{
    private static async Task<bool> Until(Func<bool> done)
    {
        for (var i = 0; i < 300 && !done(); i++)
            await Task.Delay(10);
        return done();
    }

    [Fact]
    public async Task Missing_file_raises_Error_every_time()
    {
        for (var i = 0; i < 2; i++)
        {
            Exception? error = null;
            var loaded = false;
            var svg = new SkiaSvg();
            svg.Error += (_, e) => error = e;
            svg.Success += (_, _) => loaded = true;

            svg.Source = "Assets/no-such-file.svg";

            Assert.True(await Until(() => error != null));
            Assert.False(loaded);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Emptied_Source_removes_the_picture(string? empty)
    {
        var svg = new SkiaSvg { Source = "Assets/red-square.svg" };
        Assert.True(await Until(() => svg.Svg != null));

        svg.Source = empty!;

        Assert.Null(svg.Svg);
        Assert.False(svg.HasContent);

        svg.Source = "Assets/red-square.svg";
        Assert.True(await Until(() => svg.Svg != null));
    }

    [Fact]
    public async Task A_file_that_arrives_after_Source_was_emptied_is_not_shown()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".svg"); // not in the text cache yet
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "red-square.svg"), path);
        try
        {
            var svg = new SkiaSvg { Source = path };
            svg.Source = null!;
            await Task.Delay(300);
            Assert.Null(svg.Svg);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

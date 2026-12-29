using DrawnUi.Controls;
using DrawnUi.Draw;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// AutoCache = false on a scroll or drawer leaves the cache the app chose, in whatever order it is set with the content:
/// native fields inside need it off (a cached parent hides them).
/// </summary>
public class AutoCacheOffTests
{
    [Theory]
    [InlineData(SkiaCacheType.None)]
    [InlineData(SkiaCacheType.Image)]
    public void Scroll_AutoCacheOff_AfterContent_GivesBackTheAppsCache(SkiaCacheType chosen)
    {
        var scroll = new SkiaScroll { UseCache = chosen, Content = new SkiaLayer() };
        scroll.Content = new SkiaLayer();

        scroll.AutoCache = false;

        Assert.Equal(chosen, scroll.UseCache);
    }

    [Theory]
    [InlineData(SkiaCacheType.None)]
    [InlineData(SkiaCacheType.Image)]
    public void Drawer_AutoCacheOff_AfterContent_GivesBackTheAppsCache(SkiaCacheType chosen)
    {
        var drawer = new SkiaDrawer { UseCache = chosen, Content = new SkiaLayer() };
        drawer.Content = new SkiaLayer();

        drawer.AutoCache = false;

        Assert.Equal(chosen, drawer.UseCache);
    }
}
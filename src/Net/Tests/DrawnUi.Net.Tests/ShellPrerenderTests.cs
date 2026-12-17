using DrawnUi.Models;
using DrawnUi.Controls;
using System.Text.RegularExpressions;
using DrawnUi.Draw;
using DrawnUi.Infrastructure;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>SEO Pre-render's output: links inside the site's folder, one of each head tag, an export boundary, problems
/// stopping the run before anything is written, owner files kept, repeatable runs.</summary>
public class ShellPrerenderTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "dui-prerender-" + Guid.NewGuid().ToString("N"));

    public ShellPrerenderTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    const string Plain = "<!DOCTYPE html>\n<html>\n<head>\n<meta charset=\"utf-8\">\n<title>Site</title>\n</head>\n<body>\n<canvas></canvas>\n</body>\n</html>\n";

    static SkiaLabel Text(string text) => new(text) { AccessibilityRole = Aria.RoleText };

    static Func<SkiaControl> App(Action<SkiaShell> setup = null) => () =>
    {
        var shell = new SkiaShell
        {
            RootContent = new SkiaStack { Children = { Text("Home screen of the test app with a long enough sentence") } },
            Routes = new Dictionary<string, Func<ShellArguments, SkiaControl>>
            {
                ["alpha"] = _ => new SkiaStack { Children = { Text("Alpha screen text, long enough to be the page's description") } },
                ["beta"] = _ => new SkiaStack { Children = { Text("Beta screen text, long enough to be the page's description too") } },
            },
            Titles = new Dictionary<string, string> { ["alpha"] = "Alpha", ["beta"] = "Beta" },
        };
        setup?.Invoke(shell);
        return shell;
    };

    string Write(string html)
    {
        File.WriteAllText(Path.Combine(_dir, "index.html"), html);
        return _dir;
    }

    string Read(string path) => File.ReadAllText(Path.Combine(_dir, path));

    static int Count(string html, string pattern) => Regex.Matches(html, pattern, RegexOptions.IgnoreCase).Count;

    [Theory]
    [InlineData("https://example.org/")]
    [InlineData("https://example.org/app/")]
    public void Links_StayInsideTheSiteFolder(string site)
    {
        ShellPrerender.Run("Test", App(), Write(Plain), site);
        foreach (var slug in new[] { "", "alpha/", "beta/" })
        {
            var html = Read(slug + "index.html");
            var pageUrl = new Uri(site + slug);
            var baseHref = Regex.Match(html, "<base href=\"([^\"]*)\"").Groups[1].Value;
            var baseUrl = baseHref.Length > 0 ? new Uri(pageUrl, baseHref) : pageUrl;
            var links = Regex.Matches(html, "<a href=\"([^\"]*)\"").Select(m => new Uri(baseUrl, m.Groups[1].Value).ToString()).ToList();
            Assert.Equal(3, links.Count);
            Assert.All(links, l => Assert.StartsWith(site, l));
            Assert.Contains(site + "beta/", links);
            Assert.True(Count(html, "<base\\b") <= 1);
        }
    }

    [Fact]
    public void AbsoluteBase_IsKept_RelativeBase_IsReplaced()
    {
        ShellPrerender.Run("Test", App(), Write(Plain.Replace("<head>", "<head><base href=\"/app/\">")), "https://example.org/app/");
        var page = Read("alpha/index.html");
        Assert.Equal(1, Count(page, "<base\\b"));
        Assert.Contains("<base href=\"/app/\">", page);

        Directory.Delete(_dir, true);
        Directory.CreateDirectory(_dir);
        ShellPrerender.Run("Test", App(), Write(Plain.Replace("<head>", "<head><base href=\"./\">")), "https://example.org/");
        page = Read("alpha/index.html");
        Assert.Equal(1, Count(page, "<base\\b"));
        Assert.Contains("<base href=\"../\">", page);
    }

    [Fact]
    public void AnyTemplateForm_GivesOneOfEachTag()
    {
        var template = "<!DOCTYPE html>\n<HTML>\n<HEAD lang='en'>\n<TITLE>Site</TITLE>\n<meta name='description' content='site text'>\n"
                       + "<meta property='og:title' content='Site'>\n<meta property='og:image:width' content='800'>\n<LINK REL='canonical' HREF='https://example.org/'>\n</HEAD>\n<BODY class='x'>\n</BODY>\n</HTML>\n";
        ShellPrerender.Run("Test", App(s => s.WithPageMeta(("beta", new PageMeta().WithImage("b.jpg", "Beta picture")))), Write(template), "https://example.org/");
        foreach (var slug in new[] { "alpha/", "beta/" })
        {
            var html = Read(slug + "index.html");
            Assert.Equal(1, Count(html, "<title\\b"));
            Assert.Equal(1, Count(html, "name=['\"]description['\"]"));
            Assert.Equal(1, Count(html, "rel=['\"]canonical['\"]"));
            Assert.Equal(1, Count(html, "og:title['\"]"));
            Assert.Contains("<meta name=\"dui-route\"", html);
        }
        var beta = Read("beta/index.html");
        Assert.Contains("content=\"https://example.org/b.jpg\"", beta);
        Assert.Contains("og:image:alt\" content=\"Beta picture\"", beta);
        Assert.Equal(0, Count(beta, "og:image:width"));
    }

    [Fact]
    public void ExcludedRoute_GetsNoPageNoLinkNoSitemap()
    {
        ShellPrerender.Run("Test", App(s => s.WithPageMeta(("beta", new PageMeta().WithExport(false)))), Write(Plain), "https://example.org/");
        Assert.False(Directory.Exists(Path.Combine(_dir, "beta")));
        Assert.DoesNotContain("beta", Read("index.html").Split("<nav>")[1]);
        Assert.DoesNotContain("beta", Read("sitemap.xml"));
    }

    [Theory]
    [InlineData("alpha", "東京")]
    [InlineData("beta", "Alpha")]
    public void BadAddress_StopsTheRunBeforeWriting(string route, string address)
    {
        Write(Plain);
        var ex = Assert.Throws<PrerenderException>(() =>
            ShellPrerender.Run("Test", App(s => s.WithPageMeta((route, new PageMeta(address)))), _dir, "https://example.org/"));
        Assert.Contains(route, ex.Message);
        Assert.Equal(Plain, Read("index.html"));
        Assert.False(File.Exists(Path.Combine(_dir, "sitemap.xml")));
    }

    [Fact]
    public void OwnerFiles_AreKept_AndListed()
    {
        Write(Plain);
        File.WriteAllText(Path.Combine(_dir, "sitemap.xml"), "<urlset>owner</urlset>");
        Directory.CreateDirectory(Path.Combine(_dir, "beta"));
        File.WriteAllText(Path.Combine(_dir, "beta", "index.html"), "owner page");
        Assert.Throws<PrerenderException>(() => ShellPrerender.Run("Test", App(), _dir, "https://example.org/"));
        Assert.Equal("owner page", Read("beta/index.html"));

        File.Delete(Path.Combine(_dir, "beta", "index.html"));
        ShellPrerender.Run("Test", App(), _dir, "https://example.org/");
        Assert.Equal("<urlset>owner</urlset>", Read("sitemap.xml"));
        var robots = Read("robots.txt");
        Assert.Contains("Sitemap: https://example.org/sitemap.xml", robots);
        Assert.Contains("Sitemap: https://example.org/sitemap-pages.xml", robots);
    }

    [Fact]
    public void SecondRun_IsTheSame_StalePagesGo_CompressedCopiesGo()
    {
        Write(Plain);
        File.WriteAllText(Path.Combine(_dir, "index.html.br"), "old");
        ShellPrerender.Run("Test", App(), _dir, "https://example.org/app/");
        Assert.False(File.Exists(Path.Combine(_dir, "index.html.br")));
        Assert.Contains("Disallow: /app/*.wasm", Read("robots.txt"));
        var first = Read("alpha/index.html");
        ShellPrerender.Run("Test", App(), _dir, "https://example.org/app/");
        Assert.Equal(first, Read("alpha/index.html"));

        ShellPrerender.Run("Test", App(s => s.WithPageMeta(("alpha", new PageMeta().WithExport(false)))), _dir, "https://example.org/app/");
        Assert.False(Directory.Exists(Path.Combine(_dir, "alpha")));
        Assert.True(File.Exists(Path.Combine(_dir, "beta", "index.html")));
    }

    [Fact]
    public void Description_CountsCharactersNotBytes()
    {
        var cjk = "東京の地下鉄は世界で一番便利な交通手段の一つです。毎日たくさんの人が利用しています。駅もきれいです。"; // 50 characters
        ShellPrerender.Run("Test", () => new SkiaShell
        {
            RootContent = new SkiaStack { Children = { Text("Home") } },
            Routes = new Dictionary<string, Func<ShellArguments, SkiaControl>> { ["tokyo"] = _ => new SkiaStack { Children = { Text(cjk) } } },
            Titles = new Dictionary<string, string> { ["tokyo"] = "Tokyo" },
        }, Write(Plain), "https://example.org/");
        Assert.Contains($"name=\"description\" content=\"{cjk}\"", Read("tokyo/index.html"));
    }

    [Fact]
    public void RouteThatNeverOpens_StopsTheRun()
    {
        Write(Plain);
        var ex = Assert.Throws<PrerenderException>(() => ShellPrerender.Run("Test", App(s =>
            s.Routes["broken"] = _ => throw new InvalidOperationException("needs arguments")), _dir, "https://example.org/"));
        Assert.Contains("\"broken\" did not open", ex.Message);
        Assert.Equal(Plain, Read("index.html"));
    }

    [Theory]
    [InlineData("/", "https://example.org/app/", false)]
    [InlineData("/app/", "https://example.org/app/", true)]
    [InlineData("https://other.org/app/", "https://example.org/app/", false)]
    [InlineData("/", "https://example.org/", true)]
    [InlineData("//other.org/app/", "https://example.org/app/", false)]
    public void AbsoluteBase_MustMatchTheSiteFolder(string baseHref, string site, bool ok)
    {
        var html = Plain.Replace("<head>", $"<head><base href=\"{baseHref}\">");
        Write(html);
        if (ok)
            ShellPrerender.Run("Test", App(), _dir, site);
        else
        {
            var ex = Assert.Throws<PrerenderException>(() => ShellPrerender.Run("Test", App(), _dir, site));
            Assert.Contains("DRAWNUI_SITE_URL", ex.Message);
            Assert.Equal(html, Read("index.html"));
        }
    }
}

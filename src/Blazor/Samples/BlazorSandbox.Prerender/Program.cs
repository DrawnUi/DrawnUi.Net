extern alias Engine;

using System.Net;
using System.Text.RegularExpressions;
using BlazorSandbox.Layout;
using DrawnUi.Views;
using Engine::DrawnUi.Draw;
using Engine::DrawnUi.Infrastructure;
using Engine::DrawnUi.Models;
using HtmlAgilityPack;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

var folder = Environment.GetEnvironmentVariable("DRAWNUI_PRERENDER")
    ?? throw new InvalidOperationException("Set DRAWNUI_PRERENDER to published wwwroot.");
var site = Environment.GetEnvironmentVariable("DRAWNUI_SITE_URL")
    ?? throw new InvalidOperationException("Set DRAWNUI_SITE_URL to public sandbox URL.");

// Razor owns browser routing. Build a publish-only shell from public menu entries and
// their actual rendered documentation, including Razor expressions and C# snippets.
var routes = typeof(BlazorSandbox.App).Assembly.GetTypes()
    .SelectMany(type => type.GetCustomAttributes(typeof(RouteAttribute), false)
        .Cast<RouteAttribute>().Select(route => (Path: route.Template.Trim('/'), Type: type)))
    .ToDictionary(r => r.Path, r => r.Type);
await using var services = new ServiceCollection().AddLogging()
    .AddSingleton<IComponentActivator, StaticComponents>()
    .AddSingleton<IJSRuntime, StaticJs>()
    .AddSingleton<HttpClient>()
    .BuildServiceProvider();

var pages = new Dictionary<string, Article>();
await using (var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>()))
{
    foreach (var link in NavMenuItems.PublicPages)
    {
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync(routes[link.Href], ParameterView.Empty)).ToHtmlString());
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        var blocks = doc.DocumentNode.Descendants()
            .Where(n => n.Name is "h1" or "h2" or "h3" or "p" or "li")
            .Select(n => (Heading: n.Name.StartsWith('h'), Text: Regex.Replace(WebUtility.HtmlDecode(n.InnerText), @"\s+", " ").Trim()))
            .Where(b => b.Text.Length > 0).ToArray();
        var title = blocks.First(b => b.Heading).Text;
        var samples = doc.DocumentNode.Descendants("pre")
            .Select(n => WebUtility.HtmlDecode(n.InnerText)).ToArray();
        pages.Add(link.Href, new Article(title, blocks, samples));
    }
}

SkiaControl Build()
{
    var shell = new SkiaShell { ShowNavBar = false, RootContent = pages[""].Content() };
    foreach (var (route, article) in pages)
    {
        if (route.Length > 0)
        {
            shell.Routes.Add(route, _ => article.Content());
            shell.Titles.Add(route, article.Title);
        }
        shell.PageMeta.Add(route, new PageMeta(route).WithTitle(article.Title)
            .WithImage("og.jpg", "DrawnUI.NET for Blazor"));
    }
    return shell;
}

var results = ShellPrerender.Run("DrawnUI Blazor Sandbox", Build, folder, site, 960, 960);
foreach (var page in results)
{
    var path = Path.Combine(folder, page.Slug, "index.html");
    var html = File.ReadAllText(path);
    var article = pages[page.Route];
    if (page.Slug != page.Route || !html.Contains("<h1>") || !html.Contains("<meta name=\"description\""))
        throw new InvalidOperationException($"Check static content for {path}");
    // Keep whitespace and escaping of code examples. Accessibility labels represent plain text.
    if (article.Samples.Length > 0)
    {
        var code = string.Concat(article.Samples.Select(s => $"<pre><code>{WebUtility.HtmlEncode(s)}</code></pre>\n"));
        File.WriteAllText(path, html.Insert(html.IndexOf("</main>", StringComparison.Ordinal), code));
    }
}

record Article(string Title, (bool Heading, string Text)[] Blocks, string[] Samples)
{
    public SkiaControl Content()
    {
        var stack = new SkiaStack();
        foreach (var block in Blocks)
            stack.Children.Add(new SkiaLabel(block.Text) { AccessibilityRole = block.Heading ? Aria.RoleHeading : Aria.RoleText });
        return stack;
    }
}

// Browser surfaces require a live WebGL context. Keep component references and
// parameters valid while rendering just the surrounding article on desktop.
sealed class StaticComponents : IComponentActivator
{
    public IComponent CreateInstance(Type type) =>
        type == typeof(Canvas) ? new StaticCanvas() :
        type == typeof(AspectLockedCanvas) ? new StaticGameCanvas() :
        (IComponent)Activator.CreateInstance(type)!;
}
sealed class StaticCanvas : Canvas
{
    protected override void BuildRenderTree(RenderTreeBuilder builder) { }
}
sealed class StaticGameCanvas : AspectLockedCanvas
{
    protected override void BuildRenderTree(RenderTreeBuilder builder) { }
}
sealed class StaticJs : IJSRuntime
{
    public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new NotSupportedException(identifier);
    public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => throw new NotSupportedException(identifier);
}

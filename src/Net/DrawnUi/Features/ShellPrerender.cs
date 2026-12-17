using System.Text;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;

namespace DrawnUi.Infrastructure;

/// <summary>
/// Static pre-render of a web app for search engines, the same as DrawnUI for Rust: with
/// <c>DRAWNUI_PRERENDER=&lt;web folder&gt;</c> the app's content is drawn headless once per <see cref="SkiaShell"/> route and
/// each page's accessibility tree is written as plain HTML into the built web page (<c>&lt;folder&gt;/index.html</c> and
/// <c>&lt;folder&gt;/&lt;address&gt;/index.html</c>). The browser shows the canvas over it and removes it once the live
/// overlay exists, so the running app pays nothing for it. <c>DRAWNUI_SITE_URL=https://example.com/app/</c> adds
/// canonical links, link preview addresses and a <c>sitemap.xml</c>. Per-page settings: <see cref="SkiaShell.PageMeta"/>.
/// </summary>
public static class ShellPrerender
{
    const string Start = "<!--dui-static-->";
    const string End = "<!--/dui-static-->";
    const string SitemapMark = "<!-- drawnui prerender -->";

    /// <summary>
    /// When <c>DRAWNUI_PRERENDER</c> is set: writes the pages and answers true (the app exits then); otherwise false.
    /// </summary>
    /// <param name="title">The app's name, added to every page title ("Pong - DrawnUI for Blazor").</param>
    /// <param name="makeContent">Builds the app's content; it holds a <see cref="SkiaShell"/>. Called once per page.</param>
    public static bool RunIfRequested(string title, Func<SkiaControl> makeContent, int width = 1280, int height = 800)
    {
        var folder = Environment.GetEnvironmentVariable("DRAWNUI_PRERENDER");
        if (string.IsNullOrWhiteSpace(folder))
            return false;
        Run(title, makeContent, folder, Environment.GetEnvironmentVariable("DRAWNUI_SITE_URL"), width, height);
        return true;
    }

    /// <summary>Writes the pages into <paramref name="folder"/>, which holds the built index.html.</summary>
    public static void Run(string title, Func<SkiaControl> makeContent, string folder, string siteUrl = null, int width = 1280, int height = 800)
    {
        var page = Path.Combine(folder, "index.html");
        // The built page as it was before the first pre-render: every run starts from it.
        var kept = Path.Combine(folder, "index.template.html");
        var built = File.ReadAllText(page);
        if (!built.Contains(Start) || !File.Exists(kept))
            File.WriteAllText(kept, built);
        var template = Strip(File.ReadAllText(kept));
        string site = string.IsNullOrWhiteSpace(siteUrl) ? null : siteUrl.Trim().TrimEnd('/') + "/";

        var (nodes, shell) = Render(makeContent, width, height, "");
        var metas = shell?.PageMeta ?? new Dictionary<string, PageMeta>();
        var home = metas.TryGetValue("", out var h) ? h : new PageMeta();

        // Each route's folder: the app's address, else one made from its title; only names that can be a folder, each once.
        var pages = new List<(string Route, string Title, PageMeta Meta, string Slug)>();
        foreach (var route in shell?.Routes.Keys ?? Enumerable.Empty<string>())
        {
            if (string.IsNullOrEmpty(route))
                continue;
            var navTitle = shell.Titles.TryGetValue(route, out var t) ? t : route;
            var meta = metas.TryGetValue(route, out var m) ? m : new PageMeta();
            var slug = Slugify(string.IsNullOrEmpty(meta.Address) ? navTitle : meta.Address);
            if (slug.Length > 0 && pages.All(p => p.Slug != slug))
                pages.Add((route, navTitle, meta, slug));
        }
        var links = pages.Select(p => (p.Slug, p.Title)).ToList();
        var sitemap = new List<string> { "" };

        // The home page keeps the site's own title (and its link preview titles) unless the app set one.
        var homeTitle = home.Title.Length > 0 ? $"{home.Title} - {title}" : template.Contains("<title>") ? "" : title;
        File.WriteAllText(page, Fill(template, homeTitle, home, nodes, links, "", null, site));
        // dotnet publish wrote compressed copies of the old page: a server that prefers them would serve it without the text
        File.Delete(page + ".br");
        File.Delete(page + ".gz");
        foreach (var p in pages)
        {
            var (routeNodes, _) = Render(makeContent, width, height, p.Route);
            var dir = Path.Combine(folder, p.Slug);
            Directory.CreateDirectory(dir);
            var pageTitle = $"{(p.Meta.Title.Length > 0 ? p.Meta.Title : p.Title)} - {title}";
            File.WriteAllText(Path.Combine(dir, "index.html"), Fill(template, pageTitle, p.Meta, routeNodes, links, "../", (p.Slug, p.Route), site));
            sitemap.Add(p.Slug + "/");
        }

        // Crawlers read the pages' HTML; the app's wasm (megabytes) only makes their renderer give up on the page.
        // A site's own robots.txt stays.
        var robots = Path.Combine(folder, "robots.txt");
        if (!File.Exists(robots) || File.ReadAllText(robots).Contains("drawnui prerender"))
        {
            var map = site == null ? "" : $"Sitemap: {site}sitemap.xml\n";
            File.WriteAllText(robots, $"# drawnui prerender\nUser-agent: *\nDisallow: /*.wasm\n{map}");
        }
        if (site != null)
        {
            var urls = string.Concat(sitemap.Select(p => $"  <url><loc>{Esc(site + p)}</loc></url>\n"));
            // A site's own sitemap stays; ours goes next to it for the site to list or merge.
            var own = Path.Combine(folder, "sitemap.xml");
            var name = File.Exists(own) && !File.ReadAllText(own).Contains(SitemapMark) ? "sitemap-pages.xml" : "sitemap.xml";
            File.WriteAllText(Path.Combine(folder, name),
                $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n{SitemapMark}\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n{urls}</urlset>\n");
        }
        Console.WriteLine($"drawnui prerender: {pages.Count + 1} pages in {folder}");
    }

    /// <summary>Draws fresh content at <paramref name="route"/> for five seconds of frames (page transitions done) and
    /// answers its last accessibility snapshot and its shell.</summary>
    static (AccessibilityNode[] Nodes, SkiaShell Shell) Render(Func<SkiaControl> makeContent, int width, int height, string route)
    {
        using var host = new HeadlessCanvasHost(width, height);
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
        var content = makeContent();
        host.Canvas.Content = content;
        host.AdvanceFrames(10);
        var shell = FindShell(content);
        if (route.Length > 0 && shell != null)
            _ = shell.GoToAsync(route, animated: false);
        host.AdvanceFrames(300);
        return (host.Canvas.AccessibilityManager.Snapshot, shell);
    }

    static SkiaShell FindShell(SkiaControl control)
    {
        if (control is SkiaShell shell)
            return shell;
        foreach (var child in control.Views)
        {
            if (FindShell(child) is { } found)
                return found;
        }
        return null;
    }

    /// <summary>The template without an earlier pre-render (it can run on its own output).</summary>
    static string Strip(string page)
    {
        while (true)
        {
            int a = page.IndexOf(Start, StringComparison.Ordinal), b = page.IndexOf(End, StringComparison.Ordinal);
            if (a < 0 || b < a)
                return page;
            page = page.Remove(a, b + End.Length - a);
        }
    }

    /// <summary>At most <paramref name="max"/> characters, cut at a word with "…".</summary>
    static string Clip(string text, int max)
    {
        if (text.Length <= max)
            return text;
        var cut = text[..max];
        var end = cut.LastIndexOf(' ');
        return (end < 0 ? cut : cut[..end]).TrimEnd(',', ';', ':', '.', ' ') + "…";
    }

    /// <summary>A folder name from a title: lowercase letters and digits, words joined by "-" ("Tooltips &amp; Menus": tooltips-menus).</summary>
    public static string Slugify(string text)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        foreach (var c in text.ToLowerInvariant())
        {
            if (c < 128 && char.IsLetterOrDigit(c))
                word.Append(c);
            else if (word.Length > 0)
            {
                words.Add(word.ToString());
                word.Clear();
            }
        }
        if (word.Length > 0)
            words.Add(word.ToString());
        return string.Join("-", words);
    }

    /// <summary>Removes the tag that holds <paramref name="needle"/>, if any.</summary>
    static string RemoveTag(string page, string needle)
    {
        var at = page.IndexOf(needle, StringComparison.Ordinal);
        if (at < 0)
            return page;
        var a = page.LastIndexOf('<', at);
        var b = page.IndexOf('>', at);
        return a < 0 || b < 0 ? page : page.Remove(a, b + 1 - a);
    }

    static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    static readonly HashSet<string> Buttons = new() { Aria.RoleButton, Aria.RoleLink, Aria.RoleTab, Aria.RoleMenuItem };
    static readonly HashSet<string> Inputs = new() { Aria.RoleTextBox, Aria.RoleSearchBox, Aria.RoleScrollBar, Aria.RoleSlider };

    /// <summary>The page's HTML: the head gets title, description, canonical, link previews (and for a route page its
    /// base and route), the body starts with the content and links to every route.</summary>
    static string Fill(string template, string title, PageMeta meta, AccessibilityNode[] nodes, List<(string Slug, string Title)> routes,
        string prefix, (string Slug, string Route)? route, string site)
    {
        // A page with its own <main> (a site around the canvas) keeps it the only one.
        var (open, close) = template.Contains("<main") ? ("<div>", "</div>") : ("<main>", "</main>");
        var body = new StringBuilder($"<div id=\"dui-static\" style=\"position:absolute;left:0;top:0;width:100%;z-index:-1\">\n{open}\n");
        var heading = false;
        var last = "";
        var description = "";
        foreach (var n in nodes)
        {
            var label = n.Label?.Trim() ?? "";
            if (label.Length == 0 || label == last)
                continue;
            last = label;
            var text = Esc(label);
            var role = n.Role ?? "";
            string line;
            if (role == Aria.RoleHeading && !heading)
            {
                heading = true;
                line = $"<h1>{text}</h1>";
            }
            else if (role == Aria.RoleHeading)
                line = $"<h2>{text}</h2>";
            else if (role == Aria.RoleImg)
                line = $"<p role=\"img\" aria-label=\"{text}\"></p>";
            else if (Buttons.Contains(role))
                line = $"<button type=\"button\">{text}</button>";
            else if (Inputs.Contains(role))
                continue;
            else
            {
                if (description.Length == 0 && meta.Description.Length == 0 && label.Length > 40)
                    description = Clip(label, 160);
                line = $"<p>{text}</p>";
            }
            body.Append(line).Append('\n');
        }
        body.Append(close).Append("\n<nav>\n").Append($"<a href=\"{prefix}\">Home</a>\n");
        foreach (var (slug, t) in routes)
            body.Append($"<a href=\"{prefix}{slug}/\">{Esc(t)}</a>\n");
        body.Append("</nav>\n</div>\n");

        if (meta.Description.Length > 0)
            description = meta.Description;
        else if (route == null && template.Contains("name=\"description\""))
            description = ""; // the home page keeps the site's own description

        var head = new StringBuilder();
        // Blazor's absolute <base href="/"> already works one folder deep; a relative one needs the prefix
        if (route != null && !template.Contains("<base href=\"/"))
            head.Append($"<base href=\"{prefix}\">\n");
        if (description.Length > 0)
            head.Append($"<meta name=\"description\" content=\"{Esc(description)}\">\n");
        var url = site == null ? null : site + (route == null ? "" : route.Value.Slug + "/");
        if (url != null)
            head.Append($"<link rel=\"canonical\" href=\"{Esc(url)}\">\n");
        // Link previews (Open Graph, X): this page's own title, text, address and picture; a relative picture is made
        // absolute with the site's address.
        var image = meta.Image.Length == 0 ? "" : meta.Image.Contains("://") ? meta.Image : (site ?? prefix) + meta.Image.TrimStart('/');
        var shared = new List<(string Attr, string Key, string Value)>();
        if (title.Length > 0)
        {
            shared.Add(("property", "og:title", title));
            shared.Add(("name", "twitter:title", title));
        }
        if (description.Length > 0)
        {
            shared.Add(("property", "og:description", description));
            shared.Add(("name", "twitter:description", description));
        }
        if (url != null)
            shared.Add(("property", "og:url", url));
        if (image.Length > 0)
        {
            shared.Add(("property", "og:image", image));
            shared.Add(("name", "twitter:image", image));
        }
        foreach (var (attr, key, value) in shared)
            head.Append($"<meta {attr}=\"{key}\" content=\"{Esc(value)}\">\n");
        if (route != null)
            head.Append($"<script>window.duiRoute = \"#/{route.Value.Route}\";</script>\n");

        var result = template;
        // The template's own description and canonical give way to the page's.
        if (description.Length > 0)
            result = RemoveTag(result, "name=\"description\"");
        if (site != null)
            result = RemoveTag(result, "rel=\"canonical\"");
        foreach (var (attr, key, _) in shared)
            result = RemoveTag(result, $"{attr}=\"{key}\"");
        // The title: replaced, else added; an empty one keeps the page's own.
        if (title.Length > 0)
        {
            var tag = $"<title>{Esc(title)}</title>";
            int a = result.IndexOf("<title>", StringComparison.Ordinal), b = result.IndexOf("</title>", StringComparison.Ordinal);
            if (a >= 0 && b > a)
                result = result.Remove(a, b + "</title>".Length - a).Insert(a, tag);
            else
                head.Append(tag);
        }
        var headAt = result.IndexOf("<head>", StringComparison.Ordinal);
        if (headAt >= 0)
            result = result.Insert(headAt + "<head>".Length, $"\n{Start}\n{head}{End}");
        var bodyAt = result.IndexOf("<body", StringComparison.Ordinal);
        if (bodyAt >= 0)
        {
            var gt = result.IndexOf('>', bodyAt);
            result = result.Insert(gt + 1, $"\n{Start}\n{body}{End}");
        }
        return result;
    }
}

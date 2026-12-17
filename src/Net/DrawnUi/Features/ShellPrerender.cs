using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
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
    const string Generator = "<meta name=\"generator\" content=\"drawnui prerender\">";

    static readonly Regex HeadTag = new(@"<head\b[^>]*>", RegexOptions.IgnoreCase);
    static readonly Regex BodyTag = new(@"<body\b[^>]*>", RegexOptions.IgnoreCase);
    static readonly Regex TitleTag = new(@"<title\b[^>]*>.*?</title\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
    static readonly Regex BaseTag = new(@"<base\b[^>]*>", RegexOptions.IgnoreCase);
    static readonly Regex MainTag = new(@"<main\b", RegexOptions.IgnoreCase);

    /// <summary>
    /// When <c>DRAWNUI_PRERENDER</c> is set: writes the pages and answers true (the app exits then); otherwise false.
    /// A run that finds a problem (two pages with one address, a folder it did not make, a page that did not open)
    /// writes nothing it should not, prints the problems and sets the process exit code to 1.
    /// </summary>
    /// <param name="title">The app's name, added to every page title ("Pong - DrawnUI for Blazor").</param>
    /// <param name="makeContent">Builds the app's content; it holds a <see cref="SkiaShell"/>. Called once per page.</param>
    public static bool RunIfRequested(string title, Func<SkiaControl> makeContent, int width = 1280, int height = 800)
    {
        var folder = Environment.GetEnvironmentVariable("DRAWNUI_PRERENDER");
        if (string.IsNullOrWhiteSpace(folder))
            return false;
        try
        {
            Run(title, makeContent, folder, Environment.GetEnvironmentVariable("DRAWNUI_SITE_URL"), width, height);
        }
        catch (PrerenderException e)
        {
            Console.Error.WriteLine($"drawnui prerender failed:\n{e.Message}");
            Environment.ExitCode = 1;
        }
        return true;
    }

    /// <summary>Writes the pages into <paramref name="folder"/>, which holds the built index.html.</summary>
    /// <exception cref="PrerenderException">Problems found; the message lists each one.</exception>
    public static IReadOnlyList<PrerenderPage> Run(string title, Func<SkiaControl> makeContent, string folder, string siteUrl = null,
        int width = 1280, int height = 800)
    {
        var page = Path.Combine(folder, "index.html");
        // The built page as it was before the first pre-render: every run starts from it.
        var kept = Path.Combine(folder, "index.template.html");
        var built = File.ReadAllText(page);
        if (!built.Contains(Start) || !File.Exists(kept))
            File.WriteAllText(kept, built);
        var template = Strip(File.ReadAllText(kept));
        if (!HeadTag.IsMatch(template) || !BodyTag.IsMatch(template))
            throw new PrerenderException("index.html needs a <head> and a <body> element.");
        string site = null, sitePath = "/";
        if (!string.IsNullOrWhiteSpace(siteUrl))
        {
            site = siteUrl.Trim().TrimEnd('/') + "/";
            if (!Uri.TryCreate(site, UriKind.Absolute, out var siteUri))
                throw new PrerenderException($"DRAWNUI_SITE_URL is not an absolute address: {siteUrl}");
            sitePath = siteUri.AbsolutePath;
        }
        // a relative <base> (or none) is written one folder deeper on a page; an absolute one already works there
        var templateBase = BaseHref(template);
        var absoluteBase = templateBase != null && (templateBase.StartsWith('/') || templateBase.Contains("://"));
        // an absolute base names the site's folder itself: it must be the folder DRAWNUI_SITE_URL names, else every
        // link and the app's own files resolve somewhere else on the live site
        if (absoluteBase && site != null)
        {
            var baseUri = new Uri(new Uri(site), templateBase);
            if (!string.Equals(baseUri.AbsolutePath, sitePath, StringComparison.Ordinal)
                || !string.Equals(baseUri.GetLeftPart(UriPartial.Authority), new Uri(site).GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
                throw new PrerenderException($"index.html has <base href=\"{templateBase}\"> but DRAWNUI_SITE_URL is {site}: "
                                             + $"publish with <base href=\"{sitePath}\"> (Blazor/WebAssembly: rewrite the base for the folder) or set DRAWNUI_SITE_URL to the site's real address.");
        }

        var (nodes, shell, shells) = Render(makeContent, width, height, "");
        var warnings = new List<string>();
        if (shells > 1)
            warnings.Add($"{shells} shells found: pages come from the first one.");
        var metas = shell?.PageMeta ?? new Dictionary<string, PageMeta>();
        var home = metas.TryGetValue("", out var h) ? h : new PageMeta();

        // Each exported route's folder: the app's address, else one made from its title. Problems stop the run
        // before anything is written.
        var errors = new List<string>();
        var pages = new List<(string Route, string Title, PageMeta Meta, string Slug)>();
        foreach (var route in shell?.Routes.Keys ?? Enumerable.Empty<string>())
        {
            if (string.IsNullOrEmpty(route))
                continue;
            var meta = metas.TryGetValue(route, out var m) ? m : new PageMeta();
            if (!meta.Export)
                continue;
            var navTitle = shell.Titles.TryGetValue(route, out var t) ? t : route;
            var source = string.IsNullOrEmpty(meta.Address) ? navTitle : meta.Address;
            var slug = Slugify(source);
            var suggested = Slugify(route).Length > 0 ? Slugify(route) : "page-" + (pages.Count + 1);
            if (slug.Length == 0)
                errors.Add($"route \"{route}\": \"{source}\" gives no address (ASCII letters and digits); set new PageMeta(\"{suggested}\") or WithExport(false).");
            else if (pages.FirstOrDefault(p => p.Slug == slug) is { Route: not null } other)
                errors.Add($"routes \"{other.Route}\" and \"{route}\" both get the address \"{slug}/\"; give one its own, e.g. new PageMeta(\"{slug}-{suggested}\").");
            else if (slug == "index" || File.Exists(Path.Combine(folder, slug)))
                errors.Add($"route \"{route}\": the address \"{slug}/\" is taken by a file of the site; set another with new PageMeta(\"...\").");
            else
            {
                var existing = Path.Combine(folder, slug, "index.html");
                if (File.Exists(existing) && !File.ReadAllText(existing).Contains(Generator))
                    errors.Add($"route \"{route}\": {existing} was not made by the pre-render and stays; set another address.");
                pages.Add((route, navTitle, meta, slug));
            }
        }
        var ownMap = Path.Combine(folder, "sitemap.xml");
        var mapName = File.Exists(ownMap) && !File.ReadAllText(ownMap).Contains(SitemapMark) ? "sitemap-pages.xml" : "sitemap.xml";
        var mapPath = Path.Combine(folder, mapName);
        if (site != null && mapName != "sitemap.xml" && File.Exists(mapPath) && !File.ReadAllText(mapPath).Contains(SitemapMark))
            errors.Add($"{mapPath} was not made by the pre-render and stays; move it or rename it.");

        var links = pages.Select(p => (p.Slug, p.Title)).ToList();
        var map = JsonSerializer.Serialize(pages.ToDictionary(p => p.Route, p => p.Slug));

        // The home page keeps the site's own title (and its link preview titles) unless the app set one.
        var homeTitle = home.Title.Length > 0 ? $"{home.Title} - {title}" : TitleTag.IsMatch(template) ? "" : title;
        var written = new List<(string Path, string Html)>();
        var results = new List<PrerenderPage>();
        var homePage = Fill(template, homeTitle, home, nodes, links, map, null, site, absoluteBase);
        written.Add((page, homePage.Html));
        results.Add(new PrerenderPage("", "", site, homePage.TextLength, Warnings(homePage, null)));
        foreach (var p in pages)
        {
            var (routeNodes, routeShell, _) = Render(makeContent, width, height, p.Route);
            if (routeShell?.Route != p.Route)
            {
                errors.Add($"route \"{p.Route}\" did not open (the shell shows \"{routeShell?.Route}\"); it needs arguments or data? set WithExport(false).");
                continue;
            }
            var pageTitle = $"{(p.Meta.Title.Length > 0 ? p.Meta.Title : p.Title)} - {title}";
            var filled = Fill(template, pageTitle, p.Meta, routeNodes, links, map, (p.Slug, p.Route), site, absoluteBase);
            written.Add((Path.Combine(folder, p.Slug, "index.html"), filled.Html));
            results.Add(new PrerenderPage(p.Route, p.Slug, site == null ? null : site + p.Slug + "/", filled.TextLength,
                Warnings(filled, homePage.Text)));
        }
        foreach (var (path, html) in written)
            errors.AddRange(Validate(html, site != null, path != page).Select(e => $"{path}: {e}"));
        if (errors.Count > 0)
            throw new PrerenderException(string.Join("\n", errors));

        foreach (var (path, html) in written)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, html);
        }
        var files = written.Select(w => w.Path).ToList();

        // Pages an earlier run made for routes that are gone (renamed, removed, no longer exported) go too.
        var slugs = pages.Select(p => p.Slug).ToHashSet();
        foreach (var dir in Directory.GetDirectories(folder))
        {
            var old = Path.Combine(dir, "index.html");
            if (slugs.Contains(Path.GetFileName(dir)) || !File.Exists(old) || !File.ReadAllText(old).Contains(Generator))
                continue;
            foreach (var f in new[] { old, old + ".br", old + ".gz" })
                File.Delete(f);
            if (!Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }

        if (site != null)
        {
            var urls = string.Concat(new[] { "" }.Concat(pages.Select(p => p.Slug + "/")).Select(p => $"  <url><loc>{Esc(site + p)}</loc></url>\n"));
            File.WriteAllText(mapPath, $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n{SitemapMark}\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n{urls}</urlset>\n");
            files.Add(mapPath);
        }
        // Crawlers read the pages' HTML; the app's wasm (megabytes) only makes their renderer give up on the page.
        // A site's own robots.txt stays.
        var robots = Path.Combine(folder, "robots.txt");
        var maps = site == null ? new List<string>() : new[] { "sitemap.xml", mapName }.Distinct().Where(n => File.Exists(Path.Combine(folder, n))).Select(n => site + n).ToList();
        if (!File.Exists(robots) || File.ReadAllText(robots).Contains("drawnui prerender"))
        {
            File.WriteAllText(robots, $"# drawnui prerender\nUser-agent: *\nDisallow: {sitePath}*.wasm\n{string.Concat(maps.Select(m => $"Sitemap: {m}\n"))}");
            files.Add(robots);
        }
        else if (site != null)
            Console.WriteLine($"drawnui prerender: the site's own robots.txt stays; add to it: Disallow: {sitePath}*.wasm and Sitemap: {site}{mapName}");
        if (sitePath != "/")
            Console.WriteLine($"drawnui prerender: the site lives in {sitePath}: crawlers read robots.txt only at the origin root, move or merge robots.txt and list {site}{mapName} there.");

        // dotnet publish wrote compressed copies of the old files: a server that prefers them would serve those
        foreach (var f in files)
        {
            File.Delete(f + ".br");
            File.Delete(f + ".gz");
        }

        foreach (var r in results)
            Console.WriteLine($"drawnui prerender: {(r.Route.Length == 0 ? "(home)" : r.Route),-14} {(r.Slug.Length == 0 ? "/" : r.Slug + "/"),-32} {r.TextLength,6} chars  {(r.Warnings.Count == 0 ? "ok" : string.Join("; ", r.Warnings))}");
        foreach (var w in warnings)
            Console.WriteLine($"drawnui prerender: {w}");
        Console.WriteLine($"drawnui prerender: {results.Count} pages in {folder}");
        return results;
    }

    static List<string> Warnings(Filled page, string homeText)
    {
        var list = new List<string>();
        if (page.TextLength == 0)
            list.Add("no text");
        else if (homeText != null && page.Text == homeText)
            list.Add("same text as home");
        if (!page.HasHeading)
            list.Add("no heading");
        return list;
    }

    /// <summary>Draws fresh content, opens <paramref name="route"/> and draws until its page settled; answers the last
    /// accessibility snapshot, the shell and how many shells the content holds.</summary>
    static (AccessibilityNode[] Nodes, SkiaShell Shell, int Shells) Render(Func<SkiaControl> makeContent, int width, int height, string route)
    {
        using var host = new HeadlessCanvasHost(width, height);
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;
        var content = makeContent();
        host.Canvas.Content = content;
        host.AdvanceFrames(10);
        var shells = new List<SkiaShell>();
        FindShells(content, shells);
        var shell = shells.FirstOrDefault();
        if (route.Length > 0 && shell != null)
        {
            var going = shell.GoToAsync(route, animated: false);
            for (var i = 0; i < 300 && shell.Route != route && !going.IsFaulted; i++)
                host.AdvanceFrames(1);
            if (going.IsFaulted)
                Console.Error.WriteLine($"drawnui prerender: route \"{route}\": {going.Exception?.GetBaseException().Message}");
            host.AdvanceFrames(60);
        }
        else
            host.AdvanceFrames(300);
        return (host.Canvas.AccessibilityManager.Snapshot, shell, shells.Count);
    }

    static void FindShells(SkiaControl control, List<SkiaShell> found)
    {
        if (control is SkiaShell shell)
        {
            found.Add(shell);
            return;
        }
        foreach (var child in control.Views)
            FindShells(child, found);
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

    /// <summary>At most <paramref name="max"/> characters (Unicode scalars, the "…" not counted), cut at a word.</summary>
    static string Clip(string text, int max)
    {
        var runes = text.EnumerateRunes().ToList();
        if (runes.Count <= max)
            return text;
        var cut = string.Concat(runes.Take(max).Select(r => r.ToString()));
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

    /// <summary>A tag with <c>attr="value"</c> (either quote, any case, any other attributes).</summary>
    static Regex TagWith(string tag, string attr, string value) =>
        new($@"<{tag}\b[^>]*\b{attr}\s*=\s*([""']){Regex.Escape(value)}\1[^>]*>", RegexOptions.IgnoreCase);

    /// <summary>Removes every such tag.</summary>
    static string RemoveTags(string page, Regex tag) => tag.Replace(page, "");

    /// <summary>The page's own &lt;base href&gt;, or null.</summary>
    static string BaseHref(string page)
    {
        var tag = BaseTag.Match(page);
        if (!tag.Success)
            return null;
        var href = Regex.Match(tag.Value, @"\bhref\s*=\s*([""'])(.*?)\1", RegexOptions.IgnoreCase);
        return href.Success ? href.Groups[2].Value : null;
    }

    static readonly (string Attr, string Key)[] Managed =
    {
        ("property", "og:title"), ("name", "twitter:title"), ("property", "og:description"), ("name", "twitter:description"),
        ("property", "og:url"), ("property", "og:image"), ("name", "twitter:image"), ("property", "og:image:alt"), ("name", "twitter:image:alt"),
    };

    /// <summary>One of each: the written page leaves no doubt to a crawler.</summary>
    static IEnumerable<string> Validate(string html, bool hasSite, bool isRoute)
    {
        int Count(Regex r) => r.Matches(html).Count;
        if (Count(TitleTag) > 1)
            yield return "more than one <title>";
        if (Count(TagWith("meta", "name", "description")) > 1)
            yield return "more than one description";
        if (hasSite && Count(TagWith("link", "rel", "canonical")) != 1)
            yield return "not exactly one canonical link";
        if (isRoute && Count(BaseTag) != 1)
            yield return "not exactly one <base>";
        foreach (var (attr, key) in Managed)
            if (Count(TagWith("meta", attr, key)) > 1)
                yield return $"more than one {key}";
    }

    static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    static readonly HashSet<string> Buttons = new() { Aria.RoleButton, Aria.RoleLink, Aria.RoleTab, Aria.RoleMenuItem };
    static readonly HashSet<string> Inputs = new() { Aria.RoleTextBox, Aria.RoleSearchBox, Aria.RoleScrollBar, Aria.RoleSlider };

    record Filled(string Html, string Text, int TextLength, bool HasHeading);

    /// <summary>The page's HTML: the head gets title, description, canonical, link previews, the generator mark, the
    /// route map (and for a route page its base and route), the body starts with the content and links to every route.</summary>
    static Filled Fill(string template, string title, PageMeta meta, AccessibilityNode[] nodes, List<(string Slug, string Title)> routes,
        string map, (string Slug, string Route)? route, string site, bool absoluteBase)
    {
        // A page with its own <main> (a site around the canvas) keeps it the only one.
        var (open, close) = MainTag.IsMatch(template) ? ("<div>", "</div>") : ("<main>", "</main>");
        var body = new StringBuilder($"<div id=\"dui-static\" style=\"position:absolute;left:0;top:0;width:100%;z-index:-1\">\n{open}\n");
        var text = new StringBuilder();
        var heading = false;
        var last = "";
        var description = "";
        foreach (var n in nodes)
        {
            var label = n.Label?.Trim() ?? "";
            if (label.Length == 0 || label == last)
                continue;
            last = label;
            var escaped = Esc(label);
            var role = n.Role ?? "";
            string line;
            if (role == Aria.RoleHeading && !heading)
            {
                heading = true;
                line = $"<h1>{escaped}</h1>";
            }
            else if (role == Aria.RoleHeading)
                line = $"<h2>{escaped}</h2>";
            else if (role == Aria.RoleImg)
                line = $"<p role=\"img\" aria-label=\"{escaped}\"></p>";
            else if (Buttons.Contains(role))
                line = $"<button type=\"button\">{escaped}</button>";
            else if (Inputs.Contains(role))
                continue;
            else
            {
                if (description.Length == 0 && meta.Description.Length == 0 && label.EnumerateRunes().Count() > 40)
                    description = Clip(label, 160);
                line = $"<p>{escaped}</p>";
            }
            text.Append(label).Append('\n');
            body.Append(line).Append('\n');
        }
        // links are relative to the page's base: the site's folder on every page
        body.Append(close).Append("\n<nav>\n<a href=\"./\">Home</a>\n");
        foreach (var (slug, t) in routes)
            body.Append($"<a href=\"{slug}/\">{Esc(t)}</a>\n");
        body.Append("</nav>\n</div>\n");

        var result = template;
        if (meta.Description.Length > 0)
            description = meta.Description;
        else if (route == null && TagWith("meta", "name", "description").IsMatch(template))
            description = ""; // the home page keeps the site's own description

        var head = new StringBuilder(Generator).Append('\n');
        if (route != null && !absoluteBase)
        {
            result = RemoveTags(result, BaseTag);
            head.Append("<base href=\"../\">\n");
        }
        if (description.Length > 0)
            head.Append($"<meta name=\"description\" content=\"{Esc(description)}\">\n");
        var url = site == null ? null : site + (route == null ? "" : route.Value.Slug + "/");
        if (url != null)
            head.Append($"<link rel=\"canonical\" href=\"{Esc(url)}\">\n");
        // Link previews (Open Graph, X): this page's own title, text, address and picture; a relative picture is made
        // absolute with the site's address.
        var image = meta.Image.Length == 0 ? "" : meta.Image.Contains("://") ? meta.Image
            : (site ?? (route != null && !absoluteBase ? "../" : "")) + meta.Image.TrimStart('/');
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
            var alt = meta.ImageAlt.Length > 0 ? meta.ImageAlt : title;
            shared.Add(("property", "og:image", image));
            shared.Add(("name", "twitter:image", image));
            if (alt.Length > 0)
            {
                shared.Add(("property", "og:image:alt", alt));
                shared.Add(("name", "twitter:image:alt", alt));
            }
            // the template's picture size and text describe its own picture
            foreach (var key in new[] { "og:image:width", "og:image:height", "og:image:alt" })
                result = RemoveTags(result, TagWith("meta", "property", key));
            result = RemoveTags(result, TagWith("meta", "name", "twitter:image:alt"));
        }
        foreach (var (attr, key, value) in shared)
            head.Append($"<meta {attr}=\"{key}\" content=\"{Esc(value)}\">\n");
        // the host opens the page's route, and writes each exported route's own address into the history
        if (route != null)
            head.Append($"<meta name=\"dui-route\" content=\"{Esc(route.Value.Route)}\">\n");
        head.Append($"<script type=\"application/json\" id=\"dui-pages\">{map}</script>\n");

        // The template's own description and canonical give way to the page's.
        if (description.Length > 0)
            result = RemoveTags(result, TagWith("meta", "name", "description"));
        if (site != null)
            result = RemoveTags(result, TagWith("link", "rel", "canonical"));
        foreach (var (attr, key, _) in shared)
            result = RemoveTags(result, TagWith("meta", attr, key));
        // The title: replaced, else added; an empty one keeps the page's own.
        if (title.Length > 0)
        {
            var tag = $"<title>{Esc(title)}</title>";
            var found = TitleTag.Match(result);
            if (found.Success)
                result = result.Remove(found.Index, found.Length).Insert(found.Index, tag);
            else
                head.Append(tag);
        }
        var headAt = HeadTag.Match(result);
        result = result.Insert(headAt.Index + headAt.Length, $"\n{Start}\n{head}{End}");
        var bodyAt = BodyTag.Match(result);
        result = result.Insert(bodyAt.Index + bodyAt.Length, $"\n{Start}\n{body}{End}");
        var plain = text.ToString();
        return new Filled(result, plain, plain.Length, heading);
    }
}

/// <summary>A page the pre-render wrote: its route ("" = home), folder, address and what it found.</summary>
public sealed record PrerenderPage(string Route, string Slug, string Url, int TextLength, IReadOnlyList<string> Warnings);

/// <summary>The pre-render found problems and wrote nothing; the message lists each one.</summary>
public sealed class PrerenderException(string message) : Exception(message);

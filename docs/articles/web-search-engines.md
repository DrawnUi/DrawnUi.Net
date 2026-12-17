---
description: "Make DrawnUI web app content discoverable by search engines: SEO Pre-render of app screens, robots.txt that keeps crawlers off the wasm, language pages with hreflang, JSON-LD, version stamps and checks."
---

# Make web app content discoverable by search engines

A DrawnUI web app draws its text on a canvas. People read it; search engines see an empty page. This article shows how to give app screens pages that search engines can read and index, while visitors still get the full app.

## SEO Pre-render: one page per screen

DrawnUI for Rust (since 1.8.6, 1.8.7 recommended: it keeps home page title from your page template unless `page_meta` sets one) writes static HTML page for each exported screen of `SkiaShell` app. Build web app first, then run app's desktop build once on its output folder:

```bash
DRAWNUI_PRERENDER=./dist DRAWNUI_SITE_URL=https://example.org/ cargo run --release
```

**Windows**: DrawnUI desktop app is GUI program, so PowerShell's `& app.exe` returns at once while pre-render is still writing. In build script use `Start-Process app.exe -Wait -NoNewWindow`.

It draws each route headless and writes `index.html` plus `<address>/index.html`, `sitemap.xml` and `robots.txt`. Each page carries its screen's text as HTML, its own title, description, canonical link and link preview tags, and links to the other pages.

- **Addresses**: ASCII words joined by `-`, from `PageMeta` address or nav bar title ("Tooltips & Menus" becomes `tooltips-menus/`). Title without ASCII letters needs explicit address.
- **Site in folder**: links stay inside site's folder, so site under `/app/` works; absolute `<base>` is kept. Page's `<base href>` must be that folder with trailing slash, on same origin (`<base href="/app/">`; for Vite set `base`), otherwise run stops with error saying so. Blazor and DrawnUi.Web publish `<base href="/">`, so folder site rewrites it to `/app/` before running pre-render.
- **Visitors** from search result land on that screen. Page names its route in `<meta name="dui-route">` and lists exported pages in JSON map (`#dui-pages`), no inline script, so pages work under strict CSP. Pre-rendered screen opened in app keeps its clean address (`/rust-pong-game/`), which reloads and shares with its own card; other screens use `#/route`, and old `#/route` links keep working. Static copy goes when app is up, nothing runs per frame for it. Browser tab title follows screen while app moves between screens (.NET `BrowserHost.FollowRoutes(shell, appTitle)` / `SkiaShell.PageTitle(route, appTitle)`, React `SkiaShell` `AppTitle`, Rust `SkiaShell::page_title`).
- **Each run prints** one line per page: route, folder, URL, text length and status (`ok`, or warning: no text, same text as home, no heading).
- **Checks before writing**: duplicate or empty address, folder or `sitemap-pages.xml` that pre-render did not make, route that never opens, template without `head` or `body`, template with more than one title, description, canonical, base or link preview tag. Any of them stops run before it writes anything, exit code 1, with message naming route and fix.
- **Compressed copies** (`.br`, `.gz`) of every written file are deleted; publish step also deletes `index.template.html` (kept so re-run starts from original page).

What gets page and what it holds:

- Only registered routes with `Export` on get page; turn it off for private, onboarding and screens that need arguments.
- Page holds text the screen's accessibility tree exposes: labels, headings, buttons. Virtualized lists give only rows drawn; custom-painted text is not seen; remote data must arrive within frames drawn.
- Set explicit description on important routes rather than relying on first long text.

Since drawnui 1.8.8: `image_alt`, `export`, checks before writing, clean addresses in app, site-folder links, tab title.

Example: screens of [HelloRust](https://hellorust.drawnui.net) have their own pages, such as [Pong](https://hellorust.drawnui.net/rust-pong-game/).

### .NET: Blazor and DrawnUi.Web

> **Coming in next DrawnUI release** (DrawnUi.Net, Blazor and DrawnUi.Web).

Same contract and output for .NET: `PageMeta` with `SkiaShell.WithPageMeta(...)` in app code, `ShellPrerender.RunIfRequested(...)` in small console twin of app, run on publish folder with `DRAWNUI_PRERENDER` and `DRAWNUI_SITE_URL`. `ShellPrerender.Run(...)` returns page list and throws `PrerenderException` on problems. Setup: [Blazor](blazor/publishing.md#seo-pre-render), [DrawnUi.Web](web/getting-started.md#seo-pre-render). Example: [Pong in HelloBlazor](https://helloblazor.drawnui.net/blazor-pong-game/).

### React

> **Since drawnui-react 1.5.0.**

Same contract: `PageMeta` prop on `SkiaShell`, `RunPrerenderIfRequested` in `prerender.tsx`, `drawnUiPrerender` Vite plugin, build with `DRAWNUI_PRERENDER=dist DRAWNUI_SITE_URL=https://example.com/ npx vite build`. Setup: [DrawnUI for React](react/index.md#seo-pre-render). Example: [Pong in HelloReact](https://helloreact.drawnui.net/react-pong-game/).

## Keep crawlers off the wasm

```text
User-agent: *
Disallow: /*.wasm
Sitemap: https://example.org/sitemap.xml
```

Google's renderer gives up on pages that pull megabytes of WebAssembly: URL Inspection's live test reports "Something went wrong" and Rich Results Test "Crawl failed". Without wasm it reads page's HTML text.

SEO Pre-render writes `robots.txt` with site's folder (`Disallow: /app/*.wasm` for site under `/app/`) and every sitemap. Site's own `robots.txt` is kept, and run prints lines to add. Crawlers read `robots.txt` only at origin root, so site in folder moves or merges it there.

## Language pages

An app in several languages gets one page per language, each in its own folder (`/`, `/fr/`, `/es/`), with:

- `<html lang="fr">`, its own title, description and `og:` tags in that language;
- the same `hreflang` block on every version, listing all languages plus `x-default`:

```html
<link rel="alternate" hreflang="en" href="https://your.site/">
<link rel="alternate" hreflang="fr" href="https://your.site/fr/">
<link rel="alternate" hreflang="es" href="https://your.site/es/">
<link rel="alternate" hreflang="x-default" href="https://your.site/">
```

- every language page in `sitemap.xml`.

## Structured data

JSON-LD tells search engines what the app is. A game, for example:

```html
<script type="application/ld+json">
{ "@context": "https://schema.org", "@type": "VideoGame", "name": "My Game",
  "url": "https://your.site/", "image": "https://your.site/og.jpg",
  "description": "...", "gamePlatform": "Web browser", "inLanguage": "en" }
</script>
```

Escape `<` inside JSON as `\u003C`. Valid schema and Google rich result are separate things: Rich Results Test can read markup that still earns no rich result. For software app rich results Google needs `SoftwareApplication` (or `WebApplication`, `MobileApplication`, `VideoGame` together with one of them) with its required fields; see [Google requirements](https://developers.google.com/search/docs/appearance/structured-data/software-app).

## Version stamps

Give the script and wasm addresses a content hash at publish time (`app.js?v=3f9a…`, `app.wasm?v=81c2…`). A new build then gets new addresses, so browsers and crawlers never mix old and new files, and the files can be cached for a long time.

## Check it

- **Search Console URL Inspection**, "Test live URL": the rendered HTML shows the screen's text.
- **[Rich Results Test](https://search.google.com/test/rich-results)**: the page loads and the JSON-LD is read.
- **[DrawnUI SiteCheck](https://sitecheck.drawnui.net)**, "Crawler text": the text a crawler gets before JavaScript runs. It finds site's folder from screen pages themselves (route and address, not `<base>`) and flags: page without text of its own, same main text as another page, main text length against navigation, canonical that is not this page, duplicate head tags, route page without `dui-route` meta, links outside site's folder, pages in sitemap not reached by links and pages reached by links missing from sitemap.

Run them after every publish.

[DrawnUI SiteCheck](https://sitecheck.drawnui.net) itself is single-page example: one HTML page with its text and tags before its app loads.

## Example

[Totipu](https://totipu.drawnui.net), a word puzzle game built with DrawnUI for Rust, ships six language pages with `hreflang`, JSON-LD, `robots.txt`, a sitemap, version stamps and a JPG share card, all written by [`package.cjs`](https://github.com/taublast/Totipu/blob/main/package.cjs) at publish time. Source on [GitHub](https://github.com/taublast/Totipu).

## Related

- [Share cards for web apps](web-share-cards.md)
- [DrawnUI for Rust](rust/index.md)

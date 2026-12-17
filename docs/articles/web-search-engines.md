---
description: "Make DrawnUI web app content discoverable by search engines: SEO Pre-render of every screen, robots.txt that keeps crawlers off the wasm, language pages with hreflang, JSON-LD, version stamps and checks."
---

# Make web app content discoverable by search engines

A DrawnUI web app draws its text on a canvas. People read it; search engines see an empty page. This article shows how to give every screen a page that search engines can read and index, while visitors still get the full app.

## SEO Pre-render: one page per screen

DrawnUI for Rust (since 1.8.6) writes a static HTML page for every screen of a `SkiaShell` app:

1. Build the web app.
2. Run the app's desktop build once from its folder:

```bash
DRAWNUI_PRERENDER=<web output folder> DRAWNUI_SITE_URL=https://your.site/ cargo run --release
```

It draws each route headless and writes `index.html` plus `<page>/index.html`. Each page holds that screen's whole text as HTML, with its own title, description, canonical link and links to every other page, plus `sitemap.xml` and `robots.txt`.

**Windows**: DrawnUI desktop app is GUI program, so PowerShell's `& app.exe` returns at once while pre-render is still writing. In build script use `Start-Process app.exe -Wait -NoNewWindow`.

- **Addresses and titles** come from `SkiaShell::page_meta` and `PageMeta` (see [Share cards](web-share-cards.md#card-per-screen)); without them the address is made from the nav bar title ("Tooltips & Menus" becomes `tooltips-menus/`).
- **Visitors** from a search result land on that screen. The static copy is removed once the app is up, and nothing runs per frame for it. Each page adds a few KB.
- Example: every screen of [HelloRust](https://hellorust.drawnui.net) has its own page, such as [Pong](https://hellorust.drawnui.net/rust-pong-game/).

### .NET: Blazor and DrawnUi.Web

> **Coming in next DrawnUI release** (DrawnUi.Net, Blazor and DrawnUi.Web).

Same API and output for .NET: `PageMeta` and `SkiaShell.WithPageMeta(...)` in app code, `ShellPrerender.RunIfRequested(...)` in small console twin of app, run on publish folder with `DRAWNUI_PRERENDER` and `DRAWNUI_SITE_URL`. Setup: [Blazor](blazor/publishing.md#seo-pre-render), [DrawnUi.Web](web/getting-started.md#seo-pre-render). Example: [Pong in HelloBlazor](https://helloblazor.drawnui.net/blazor-pong-game/).

## Keep crawlers off the wasm

```text
User-agent: *
Disallow: /*.wasm
Sitemap: https://your.site/sitemap.xml
```

Google's renderer gives up on pages that pull megabytes of WebAssembly: URL Inspection's live test reports "Something went wrong" and the Rich Results Test "Crawl failed". Without the wasm it reads the page's HTML text, which is everything it needs. SEO Pre-render writes this `robots.txt` when the site has none; a site with its own `robots.txt` adds the line itself.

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

Use `SoftwareApplication` (or `WebApplication`) for apps. Escape `<` in the JSON as `<`.

## Version stamps

Give the script and wasm addresses a content hash at publish time (`app.js?v=3f9a…`, `app.wasm?v=81c2…`). A new build then gets new addresses, so browsers and crawlers never mix old and new files, and the files can be cached for a long time.

## Check it

- **Search Console URL Inspection**, "Test live URL": the rendered HTML shows the screen's text.
- **[Rich Results Test](https://search.google.com/test/rich-results)**: the page loads and the JSON-LD is read.
- **[DrawnUI SiteCheck](https://sitecheck.drawnui.net)**, "Crawler text": the text a crawler gets before JavaScript runs.

Run them after every publish.

## Example

[Totipu](https://totipu.drawnui.net), a word puzzle game built with DrawnUI for Rust, ships six language pages with `hreflang`, JSON-LD, `robots.txt`, a sitemap, version stamps and a JPG share card, all written by [`package.cjs`](https://github.com/taublast/Totipu/blob/main/package.cjs) at publish time. Source on [GitHub](https://github.com/taublast/Totipu).

## Related

- [Share cards for web apps](web-share-cards.md)
- [DrawnUI for Rust](rust/index.md)

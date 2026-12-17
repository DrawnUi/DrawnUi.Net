---
description: "Share cards for DrawnUI web apps: Open Graph and X meta tags, a 1200x630 JPG banner, a card per screen with PageMeta, favicons and web manifest, and how to check them."
---

# Share cards for web apps

When someone pastes a link to your app in a chat, a post or an email, the app shows up as a card with a picture, a title and a short description. A few tags in `index.html` decide what that card looks like.

## Tags every page needs

```html
<meta property="og:type" content="website">
<meta property="og:site_name" content="My App">
<meta property="og:url" content="https://myapp.example/">
<meta property="og:title" content="My App: what it does in a few words">
<meta property="og:description" content="One or two sentences on what people get from it.">
<meta property="og:image" content="https://myapp.example/og.jpg">
<meta property="og:image:width" content="1200">
<meta property="og:image:height" content="630">
<meta property="og:image:alt" content="What the picture shows">

<meta name="twitter:card" content="summary_large_image">
<meta name="twitter:title" content="My App: what it does in a few words">
<meta name="twitter:description" content="One or two sentences on what people get from it.">
<meta name="twitter:image" content="https://myapp.example/og.jpg">
```

- **Open Graph** (`og:`) feeds Facebook, LinkedIn, Telegram, WhatsApp, Slack, Discord and most chat apps.
- **X** reads the `twitter:` tags; `summary_large_image` gives the big picture card.
- **Absolute addresses** for `og:image` and `og:url`, with `https://`: many previewers do not resolve relative ones.

## Banner

- **1200 x 630** suits every preview.
- **JPG**, quality 85 to 90, progressive. A PNG banner is several times heavier for the same look, and some previewers time out on heavy pictures. PNG stays for favicons and icons.
- Keep the text on it large and away from the edges: some apps crop the card to a square or a narrower strip.
- When the app draws its own banner with Skia, encode it as JPEG.

## Card per screen

A shared link to one screen can show that screen's own card. DrawnUI for Rust (since 1.8.6) writes it during [SEO Pre-render](web-search-engines.md):

```rust
SkiaShell::new(/* ... */).page_meta([
    ("", PageMeta::default().title("Cross-platform Rust GUI demo")),
    ("pong", PageMeta::new("rust-pong-game")
        .title("Pong game in Rust GUI")
        .description("Pong written in Rust with DrawnUI, plays on desktop, phone and in the browser")
        .image("assets/og/pong.jpg")),
])
```

Every part is optional. Each screen's page gets its own `og:` and `twitter:` tags, and a relative picture becomes absolute with the site URL. Example: [Pong in HelloRust](https://hellorust.drawnui.net/rust-pong-game/) has its own picture and text.

.NET (Blazor, DrawnUi.Web), coming in next DrawnUI release: `new PageMeta("blazor-pong-game").WithTitle(..).WithDescription(..).WithImage(..)` with `SkiaShell.WithPageMeta(...)`, written by [SEO Pre-render](web-search-engines.md#net-blazor-and-drawnuiweb); example: [Pong in HelloBlazor](https://helloblazor.drawnui.net/blazor-pong-game/).

## Icons

```html
<link rel="icon" href="/favicon.ico" sizes="any">
<link rel="apple-touch-icon" href="/icon.png">
<link rel="manifest" href="/site.webmanifest">
<meta name="theme-color" content="#0c1034">
```

`site.webmanifest` gives the app its name, colors and icon when someone installs it or adds it to a home screen:

```json
{ "name": "My App", "short_name": "My App", "start_url": "/", "display": "standalone",
  "background_color": "#070b22", "theme_color": "#0c1034",
  "icons": [{ "src": "icon.png", "sizes": "256x256", "type": "image/png" }] }
```

## Check it

Open [DrawnUI SiteCheck](https://sitecheck.drawnui.net), enter your address and look at the Open Graph and X cards it draws. Messengers keep cards for a while, so check a new picture there before sharing the link.

## Example

[Totipu](https://totipu.drawnui.net), a word puzzle game built with DrawnUI for Rust, writes all of the above at publish time: a JPG share card, favicon, web manifest, and the tags on each of its six language pages. Its [`package.cjs`](https://github.com/taublast/Totipu/blob/main/package.cjs) is a short script you can copy.

## Related

- [Make web app content discoverable by search engines](web-search-engines.md)
- [DrawnUI for Rust](rust/index.md)

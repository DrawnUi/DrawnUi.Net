---
description: "Web widgets with DrawnUI: embed a DrawnUI app in any web page with an iframe, pass parameters in the URL, send events to the page, change a running widget by message, load JSON and show it only once its first frame is ready. Same API in .NET, React and Rust."
---

# Web widgets

A web widget is a DrawnUI app inside any web page, in an iframe, talking with its page both ways:

- **Parameters in**: values from the widget's URL.
- **Events out**: widget tells the page what happened.
- **Messages in**: page changes a running widget, no reload.
- **More**: links the page decides on, JSON loading, and a "ready" signal so the page shows the widget only once its first frame is complete.

Same `Fiddle` API in all three engines: in React (drawnui-react 1.6.0) and Rust (drawnui 1.8.11) from the packages in your own app, in C# for widgets made and published with [DrawFiddle](https://drawfiddle.com). One embedding page works with any of them.

## Page side

Same for every engine:

```html
<iframe id="widget" src="https://example.org/widget/?city=Tokyo" style="opacity:0"></iframe>
<script>
  const widget = document.getElementById('widget');
  addEventListener('message', e => {
    if (!e.data || !e.data.fiddle) return;
    if (e.data.fiddle === 'ready') widget.style.opacity = 1;   // first frame is complete
    else if (e.data.fiddle === 'open') location.href = e.data.url;
    else console.log(e.data.fiddle, e.data.data);             // widget's own events
  });
  // change running widget
  widget.contentWindow.postMessage({ fiddle: 'preset', data: { name: 'golden' } }, '*');
</script>
```

Messages from the widget look like `{ fiddle: name, app, data }`. `ready` comes once, `open` carries `url`. Event names are 1 to 64 characters, data is JSON up to 4 KB, and `ready` and `open` are reserved names.

## Parameters in

# [.NET](#tab/net)

```csharp
var city  = Fiddle.Query.Text("city", "Belgrade");
var count = Fiddle.Query.Int("count", 3);   // also Double, Bool, Csv, List
```

# [React](#tab/react)

```tsx
import { Fiddle } from "drawnui-react";
const city = Fiddle.Query.Text("city", "Belgrade");
const count = Fiddle.Query.Int("count", 3);
```

# [Rust](#tab/rust)

```rust
let q = Fiddle::query();
let city = q.text("city", "Belgrade");
let count = q.int("count", 3);
```

---

Keys match in any case. Read them while building the screen.

## Events out

# [.NET](#tab/net)

```csharp
Fiddle.Emit("buy", new { plan = "gold" });
```

# [React](#tab/react)

```tsx
Fiddle.Emit("buy", { plan: "gold" });
```

# [Rust](#tab/rust)

```rust
Fiddle::emit("buy", drawnui::serde_json::json!({ "plan": "gold" }))?;
```

---

## Messages in

The page sends `postMessage({ fiddle: name, data }, '*')`, the widget changes on its next frame, no reload.

# [React](#tab/react)

```tsx
const off = Fiddle.OnMessage((name, data) => {
  if (name === "preset") setPreset(data.name);
});
```

# [Rust](#tab/rust)

```rust
Fiddle::on_message(|app: &mut App, cx, name, data| {
    if name == "preset" { app.preset = data["name"].as_str().unwrap_or("").into(); }
});
```

---

A photo-filters widget built this way loads once, then switches presets by message: the new look shows about 150 ms after the message arrives.

## Show it only when ready

The widget posts `ready` once its first complete frame is drawn, so the page never shows an empty box. When the first frame still waits for a picture, hold the signal:

# [.NET](#tab/net)

```csharp
Fiddle.HoldReady();
// ... picture loaded
Fiddle.Ready();
```

# [React](#tab/react)

```tsx
Fiddle.HoldReady();
// ... picture loaded
Fiddle.Ready();
```

# [Rust](#tab/rust)

```rust
Fiddle::hold_ready();
// ... picture loaded
Fiddle::ready();
```

---

## Load JSON, open links

- `Load(url, json => ..., error => ...)`: https only, up to 32 loads at once, answers up to 256 KB. In the browser the page fetches it, so the server must allow the page's origin (CORS).
- `Open(url)`: embedded, the page gets `{ fiddle: "open", url }` and decides; on its own, the app goes there.

# [.NET](#tab/net)

```csharp
Fiddle.Load("https://example.org/forecast.json", json => { /* JsonElement */ }, err => { /* string */ });
Fiddle.Open("https://example.org/checkout");
```

# [React](#tab/react)

```tsx
Fiddle.Load("https://example.org/forecast.json", json => { /* ... */ }, err => { /* ... */ });
Fiddle.Open("https://example.org/checkout");
```

# [Rust](#tab/rust)

```rust
Fiddle::load("https://example.org/forecast.json",
    |app: &mut App, cx, json| { /* serde_json::Value */ },
    |app: &mut App, cx, error| { /* String */ })?;
Fiddle::open("https://example.org/checkout");
```

---

## Any size of box

Size the widget from the box the page gives it: Fill layouts, no fixed screen sizes. Then it fills any iframe exactly, from a sidebar card to a full-width hero.

## Try it

- [DrawFiddle](https://drawfiddle.com/docs/#dataio): presets `dataio` and `weather` show parameters, events and JSON loading live, and any snippet embeds with one script.
- References: [drawnui-react skill](https://helloreact.drawnui.net/skills/drawnui-react/SKILL.md), [drawnui-rust skill](https://hellorust.drawnui.net/skills/drawnui-rust/SKILL.md), section "Talking to the page and the outside (Fiddle API)".

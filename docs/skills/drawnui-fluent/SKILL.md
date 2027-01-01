---
name: drawnui-fluent
description: "Use when writing DrawnUI C# code-behind with fluent extensions. Covers inline control construction, .Assign(out _field), .Initialize(), .OnTapped(), .OnHovered(), .OnTextChanged(), .ObserveProperty(), .ObserveProperties(), .ObservePropertyTwoWay() (two-way binding), .Adapt(), .WhenPaint(), .ObserveSelf(), layout aliases (SkiaStack/SkiaRow/SkiaLayer), one-shot and looping animations, gradients, colors, shadows, SkiaLottie, SkiaImageTiles, and SkiaBackdrop code-behind patterns. Load before any DrawnUI C# composition task."
version: 1.3.1
tags: [drawnui, csharp, fluent, code-behind, maui, blazor]
---
<!-- Copy of skills/drawnui-fluent in https://github.com/DrawnUi/DrawnUi.Skills: edit it there, this file is overwritten. -->


# DrawnUI Fluent Extensions — C# Code-Behind

Works with: DrawnUI for .NET 1.11.0.16 (.NET 11) and 1.10.9.20 (.NET 9 and 10).

## Containers — use semantic aliases

Compose with alias containers, not raw `SkiaLayout { Type = LayoutType.X }`: `SkiaStack` (vertical, Fill), `SkiaRow` (horizontal), `SkiaLayer` (absolute overlay, Fill), `SkiaWrap` (Fill), `SkiaMasonry` (Fill, 2 columns), `SkiaGrid` (Fill). Aliases preset `Type` AND `HorizontalOptions=Fill` (except SkiaRow) — raw `SkiaLayout` defaults to `Type=Absolute` with NO fill, so it aligns differently. `SkiaFrame` = `SkiaShape` rectangle, not a layout.

Constructor shorthand is the documented idiom for text controls: `new SkiaLabel("text")`, `new SkiaRichLabel("**md**")`, `new SkiaButton("Caption")`.

**Row does NOT distribute Fill children** (device-verified 2026-08-15): two `HorizontalOptions=Fill` children inside a `SkiaRow` each take full width and overflow the screen — a Row is not a star-grid. For proportional button rows use `SkiaGrid` + `.WithColumnDefinitions("2*,3*")` + `.SetGrid(col, 0)` per child. Same for `HorizontalFillRatio` inside a Row — not a substitute for grid columns.
A child that is not Fill does get what is left, as in a `SkiaStack` vertically: a wrapping label after a title wraps in the remaining width, and an `End` child sits at the row's end. Pick containers in the order `SkiaLayer` (alignment + `Margin`), `SkiaStack`, `SkiaRow`, `SkiaWrap`, and `SkiaGrid` last (drawnui skill, "Choosing a container").

## Composition Style — MANDATORY

**Never declare a local variable for a control and then reference it in a children list.** Always construct inline inside the collection initializer. Use `.Assign(out _field)` when a field reference is needed — it returns the control so chaining continues.

**Do not spam `AddSubView(...)` while building a known static scene or container subtree.** When the children are known at composition time, declare them together inside `Children = new List<SkiaControl> { ... }`. Reserve `AddSubView()` for dynamic/runtime operations such as pooled controls, generated rows, incremental updates, or add/remove flows that happen after the initial tree is built.

### Critical: Static vs Runtime Children Mutation

**Before layout is ready (static composition in constructor):**
```csharp
// ✅ CORRECT — initial tree building
Children = new List<SkiaControl>
{
    new SkiaLabel { Text = "A" },
    new SkiaLabel { Text = "B" },
};
```

**After layout is ready (runtime mutation, e.g. in RefreshFriendsList):**
```csharp
// ✅ CORRECT — runtime mutation
layout.ClearChildren();
layout.AddSubView(new SkiaLabel { Text = "New" });
layout.RemoveSubView(existingChild);

// ✅ also works on the control's own (default) Children collection: it is observed,
// Add / Insert / Remove / Move / Replace / Clear change what is drawn
layout.Children.Add(child);
layout.Children.RemoveAt(0);

// ❌ WRONG — after `Children = new List<SkiaControl> { ... }` the collection is that plain list,
// which nobody observes: later Add / Clear on it are invisible to the engine
layout.Children.Add(child);     // ignored when Children was assigned a List
```

Build the full list first and assign once (verified 2026-09-16: popup wrappers built as `Children = new List<SkiaControl>()` followed by `Children.Add(x)` never rendered and their `ScaleToAsync` never completed). The collection-initializer form `Children = { a, b }` (no `new List`) adds to the control's own observed collection.

**Rule of thumb:** Use `Children = new List<...>` only during initial construction. Once `LayoutIsReady` has fired or the control is in the visual tree, use `ClearChildren()`, `AddSubView()`, `RemoveSubView()`: they work whatever collection `Children` holds.

WRONG — never do this:
```csharp
var label = new SkiaLabel { Text = "hi" };
Children = new List<SkiaControl> { label };
```

RIGHT — always inline:
```csharp
Children = new List<SkiaControl>
{
    new SkiaLabel { Text = "hi" }.Assign(out _label),
};
```

Nested layout:
```csharp
Children = new List<SkiaControl>()
{
    new SkiaStack()
    {
        Spacing = 8,
        Children = new List<SkiaControl>()
        {
            new SkiaLabel() { Text = "hi" }.Assign(out _label),
        }
    },
};
```

`Children = { ... }` (bare collection initializer) and `.WithChildren(a, b, c)` are equivalent inline forms — fine too. `.WithContent(child)` sets the single child of `IWithContent` containers (e.g. `SkiaScroll`, `ContentLayout`). `.AssignParent(parent)` adds the control to a parent mid-chain.

WRONG for static composition:
```csharp
AddSubView(new SkiaLabel { Text = "A" });
AddSubView(new SkiaLabel { Text = "B" });
AddSubView(new SkiaLabel { Text = "C" });
```

RIGHT for static composition:
```csharp
Children = new List<SkiaControl>
{
    new SkiaLabel { Text = "A" },
    new SkiaLabel { Text = "B" },
    new SkiaLabel { Text = "C" },
};
```

Chain after `.Assign()` — it returns the control:
```csharp
new SkiaLabel() { ... }
    .ObserveProperty(source, nameof(Score), me => { me.Text = $"{source.Score}"; })
    .Assign(out LabelScore)
    .OnTapped(me => { ... })
```

Omit redundant default assignments like `Left = 0`, `Top = 0`. Keep explicit zeros only in reset/pooling paths where prior state may still be present.

Layout shortcuts: `.Center()` / `.CenterX()` / `.CenterY()` (control inside parent), `.Fill()` / `.FillX()` / `.FillY()`, `.StartX()` / `.StartY()` / `.EndX()` / `.EndY()`.
Text alignment inside a `SkiaLabel` (NOT the label's own position): `.CenterText()` / `.CenterTextX()` / `.CenterTextY()` — set `HorizontalTextAlignment` / `VerticalTextAlignment` to Center.

Property shortcuts (all chainable): `.WithHeight(n)` / `.WithWidth(n)`, `.WithMargin(all)` / `(h,v)` / `(l,t,r,b)` / `(Thickness)`, `.WithPadding(...)`, `.WithCache(SkiaCacheType.X)`, `.WithBackgroundColor(c)`, `.WithHorizontalOptions(...)` / `.WithVerticalOptions(...)`, `.WithVisibility(bool)`, `.WithTag("name")`; shape: `.Shape(ShapeType.Circle)`; image: `.WithAspect(TransformAspect.X)`; label: `.WithFontSize(n)`, `.WithTextColor(c)`, `.WithHorizontalTextAlignment(...)`.

### Grid placement helpers

Definitions are set on the grid itself (string form, chainable), placement on each child:

```csharp
new SkiaGrid()
{
    DefaultRowDefinition = new RowDefinition(GridLength.Star),   // avoids repeating N identical rows
    Children = new List<SkiaControl>()
    {
        new SkiaSvg() { ... }.SetGrid(0, 0, 1, 2),   // COLUMN first, then row, then colspan, rowspan
        new SkiaLabel() { ... }.SetGrid(1, 0),
        new SkiaLabel() { ... }.WithColumn(2).WithRow(0).WithRowSpan(2),
    }
}
.WithColumnDefinitions("32,*,40")
.WithRowDefinitions("Auto,Auto")
```

`SetGrid(column, row)` / `SetGrid(column, row, columnSpan, rowSpan)` — **column comes first**, opposite of the usual "row, column" convention (the XML doc comment on the 4-arg overload in `FluentExtensions.Maui.cs` / `FluentExtensions.NonMaui.cs` lists them backwards — trust the signature). `WithColumnDefinitions` / `WithRowDefinitions` return `SkiaLayout`, so put them last in the chain (after `.Assign(...)`). Individual: `.WithRow(n)`, `.WithColumn(n)`, `.WithRowSpan(n)`, `.WithColumnSpan(n)`. Also `DefaultColumnDefinition`.

### `.Initialize` vs `.Adapt`

`.Adapt(me => ...)` runs setup on the control itself mid-chain. Do NOT access OTHER `.Assign`'d references from `Adapt` — they may not exist yet. Post-build wiring that touches assigned refs goes in `.Initialize(me => ...)` on the OUTERMOST control — it runs after the whole chain is constructed.

`.Initialize` fires once, when the control gets its parent (added to `Children`/`Content` or to the canvas), independent of `IsVisible`, measuring or virtualization (since 1.10.6.16; before it fired at first measure, so an `IsVisible=false` control never ran it). Never attached → runs at first measure. `Superview` may still be null inside; tree-ready work goes in `LayoutIsReady` / `Initialized`. Trap: a child gets its parent INSIDE the parent's object initializer, before the parent's own `.Assign(out ...)` runs, so an `.Initialize` on a child that reads a sibling/parent field sees null. The lazy-target observers (`ObserveProperty(() => x, ...)`, `ObserveProperties(() => x, ...)`, `Observe(() => x, ...)`) therefore resolve their target at the control's FIRST MEASURE, not on attach (attach-time resolution left every SkiaSlider style thumb unsized, 2026-09-23).

---

## Event / Gesture Wiring — MANDATORY

Always use fluent extension methods — never `+=` events or commands wired outside the initializer.

| Task | Fluent method |
|------|--------------|
| Tap handler | `.OnTapped(me => { ... })` |
| Tap with args | `.OnTapped((me, args) => { ... })` |
| Long press | `.OnLongPressing(me => { ... })` |
| Mouse hover | `.OnHovered((me, on) => { ... })` — turns `ReceivesHover` on; `on` = mouse over / left. A card and the button inside it are hovered together. Not tracked while content scrolls or slides (checked when it stops); touch never hovers |
| Tooltip (desktop) | `.WithTooltip("Save")` — centered above the control (below without room) after the mouse rests 600 ms; closes on leave / press / wheel / key; never on touch. Look, delay, `AtCursor`, `OffsetX`/`OffsetY`: `Super.TooltipStyle`; `Super.TooltipsFromAccessibility = true` uses the accessibility hint / icon label |
| Context menu / dropdown | `.OnContextMenu((me, e) => { _menu = me.Superview.OpenPopupWindow(menu, e.Location); return true; })`; dropdown: `.OnTapped(me => _menu = me.Superview.OpenPopupWindow(menu, me))`; close from an item with `me.Superview?.ClosePopupWindow(_menu)` |
| Context menu (right click / long press / Menu key on the web heads) | `.OnContextMenu((me, e) => true)` — `true` = handled (browser menu suppressed), `false` = browser menu shows |
| Editor text changed (`SkiaEditor`) | `.OnTextChanged(text => { ... })` |
| Editor focus (`SkiaEditor`) | `.OnFocusChanged((me, focused) => { ... })` |
| Editor on a dark design (`SkiaEditor`) | `BackgroundColor = Colors.Transparent` or the field color: the default look fills the field light gray |
| Label text + sender | `.OnTextChanged((lbl, text) => { ... })` |
| Arbitrary setup | `.Adapt(me => { me.X = ...; })` |
| Post-build wiring (touching Assign'd refs) | `.Initialize(me => { ... })` |
| Key pressed | `.OnKeyDown((me, key) => { ... })` — fires only while the control is on a canvas; a removed page is released with it |
| Key released | `.OnKeyUp((me, key) => { ... })` |
| Paint hook (before own background) | `.WhenPaint((me, ctx) => { ... })` |
| Overlay above content + children | `.WhenPainted((ctx, control) => { ...; return false; })` — `true` = keep repainting |
| Self-observe any property | `.ObserveSelf((me, propName) => { ... })` |
| Templated layout applied a collection change | `.WhenItemsSourceChangesApplied(me => { ... })` — after every ItemsSource change (adds, removes, moves, LoadMore pages), once per frame, after the frame that shows it. Under `MeasureVisible` appended rows are measured later: read sizes in `MeasurementApplied` |
| Raw gesture interception (`SkiaLayout`-derived) | `.WithGestures((me, args, apply) => { ... })` — return `me` = consumed, `null` = pass; never consume Up unless required |

Keyboard: `.OnKeyDown` / `.OnKeyUp` both take `(control, InputKey key)` — `InputKey.ArrowLeft/ArrowRight/ArrowUp/ArrowDown`, `Space`, `Enter`, `KeyD`… Attach them to the ROOT control of the tree, not to the focused child. Verified on the Fiddle WASM build 2026-08-30.

`OnKeyDown` repeats at the OS key-repeat rate — with a delay before the first repeat and gaps between them — so driving a value directly from it produces stepped, laggy movement. For anything held (a game paddle, a camera pan), keep a direction flag instead and move per frame:

```csharp
var keyDir = 0;

// in the per-frame animator: FPS-independent, no repeat delay
if (keyDir != 0) targetX = Math.Clamp(targetX + keyDir * speed * dt, min, max);

root.OnKeyDown((me, key) =>
     {
         if (key == InputKey.ArrowLeft) keyDir = -1;
         else if (key == InputKey.ArrowRight) keyDir = 1;
     })
    .OnKeyUp((me, key) =>
     {
         if (key == InputKey.ArrowLeft && keyDir < 0) keyDir = 0;
         else if (key == InputKey.ArrowRight && keyDir > 0) keyDir = 0;
     });
```

On Blazor the key event is not `preventDefault`ed, so Space also scrolls the hosting page while the canvas has focus.

**`.WhenPaint` draws BEFORE the control paints its own background** (verified 2026-08-30, DrawnUI Fiddle WASM). A control that has `BackgroundColor` set will cover everything the hook drew — silently, no error, blank result. Put the background on a parent (e.g. a `SkiaShape` frame) and attach `.WhenPaint` to a transparent child filling it:

```csharp
new SkiaShape { CornerRadius = 10, BackgroundColor = Color.Parse("#0B0E14"), WidthRequest = w, HeightRequest = h,
    Children = new List<SkiaControl>
    {
        new SkiaLayer().Fill().WhenPaint((me, ctx) => { /* raw SKCanvas drawing lands on top */ }),
    }
}
```

Hook coordinates: `ctx.Context.Canvas` = raw `SKCanvas`, `ctx.Destination` = the control's rect in device pixels, `ctx.Scale` = DIP→px. Convert local DIP to canvas px with `dest.Left + v * scale`.

To draw ON TOP of the control's own content and children instead, use `.WhenPainted((ctx, control) => ...)` (`control` is `IDrawnBase`; after-drawing overlay pass, where the ripple renders); draw only, never change layout properties inside.

WRONG:
```csharp
var btn = new SkiaButton("Reset");
btn.Tapped += (s, e) => Reset();
Children = new List<SkiaControl> { btn };
```

RIGHT:
```csharp
Children = new List<SkiaControl>
{
    new SkiaButton("Reset").OnTapped(me => Reset()),
};
```

**Double tap** (verified 2026-09-23, Windows): the gestures layer has no double-tap of its own, and `TouchActionResult` lives in `AppoMobi.Gestures` (add `global using AppoMobi.Gestures;`). Count two `Tapped` inside the double-click window with `.WithGestures`, keep passing the gesture on (`return null`) so the control's own handling stays intact, and reset the clock on the second tap so a third one starts over. A slider that returns to its neutral value on a double tap:

```csharp
var lastTap = DateTime.MinValue;
return new SkiaSlider { Min = min, Max = max, End = value }
    .WithGestures((me, args, apply) =>
    {
        if (args.Type != TouchActionResult.Tapped)
            return null;
        var now = DateTime.UtcNow;
        var isSecond = (now - lastTap).TotalMilliseconds < 350;
        lastTap = isSecond ? DateTime.MinValue : now; // a third tap starts over
        if (isSecond)
            me.End = neutral;                          // 0, or 1 for a factor such as brightness
        return null;
    });
```

Do not subclass the control and swallow the second `Down` for this — that also kills the thumb jump/press feedback of the first tap; the `Tapped` count leaves the control untouched.

Exception — `SkiaButton.Clicked` / `Pressed` / `Released` are **fields**, not events (`Action<SkiaButton, SkiaGesturesParameters>`, `SkiaButton.cs`). Assigning them inside the initializer is valid and does not break the chain, so it is NOT the banned `+=` pattern:

```csharp
new SkiaButton("Back") { Clicked = (me, args) => App.GoBack() }
```

Same for a factory that has no chain to break — `.Tapped += ...` inside a `DataTemplate` lambda is fine (see ItemTemplate below).

---

## Animation — `.Animate(...)` and `Animate*` shortcuts

FPS-independent looping animation driven by the framework animator (ticks off real frame time). Same visual speed on any device. **Do NOT hand-roll `.WhenPaint(...)` + `me.Update()` + `FrameTimeNanos` delta math for animation** — use `.Animate`. Auto-unregisters on control disposal; starts once the control is laid out (safe to chain at construction).

General form — callback gets `(control, animator, value 0..1, deltaSeconds)`:

```csharp
new SkiaShape { Type = ShapeType.Circle, /* ... */ }
    .Animate(1.6, (me, animator, value, dt) =>
    {
        me.Rotation = value * 360;   // value = eased 0..1 progress of the cycle
        // animator.Stop();          // stop from inside when needed
    }, repeat: -1);                  // -1 loop forever, N = N extra cycles, 0 once
```

Signature: `.Animate(double seconds, Action<T, SkiaValueAnimator, double, double> onFrame, int repeat = 0, Easing easing = null, bool pingPong = false, double delaySeconds = 0)`. `pingPong: true` bounces value 0→1→0 each cycle. `easing: null` = linear.

Typed shortcuts (all `Animate*`, share `(from, to, seconds, repeat, easing, pingPong, delaySeconds)`):

| Task | Fluent method |
|------|--------------|
| Endless spinner | `.AnimateRotation(0, 360, seconds: 1.6, repeat: -1)` |
| Heartbeat pulse | `.AnimateScale(1.0, 1.15, seconds: 0.8, repeat: -1, pingPong: true)` |
| Breathing fade | `.AnimateOpacity(0.3, 1.0, seconds: 1.0, repeat: -1, pingPong: true)` |
| Shake | `.AnimateTranslationX(-20, 20, seconds: 0.5, repeat: 3, pingPong: true)` |
| Drop | `.AnimateTranslationY(0, 100, seconds: 0.6, easing: Easing.BounceOut)` |

Each maps its property linearly by the `0..1` value; `0→360` rotation loops seamlessly. Use general `.Animate(...)` for multi-property / non-linear / delta-time physics. Source: `FluentExtensions.Shared.cs` (built on `RangeAnimator`/`PingPongAnimator`).

`.UpdateNonStop()` — infinite no-op animator keeping the surface repainting every frame; required for time-driven visuals with no property changes (e.g. a `SkiaShaderEffect` reading `iTime`).

### One-shot awaitable animations

For single transitions (press feedback, reveals) use the awaitable `*ToAsync` methods, not `.Animate`:

```csharp
await control.ScaleToAsync(1.1, 1.1, 120, Easing.CubicOut);
await control.TranslateToAsync(0, -40, 250, Easing.SpringOut);
await control.RotateToAsync(180, 300);
await control.FadeToAsync(0.0, 200);   // also the fade-in-on-load helper
```

`.Animate`/`Animate*` = looping/frame-driven; `*ToAsync` = one-shot, awaitable, composable with `Task.WhenAll` for parallel property animation.

---

## SkiaShaderEffect — uniforms and compile errors

```csharp
new SkiaShaderEffect
{
    UseBackground = PostRendererEffectUseBackgroud.Once, // static input -> snapshot once, NOT Always
    AutoCreateInputTexture = true,
    ShaderCode = mySksl,
}
.SetUniform("uIntensity", 0.7f)                               // custom uniform: float/float2/float3/float4 overloads
.OnShaderError((me, error) => Console.WriteLine($"[SkSL] {error}")) // SkSL compile errors; without a handler they throw (swallowed into log)
```

- `SetUniform` is chainable and re-appliable at runtime (e.g. from a slider) — it redraws by itself: only the effect, the parent keeps its cache (since 1.10.7.14; `ShouldInvalidateParentCache = true` rebuilds the parent's cache each time; see the drawnui-shaders skill).
- Standard uniforms auto-fed each frame: `iResolution`, `iImageResolution`, `iTime`, `iOffset`, `iMouse`, `iImage1` (input texture). Declare only the ones the shader uses: the engine feeds the standard uniforms (and `iImage1`) that the shader declares, looked up once per compile, the same as DrawnUI for Rust and React. On DrawnUi 1.10.8.25 and earlier, declare all of them, even unused ones: those versions write each one every frame, and an undeclared one stops the effect from drawing. Sample with `iImage1.eval((fragCoord - iOffset) * iImageResolution / iResolution)`.
- A CUSTOM uniform behaves the opposite way: `SetUniform` values the shader does not declare are caught and logged, not thrown (`SkiaShaderEffect.cs:576-586`), so a typo there silently does nothing instead of killing the effect. A missing BUILT-IN kills it.
- `SetUniform` also takes a `float[]` (`SkiaShaderEffect.cs:554`) for array uniforms; a one-element array is written as a scalar, since SkiaSharp rejects `float[1]` for a `float` uniform.
- `UseBackground` defaults to `Always` (a live snapshot or the parent cache every frame). `Once` freezes the first one; reset `AquiredBackground` to re-capture.
- The fluent for the `OnCompilationError` event is named `.OnShaderError(...)` (an instance event hides a same-named extension).
- SkiaSharp v4 gotcha (fixed in framework): scalar uniforms must be written as `float`, not `float[1]`.

### Inline SkSL: always use a raw string literal

Declare shader source as a **raw string literal** hoisted to its own `const`, never as a verbatim `@"..."` string inlined at the property:

```csharp
const string brushed = """
uniform float2 iResolution;
uniform float2 iOffset;

half4 main(float2 fragCoord)
{
    float2 uv = (fragCoord - iOffset) / iResolution.xy;
    return half4(uv.x, uv.y, 0.0, 1.0);
}
""";

// ...
new SkiaShaderEffect { ShaderCode = brushed, ... }
```

Three reasons:

- No escaping. A verbatim string needs every `"` doubled; a raw literal takes the SkSL byte for byte.
- No stray indentation. The raw literal strips the indentation of the closing `"""`, so the SkSL that reaches the compiler is not carrying the C# nesting whitespace on every line (which is what makes reported error columns match the source).
- **Syntax highlighting for free** in Monaco-based editors (DrawnUI Fiddle, and anything else using Monaco's bundled `csharp` grammar). That tokenizer has a rule for `@"` — a verbatim shader is one flat string colour — but **no rule for `"""`**, so the raw-literal body falls through to ordinary code tokenization: `float`, `return`, `const` colour as keywords, numbers as numbers, `//` as comments. It reads like a shader editor. This is a tokenizer gap, not a feature: a Monaco version that learns raw strings would make it flat again, while everything else above still holds.

---

## Bindings (ObserveProperty / ObserveProperties)

Replace MAUI `{Binding}` expressions with fluent observation. No `BindingContext`, no `SetBinding`.

| XAML | Code-Behind |
|------|-------------|
| `Text="{Binding Prop}"` | `.ObserveProperty(source, nameof(Prop), me => { me.Text = source.Prop; })` |
| `IsVisible="{Binding ShowX}"` | `.ObserveProperty(source, nameof(ShowX), me => { me.IsVisible = source.ShowX; })` |
| `Value="{Binding Health}"` | `.ObserveProperty(source, nameof(Health), me => { me.Value = source.Health; })` |
| two props | `.ObserveProperties(source, [nameof(P1), nameof(P2)], me => { ... })` |
| `AddGestures.CommandTapped="{Binding Cmd}"` | `.OnTapped(me => { source.Cmd?.Execute(null); })` |

`SkiaButton.CommandTapped` runs its command on a background thread, so the command can work on data while the screen stays responsive; UI work inside it goes through `MainThread` (WPF's own controls: the `Dispatcher`). `.OnTapped(_ => cmd.Execute(null))` runs the whole command on the thread of the tap, in WPF the UI thread. `ObserveProperty(vm, ...)` stays with that `vm` object.

When `BindingContext = this` (control observes itself):
```csharp
new SkiaLabel()
    .ObserveProperty(this, nameof(DialogMessage), me => { me.Text = DialogMessage; })
```

### Two-way: `.ObservePropertyTwoWay(...)`

`ObserveProperty` is ONE-WAY (source → control). For MAUI `Mode=TwoWay` semantics (control property and source property kept in sync both directions, re-entrancy guarded) use `ObservePropertyTwoWay`. The control type must be `INotifyPropertyChanged` (every `SkiaControl` is, via `BindableObject`), and the source must be `INotifyPropertyChanged`. Syncs once at setup (source → control).

```csharp
// wheel.SelectedIndex <-> model.SelectedIndex (both directions)
new SkiaWheelScroll() { /* ... */ }
    .Assign(out _wheel)
    .ObservePropertyTwoWay(model,
        nameof(model.SelectedIndex),  me   => me.SelectedIndex = model.SelectedIndex,   // source -> control
        nameof(SkiaWheelScroll.SelectedIndex), (src, me) => src.SelectedIndex = me.SelectedIndex); // control -> source
```

Signature: `.ObservePropertyTwoWay(source, sourcePropName, Action<T> onSourceChanged, controlPropName, Action<TSource,T> onControlChanged)`. The control property MUST raise `PropertyChanged` (BindableProperty CLR setters do). A separate one-way `.ObserveProperty(model, nameof(model.SelectedIndex), me => me.Text = ...)` on a label then reacts to the model. Source: `FluentExtensions.Shared.cs`.

Multi-property matching (`ObserveProperties`/`ObservePropertiesOn`) filters `PropertyChanged` names through a `HashSet<string>` internally (O(1)), not a linear array scan — matters for controls observing many source properties.

`ObserveProperties` (all overloads) automatically adds `BindingContext` to the watched set AND fires the callback once at subscription (synthetic BindingContext event). It is therefore the drop-in compiled replacement for the legacy raw pattern `.Observe(src, (me, prop) => { if (prop.IsEither(nameof(BindingContext), nameof(X))) ... })` — prefer `.ObserveProperties(src, me => ..., x => x.X)`; lazy-target `() => field` overload included (verified 2026-07, SkiaSlider builders converted).

Note: a guarded setter (`if (field == value) return;`) won't re-fire on an unchanged value, so it won't force a side-effecting reposition — drive the control directly when you need the setter to run even for the same value (e.g. wheel re-anchor on mode switch).

### Compiled property names (lambda instead of `nameof`/string)

`ObserveProperty`, `ObservePropertyTwoWay` and `ObserveProperties` all have lambda overloads — pass `x => x.Prop` instead of a string. Rename-safe, same behavior. Implemented via `Expression<Func<...>>` tree inspection (`Member.Name`), never `.Compile()`, so it's safe under iOS/NativeAOT (no JIT dependency). Both string and lambda overloads coexist — use whichever reads better; lambda catches renames at compile time.

```csharp
.ObserveProperty(source, x => x.Prop, me => { me.Text = source.Prop; })

.ObservePropertyTwoWay(model,
    vm => vm.SelectedIndex, me => me.SelectedIndex = model.SelectedIndex,
    me => me.SelectedIndex, (src, me) => src.SelectedIndex = me.SelectedIndex);
```

Lazy target (`() => Model` instead of a direct instance, for a source that's still null at construction time) also has a lambda-property overload:

```csharp
.ObserveProperty(() => Model, x => x.Title, me => { me.Text = Model.Title; })
```

Related observers for less common shapes: `.Observe(vm, (me, prop) => ...)` (raw INPC filter — legacy, prefer `ObserveProperties`); `.Observe(() => _field, ...)` (control not yet created); `.ObserveBindingContext<TControl,TVm>((me, vm, prop) => ...)` (typed own-BindingContext); `.ObserveBindingContextOn<...>(otherControl, ...)` (another control's BindingContext); `.ObservePropertyOn(parent, () => target, parentProp, ...)` / `.ObservePropertiesOn(...)` (dynamic re-resolving target, AOT-safe).

`ObserveProperties` (multi-prop) lambda overload takes the properties as trailing `params` — note `callback` moves BEFORE the property lambdas here, since `params` must be the last parameter:

```csharp
.ObserveProperties(model, me => { me.Text = $"{model.A}-{model.B}"; }, x => x.A, x => x.B)

.ObserveProperties(() => Model, me => { me.Text = $"{Model.A}-{Model.B}"; }, x => x.A, x => x.B)
```

**At least one property is mandatory — enforced by the compiler.** Signature is `(target, callback, Expression property, params Expression[] moreProperties)`, so a propertyless call does not compile:

```csharp
// CS7036 — does NOT compile (used to compile and silently observe nothing)
.ObserveProperties(vm, me => { if (vm.IsLoadingMore) me.Start(); else me.Stop(); })
```

Why it matters: `ObserveProperties` always appends `BindingContext` to the watched set, so a zero-property call produced a live subscription that fired **once at attach and never again** — no exception, no warning, just a control frozen at its initial state. The string-list overloads (`IEnumerable<string>`) can't be checked at compile time, so they throw `ArgumentException` on an empty list. Singular `ObserveProperty` was never affected (its single property argument is required).

---

## Gradients

### FillGradient (any SkiaControl)

```csharp
FillGradient = new SkiaGradient()
{
    Type = GradientType.Linear,
    StartXRatio = 0, StartYRatio = 0,
    EndXRatio = 0,   EndYRatio = 1,   // vertical: top→bottom
    // EndXRatio = 1, EndYRatio = 0   // horizontal: left→right
    Colors = new List<Color>
    {
        Color.FromHex("#FFFFFF"),
        Color.FromHex("#FF0000"),
    },
    ColorPositions = new List<double> { 0.0, 1.0 },  // optional; default evenly spaced
    Opacity = 0.8f,                                  // float, not double
}
```

### Photo-legibility scrim overlay (verified user-corrected pattern, 2026-08-15)

Overlay gradient scrim over an image (tile label legibility): plain `SkiaLayer` + `FillGradient`, NO SkiaShape and NO BackgroundColor needed. Use NEAR-transparent/NEAR-opaque alpha endpoints (`#01000000` → `#FE000000`), not `#00`/`#FF`; control the fade start with `StartYRatio` (e.g. 0.5 = fade begins mid-tile). Remember `SkiaLayer` inside a `SkiaShape` needs explicit `VerticalOptions = Fill` to cover it.

```csharp
new SkiaLayer
{
    VerticalOptions = LayoutOptions.Fill,
    FillGradient = new SkiaGradient
    {
        StartYRatio = 0.5f,
        Colors = new List<Color> { Color.Parse("#01000000"), Color.Parse("#FE000000") },
    },
}
```

Related: for tighter multi-line display headlines prefer negative `ParagraphSpacing` (e.g. `-0.2`) over `LineHeight < 1`.

### StrokeGradient (SkiaShape only)

Same structure, assigned to `StrokeGradient` property.

Gradient types (`GradientType`): `Linear` (ratios or `Angle`), `Circular` (radial — center via `StartXRatio`/`StartYRatio`), `Oval`, `Sweep`, `Conical`.

### Dynamic ColorPositions (binding to computed positions)

```csharp
private SkiaGradient _fooGradient;

// In constructor — set gradient reference before wiring:
_fooGradient = new SkiaGradient() { ... };

new SomeControl() { FillGradient = _fooGradient }.Assign(out Foo);

// Wire after children created:
Foo.PropertyChanged += (s, e) =>
{
    if (e.PropertyName == nameof(Foo.Points))
        _fooGradient.ColorPositions = Foo.Points;
};
```

---

## Colors

```csharp
Color.FromHex("#ee281D")        // 6-digit: #rrggbb, full opacity
Color.FromHex("#22000000")      // 8-digit: #aarrggbb  (aa=alpha first)
Color.FromHex("#3F00")          // 4-digit: #argb
Color.FromHex("#F00")           // 3-digit: #rgb
"#ee281D".ToColor()             // equivalent string extension
```

Named colors: `Colors.White`, `Colors.Black`, `Colors.Red`, `Colors.DarkRed`,
`Colors.Orange`, `Colors.Green`, `Colors.Gray`, `Colors.Transparent`

**Pitfall:** `Colors.FromRgba(double, double, double, double)` expects 0–1 floats.
`Colors.FromRgb(int,int,int)` / `Colors.FromRgba(int,int,int,int)` take 0–255.

`"#...".ToColor()` and the `Colors.FromRgb*` helpers are DrawnUI's own color types on the non-MAUI heads (Blazor, Web, OpenTK, WPF). On MAUI use `Color.FromArgb("#...")` / `Color.Parse("#...")`; `Color.Parse("#...")` works on every head.

---

## Shadows

`Shadows` is a `SkiaShape` property:

```csharp
Shadows = new List<SkiaShadow>()
{
    new SkiaShadow() { Blur = 8, Opacity = 0.15, X = 0, Y = 4, Color = Color.FromHex("#000000") },
}
```

Caching + shadows: cache the shadowed control DIRECTLY (`UseCache = SkiaCacheType.Image` on the shape itself) — the engine auto-expands cache/clip/dirty region to fit shadows and glow (legacy `Shadows`, MAUI `Shadow`, `DropShadowEffect`/`OuterGlowEffect` all included). Do NOT copy the OLD pattern of wrapping in a cached container "to avoid clipping the shadow" — obsolete, wastes a layer.

---

## SkiaLottie

```csharp
new SkiaLottie()
{
    Source = "Path/To/animation.json",
    AutoPlay = false,
    DefaultFrame = -1,      // -1 = last frame when stopped
    Repeat = -1,            // -1 = infinite loop
    SpeedRatio = 0.6,
    LockRatio = 1,
    UseCache = SkiaCacheType.ImageDoubleBuffered,
}
```

**Play once as feedback** (a checkmark after saving; measured headless on DrawnUi 1.11.0.14):
- `AutoPlay = false`, `StopAtCurrentFrame = true`, `Repeat = 0` (default, one pass), load the file with the page, then `Start()` when it is needed. The last frame stays on screen; without `StopAtCurrentFrame` the control goes back to `DefaultFrame` (0, often an empty picture). `Start()` again replays from the beginning.
- `Finished` is also raised by `Stop()` and by a `Start()` that interrupts a run: save first, let the animation only confirm it.
- Reduced motion is the app's decision: set `DefaultFrame = -1`, show the control and do not call `Start()`: the finished picture is there without playing.
- `Error` is raised for a missing file, broken JSON and a dead address; nothing is drawn. Subscribe before `Source` is set, hide the control on `Error`, and put the message in a text label, live for screen readers, never only in the animation.

---

## SkiaImageTiles

```csharp
new SkiaImageTiles()
{
    Source = "Space/Sprites/stars.png",
    TileAspect = TransformAspect.Cover,    // NOT AspectCover — different enum value
    TileWidth = 300,
    TileHeight = 300,
    TileCacheType = SkiaCacheType.Image,
    HorizontalOptions = LayoutOptions.Fill,
    VerticalOptions = LayoutOptions.Fill,
}.Assign(out ParallaxLayer)
```

Scroll animation: mutate `ParallaxLayer.TileOffsetY` in game loop / animation tick.

How it draws (read in the lib 2026-11-21): it loads the picture once and wraps it in ONE inner `SkiaImage` of `TileWidth` x `TileHeight` points (`Aspect = TileAspect`, cached by `TileCacheType`, Image by default), then renders that inner image once per grid cell, from `-TileOffset % TileSize`, clipped to its own bounds. So each tile is a cache blit; the grid itself is drawn again whenever the control redraws, so a still background wants a cache on the SkiaImageTiles itself (or on its parent). Its image effects (`AddEffect`, `ColorTint`, `Blur`...) apply once to the whole tiled result (since DrawnUi 0c12ec284), so `AddEffect = SkiaImageEffect.Recolor` + `ColorTint` turns one gray tile into any color. `TileAspect` follows the `TransformAspect` meanings: `Fill` only ENLARGES, it never shrinks, so a tile picture bigger than its cell is drawn at its own pixel size and cut (seams); use `Cover` (both ways, no aspect) or the default `AspectCover`. A seamless tile cut from a bigger picture: find its exact repeat (pixel period), cut that, set TileWidth/TileHeight = period x the picture's points per pixel. Tiles are drawn with the control's `RescalingQuality` (since DrawnUi f0da51c38; before, always Low): set `Medium` when a tile is shrunk and has thin lines, or 1 px details vanish in whole columns of tiles (the same fixed sampling phase repeats in every tile). For a picture repeated at its own pixel size, `SkiaImage { Aspect = TransformAspect.Tile }` is the lighter option; SkiaImageTiles is for a tile size in points and for scrolling offsets (parallax).

---

## SkiaBackdrop (blur effect)

```csharp
new SkiaBackdrop()
{
    BackgroundColor = Color.FromHex("#22000000"),
    Blur = 3,
    HorizontalOptions = LayoutOptions.Fill,
    VerticalOptions = LayoutOptions.Fill,
    ZIndex = -1,
}
```

Place inside a `SkiaShape` child to clip the blur to rounded corners.
`SkiaBackdrop` is in the shared engine (`src/Shared/DrawnUi/Draw/SkiaBackdrop.cs`), so it exists on every head.

Caches around it are yours to set: `UseCache = SkiaCacheType.None` on the shape that holds it, `AutoCache = false` on a `SkiaScroll` that has it in its content (or put backdrop and background into one parent with `UseCache = SkiaCacheType.Image`). Rules: `drawnui` skill, Shader Effects.

**Frosted caption over a photo** (measured headless on DrawnUi 1.11.0.14):
- Order: photo, then the panel (a rounded, clipped `SkiaShape`) holding the backdrop first and the labels after it.
- Caches: `UseCache = None` on the panel. On the card around the photo set `None` when the content behind moves, or `Image` when it stands still: then the glass is not painted again while the card scrolls, and it still follows a new photo or caption. The default cache of `SkiaShape` (Operations) freezes the glass, and an `Image` cache on the panel removes the blur.
- Readability comes from the tint, blur only removes the detail behind the letters: white text over five photos needed a dark tint of about 60% (`#9910182C`) for a contrast of 4.5:1 or more; blur 12 alone gave 1.4 to 4.3.
- `InputTransparent = true` on the panel lets taps on the caption reach the card's `.OnTapped`.
- A `BackgroundColor` on the card shows through the tint while the photo loads or when it is missing.

---

## ItemTemplate in code-behind

`ItemTemplateType` was REMOVED (breaking). The current idiom is a `DataTemplate` factory, which is also where per-cell wiring goes:

```csharp
new SkiaStack()
{
    RecyclingTemplate    = RecyclingTemplate.Enabled,
    MeasureItemsStrategy = MeasuringStrategy.MeasureVisible,
    ItemsSource          = Model.Items,
    ItemTemplate = new DataTemplate(() =>
    {
        var cell = new CellServiceRequest();
        cell.AnimationTapped  = SkiaTouchAnimation.Ripple;
        cell.TouchEffectColor = AppColors.PrimaryLight;
        cell.Tapped += (s, a) => Model.CommandRequestDetails.Execute(cell.BindingContext);
        return cell;
    }),
}
```

The factory body is plain imperative C# — a local `var cell` + `+=` here is correct, not the composition anti-pattern (there is no children list and no chain).

### Recycled cell — where the update code goes

Children are pre-created in the constructor; at runtime only properties change. Two hooks on `SkiaDynamicDrawnCell`:

```csharp
protected override void OnBindingContextChanged()   // whole context swapped (recycle)
{
    base.OnBindingContextChanged();
    if (BindingContext is ServiceRequest dto) { labelService.Text = dto.Service; SetStatus(dto); }
}

protected override void ContextPropertyChanged(object sender, PropertyChangedEventArgs e)  // context mutated in place
{
    base.ContextPropertyChanged(sender, e);
    if (BindingContext is ServiceRequest model
        && e.PropertyName.IsEither(nameof(ServiceRequest.Address), nameof(ServiceRequest.AddressSub)))
        SetAddressTo(model);
}
```

Prefer `ContextPropertyChanged` over per-control `.ObserveProperty(...)` inside recycled cells — one subscription per cell instead of N, and nothing to unsubscribe on rebind.

Hover in a recycled cell: wire it once in the constructor, `this.OnHovered((me, on) => me.BackgroundColor = on ? HoverColor : NormalColor)`. The canvas checks hover again when a hovered cell gets another item, is hidden or detached, so a recycled cell never keeps the previous item's hover; write no release-on-recycle code.

### Teardown — `OnWillDisposeWithChildren()`

The DrawnUI cleanup hook (`SkiaControl.Shared.cs`), not `Dispose(bool)`. Use it to unsubscribe app-level messengers/singletons; fluent observers (`.Observe*`) and `.Animate` unregister themselves.

```csharp
public override void OnWillDisposeWithChildren()
{
    base.OnWillDisposeWithChildren();
    App.Instance.Messager.Unsubscribe(this, AppMessages.NavigatedToView);
}
```

When it runs: at once on `Dispose()` and before `await shell.GoBackAsync()` returns; after `Canvas.Content = other` or `ClearChildren()` with one of the next drawn frames, so a still canvas runs it later. It can run more than once: write code that is safe to repeat. Work that must stop at that moment (camera, stream) is stopped by the code that replaces the page.

### Loading, rows, empty, failed

- One button that stays on the page: caption and `AccessibilityLabel` change between "Refresh" and "Try again". The keyboard keeps its place through every state; a Retry button inside a panel that hides loses it.
- One status label with `AccessibilityRole = Aria.RoleText` and `.WithAccessibilityLive()`, no explicit label. Panels switch by `IsVisible`, all from one method; rows stay visible while they refresh.
- Latest load wins: `load?.Cancel(); var mine = load = new CancellationTokenSource();`, then inside `MainThread.BeginInvokeOnMainThread(() => { if (mine != load) return; ... })`. Teardown cancels and sets `load = null`.

### Confirm dialog on a page (no shell)

Last child of the page's root `SkiaLayer`: a full-size `SkiaLayer` (`IsVisible = false`, dim `BackgroundColor`, `AccessibilityLabel` = the question, `BlockGesturesBelow = true`, `.WithAccessibilityModal()`, `.OnTapped(me => Keep())`) around a centered `SkiaShape` card, also `BlockGesturesBelow = true` (else a click on its empty part counts as outside; without it on the layer, drag and wheel move the page behind).

- Open: return when already visible; remember `editor.IsFocused` and set it to `false` (a focused field keeps taking typed text behind the dialog); `IsVisible = true`; `Superview?.SetAccessibilityFocus(keepButton)`. The safe button comes first.
- Close: exactly one return, `editor.IsFocused = true` when it came from the field, else `Superview?.SetAccessibilityFocus(trigger)`.
- Escape: `.OnKeyDown` on the root. WPF window with unsaved text: in `Closing` set `e.Cancel = true` and open the dialog; "Discard" sets a confirmed flag and calls `Close()`.

### Form with several errors in a scroll

`editor.IsFocused = true` gives a field the text input and leaves the scroll where it is. Bring the field into view yourself, once the new error line has its height:

```csharp
Fields[first].IsFocused = true;
PostDrawAction(() => SkiaScroll.EnsureVisible(Groups[first]));
```

- `Groups[i]` = a `SkiaStack` with the field's name label, editor and error label, so all three come into view.
- `PostDrawAction` (on every `SkiaControl`) asks for a frame itself and runs after it, also on a page at rest.
- Errors show after the first Send; from then on `.OnTextChanged` checks a field again while its error is visible.
- Screen reader: `AccessibilityHint` of the editor = its error text, `null` when right. One live status label that names the first problem ("Enter passport"): the same text twice raises one event only.

### One drawn control in an existing WPF form

- `DrawnUiElement` needs a size from WPF: a `*` row, a fixed row or `Height`. An `Auto` row gives it height 0.
- Drawn part in its own file as a control with properties (native to drawn) and events (drawn to native). The window's file imports only `DrawnUi.Wpf`: `Grid`, `GridLength`, `Thickness`, `Point` exist in both worlds.
- `.OnTapped` arrives on the UI thread, so its handler may set native controls. `CommandTapped` runs on a worker thread.
- Closing the window disposes the element. Removed for good while the window stays open: call `Dispose()`.

### `IsParentIndependent`

Set on a child whose size changes at runtime (status labels, send bar, chat entry) so its remeasure does not propagate up and force the parent to remeasure. Needs an explicit size on the child; unnecessary when the parent has Fill or an explicit size.

## Accessibility and keyboard in code-behind

Groups that go round: `.WithKeyboardWrap()` on a menu or list (arrows from the last item to the first and back). Focus from code: `canvas.SetAccessibilityFocus(control)` (keyboard and screen reader follow, at the next frame end). In a key handler, `KeyboardManager.IsKeyHandled` = the canvas navigation already used this key (skip Enter / Space then: the focused control was activated). Dialogs: `.WithAccessibilityModal()`.

Lists and bars the keyboard should walk: a group role on the container, a role and a label on every item (`using DrawnUi.Models;` for `Aria`).

```csharp
new SkiaStack
{
    AccessibilityRole = Aria.RoleList,          // one Tab stop, arrows walk the items
    ItemsSource = Items,
    ItemTemplate = new DataTemplate(() => new PresetCell()),
}

public class PresetCell : SkiaDynamicDrawnCell
{
    public PresetCell()
    {
        AccessibilityRole = Aria.RoleButton;    // a node: Tab / arrows reach it, Enter taps it
        this.OnTapped(me => Select(me.BindingContext));
    }

    protected override void SetContent(object ctx)
    {
        base.SetContent(ctx);
        if (ctx is Preset preset)
            AccessibilityLabel = preset.Title;
    }
}
```

- A `SkiaButton` needs an explicit `AccessibilityRole = Aria.RoleButton` (or `SkiaButton.DefaultAccessibilityRole = Aria.RoleButton` once at startup); a row of them goes in a container with `Aria.RoleToolbar`.
- Fluent shortcuts: `.WithAccessibility(role, label, hint, canInteract)`, `.WithAccessibilityButton(label)` (no argument on a `SkiaButton` = its `Text`), `.WithAccessibilityText(text)` (no argument on a `SkiaLabel` = its `Text`), `.WithAccessibilityPressed(bool?)`, `.WithAccessibilityToggle(label)` (`SkiaToggle`: switch role, pressed state kept in sync with `IsToggled`), `.WithAccessibilityLive()` (`"polite"` by default).
- Name toggles, sliders and progress bars by purpose: `new SkiaSlider { AccessibilityLabel = "Volume", ... }`. Their value is read separately (a slider reads "Volume, slider, 65"); without a label they read as a bare value.
- A custom range control overrides `GetAccessibilityValue()` (now, min, max, step, optional spoken text) and `OnAccessibilitySetValue(double)`, and steps on ArrowUp / ArrowDown in `OnAccessibilityKey`: screen readers then adjust and set it.
- To hide a part of a recycled cell from the pointer and the keyboard, use `Opacity = 0` plus `InputTransparent = true`: opacity alone still takes input.
- Rules: `drawnui` skill, keyboard bullets.

### On-screen keyboard over a form (MAUI phones)

The page is a `DrawnUiBasePage` (`KeyboardSize`; on iOS the app subtracts the bottom inset, Android's value already leaves it out), the form's `SkiaScroll` adapts to the focused control, a spacer at the end of its content gives the last fields room. Rules: `drawnui` skill, "Keyboard over a form".

```csharp
public class FormPage : DrawnUiBasePage
{
    Canvas _canvas;
    SkiaScroll _scroll;
    SkiaControl _keyboardSpacer;

    public FormPage()
    {
        Content = new Canvas
        {
            RenderingMode = RenderingModeType.Accelerated,
            Gestures = GesturesMode.Enabled,
            Content = new SkiaScroll
            {
                AdaptToKeyboardGap = 8, // the default: points between the field and the keyboard
                Content = new SkiaStack
                {
                    Children =
                    {
                        new SkiaEditor { PlaceholderText = "Name", MaxLines = 1 },
                        new SkiaEditor { PlaceholderText = "Email", MaxLines = 1 },
                        new SkiaControl { HorizontalOptions = LayoutOptions.Fill, IsVisible = false }.Assign(out _keyboardSpacer),
                    }
                }
            }.Assign(out _scroll)
        }.Assign(out _canvas);
        // the next field focused while the keyboard stays open
        _canvas.FocusedItemChanged += (_, _) => FollowKeyboard(KeyboardSize);
    }

    public override double OnKeyboardResized(double size)
    {
        var raw = base.OnKeyboardResized(size);
        FollowKeyboard(raw);
        return raw;
    }

    void FollowKeyboard(double raw)
    {
        var keyboard = raw;
#if IOS
        keyboard = Math.Max(0, raw - Super.Screen.BottomInset); // iOS reports it down to the screen's bottom
#endif
        _keyboardSpacer.HeightRequest = keyboard;
        _keyboardSpacer.IsVisible = keyboard > 0;
        _scroll.AdaptToKeyboardFor = keyboard > 0 ? _canvas.FocusedChild as SkiaControl : null;
        _scroll.AdaptToKeyboardSize = keyboard;
    }
}
```

## XAML → Code-Behind Porting

Check platform availability first — some controls are MAUI-only on other heads (`SkiaMauiElement`, `SkiaCamera`; verify others by grepping the class in `src/Shared/DrawnUi/Shared.projitems` and the target head's csproj excludes).

- Every `x:Name="Foo"` → `private ControlType Foo;` field + `.Assign(out Foo)` on the inline construction.
- Layout type: prefer alias controls (`Type="Column"` → `SkiaStack`, `"Row"` → `SkiaRow`, `"Wrap"` → `SkiaWrap`, `"Masonry"` → `SkiaMasonry`, `"Grid"` → `SkiaGrid`, absolute → `SkiaLayer`) — but note base `SkiaLayout` doesn't Fill by default while most aliases do; preserve the original's effective alignment.
- `{Binding Prop}` → `.ObserveProperty(...)`; `AddGestures.CommandTapped` → `.OnTapped(...)`; `Tapped="Handler"` → `.OnTapped(...)`.
- `OnPlatform` overrides: single-target ports drop the irrelevant branches (e.g. Blazor = WASM only — drop `WinUI` override, keep the default value).

Enum-name traps:

| XAML | C# | Notes |
|------|----|----|
| `Aspect="AspectCover"` | `TransformAspect.AspectCover` | SkiaImage |
| `TileAspect="Cover"` | `TransformAspect.Cover` | SkiaImageTiles — NOT AspectCover |
| `UseCache="ImageDoubleBuffered"` | `SkiaCacheType.ImageDoubleBuffered` | |
| `FillBlendMode="Color"` | `SKBlendMode.Color` | needs `using SkiaSharp` |
| `HorizontalTextAlignment="Center"` | `DrawTextAlignment.Center` | NOT MAUI TextAlignment |
| `HeightRequest="-1"` | `HeightRequest = -1` | auto size |

Port checklist: fields declared → control availability per head → bindings converted → gestures converted → gradients inline → OnPlatform resolved → `Color.FromHex` 8-digit is `#aarrggbb` → `SkiaBackdrop` placed inside shape for corner clipping.

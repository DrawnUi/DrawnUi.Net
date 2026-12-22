---
description: "DrawnUI caching explained: Operations, Image, GPU and other cache types that skip repainting controls every frame, and how to pick one for 60 FPS."
---

# Caching System

DrawnUI uses a render-object caching system to avoid re-painting controls every frame. Understanding it is essential for hitting 60fps on complex UIs.

## How It Works

Every `SkiaControl` holds a `RenderObject` — a snapshot of the last successful draw. On each frame the engine checks whether that snapshot is still valid (`CheckCachedObjectValid`). If yes, it blits the snapshot. If no, it repaints and stores a new one.

Three things can trigger re-paint:
- `InvalidateCache()` → sets `RenderObjectNeedsUpdate = true` (cache is stale)
- Size or position change that makes the snapshot the wrong dimensions
- GPU context change (app returns to foreground, display change)

`Update()` calls `InvalidateCache()` internally. `Repaint()` does **not** — it redraws the parent surface without destroying the control's own cache. Use `Repaint()` when only position or transform changed.

---

## Cache Types

Set via `UseCache` property (`SkiaCacheType` enum).

### `None`
No caching. Control repaints every frame.

Use for: `SkiaScroll`, `SkiaDrawer`, `SkiaCarousel`, `SkiaMauiElement`, and their containers — these either change every frame or contain native views that cannot be cached.

### `Operations`
Records drawing commands as a `SKPicture`. Replays fast, zero memory per pixel.

Use for: static text (`SkiaLabel`, `SkiaRichLabel`), SVG icons, simple shapes.

**Watch out:**
- A control carrying a shader post renderer (`SkiaShaderEffect`) gets no texture from this cache: a picture holds
  no image (`CachedObject.cs:209-215`), so `Parent.CachedImage` is empty and the effect snapshots the canvas
  instead — which, with the cache blit skipped (`SkiaControl.Shared.cs:8102`), is what sits *behind* the control.
  Give such a control an image-backed cache (`Image`, `ImageDoubleBuffered`, `GPU`, `ImageComposite`) or none.
  A picture itself records a runtime-effect paint like any other; what it cannot do is take a fresh snapshot at replay.
- Children cached as `GPU` or `ImageCompositeGPU` nest under it without trouble: the recording context carries the
  parent's surface (`DrawingContext.cs:119-131`) and the child blits its snapshot into the recording.

### `OperationsFull`
Like `Operations` but ignores clipping bounds. Use only when content intentionally draws outside its layout rect.

### `Image`
Rasterizes to a CPU `SKBitmap`. Costs memory proportional to pixel area; fast to draw.

Use for: complex layouts, buttons, cards, anything with shadows or gradients.

**Content inside a scroll:** `Image` fits scroll content while its pixel height (height in units x screen density) stays under **8192 px**, the GPU texture limit of many phones. For taller scroll content use `Operations`. On a 90 Hz phone at 480 dpi, content of 1152 x 11392 px scrolled at 59 fps with `Image` and at 90 fps with `Operations`. When cached content passes that limit, DrawnUI writes a one-time `[Cache] ... past the 8192 px GPU texture limit` line to the log, naming this fix.

### `ImageDoubleBuffered`
Creates two CPU surfaces. Shows previous cache while rendering new one on a background thread — zero jank during updates.

Use for: recycled list cells under `MeasureFirst`/`MeasureAll` (for even-height rows with large cells prefer `GPU` instead). Not needed under `MeasureItemsStrategy="MeasureVisible"` — measurement already runs in background there, so plain `Image` gives the same smoothness and saves the second surface. Memory cost is 2× `Image`.

### `ImageComposite` / `ImageCompositeGPU`
Maintains one surface and repaints only dirty (changed) child regions. Preserves unchanged areas.

Use for: mixed-content containers where some children are interactive (badges, counters) while others are static (avatars, titles). More detail in [ImageComposite internals](#imagecomposite-internals).

A change deep inside is redrawn by its area too: in a list whose cards sit in an uncached inner stack, a card that
changes (a hover, a selection) is the only area erased and redrawn, not the whole inner stack. Put the composite on
the list's top container and leave the layouts in between uncached. On an accelerated canvas prefer
`ImageCompositeGPU` for a long list: a raster image goes up to the GPU whole after every change.

### `GPU`
Caches to a GPU surface created on the canvas `GRContext`. Zero CPU readback cost; blits directly on GPU. Falls back to `Image` when hardware acceleration is not available. Inside an `ImageDoubleBuffered` parent the control paints live, because that parent is recorded on a background thread.

Use for: small, stable overlays — headers, navigation bars, toolbars.

**Caution:** GPU memory is limited. Avoid large surfaces or many simultaneous GPU-cached controls.

---

## Choosing the Right Type

| Scenario | Cache type |
|---|---|
| Static text, icon, SVG | `Operations` |
| Button, card, complex shape | `Image` |
| Recycled list cell, `MeasureVisible` strategy | `Image` |
| Recycled list cell, `MeasureFirst`/`MeasureAll`, even rows + large cells | `GPU` |
| Recycled list cell, `MeasureFirst`/`MeasureAll`, other | `ImageDoubleBuffered` |
| Container with mixed static + live children | `ImageComposite` |
| Small header/navbar overlay | `GPU` |
| Scroll view, drawer, carousel | `None` |
| Content inside a scroll, under 8192 px tall (units x density) | `Image` |
| Content inside a scroll, taller | `Operations` |
| Native embedded view (`SkiaMauiElement`) | `None` |
| Control with a shader effect reading `iImage1` | `Image` or `GPU` (never `Operations`: no texture for the shader) |

---

## Cache Invalidation

```csharp
control.Update();            // Invalidate cache + schedule repaint
control.Repaint();           // Repaint parent surface (no cache destruction)
control.Invalidate();        // Full re-measure + repaint
control.InvalidateMeasureInternal(); // Re-measure + repaint (InvalidateMeasure() is protected)
```

For `ImageComposite` containers, two dedicated methods exist:

```csharp
// Lazy — marks for recreation, current snapshot stays visible until next draw
layout.InvalidateCacheWithPrevious();

// Immediate — destroys snapshot now, useful on hide/dispose
layout.DestroyRenderingObject();
```

---

## Cache Sharing

When many instances of the same control type appear on one Canvas (e.g. 50 divider lines, repeated icons), each normally allocates its own `CachedObject`. `CacheSharing=Shared` collapses all of them to a single shared entry stored in `Canvas.SharedCache`.

**Eligible cache types:** `Operations`, `Image`, `GPU`. (`OperationsFull` and composite types are excluded.)

### Usage

```csharp
public class DividerLine : SkiaShape
{
    public DividerLine()
    {
        Type = ShapeType.Rectangle;
        HeightRequest = 1;
        HorizontalOptions = LayoutOptions.Fill;
        BackgroundColor = Colors.Gray;
        UseCache = SkiaCacheType.Image;
        CacheSharing = CacheSharingType.Shared;
    }
}
```

First instance to render creates the `CachedObject` and stores it in `Superview.SharedCache`. Every subsequent instance of the same type reads that entry — no re-render, no extra allocation.

### Invalidation in shared mode

Per-instance `InvalidateCache()` is intentionally bypassed — the shared snapshot is considered valid for all peers. To force a re-render for every instance of a type:

```csharp
myCanvas.SharedCache.Free<DividerLine>();        // by generic type
myCanvas.SharedCache.Free(typeof(DividerLine));  // by Type reference
myCanvas.SharedCache.Free();                     // evict everything
```

Disposing one instance does **not** clear the shared entry. The entry lives until the Canvas disposes or you call `SharedCache.Free(...)`.

### When to use

Good fit: controls that are visually identical across all instances and change infrequently — separators, rule lines, repeated decorative icons.

Poor fit: controls whose appearance differs per instance (different text, colors, images) — all instances would render as a clone of the first.

---

## Resource Management (DisposableManager)

Render objects must not be disposed mid-frame — GPU operations and background threads may still reference them. DrawnUI queues disposals through the canvas `DisposableManager`, which disposes them a few frames later (3 by default), at the start of a frame.

Always use:

```csharp
control.DisposeObject(resource);  // safe, deferred disposal
```

Never call `.Dispose()` directly on a `CachedObject`, `SKSurface`, or `SKPicture` obtained from the rendering pipeline — let `DisposableManager` handle it.

---

## ImageComposite Internals

`ImageComposite` (and its GPU variant) maintains a single off-screen surface. On each frame it:

1. Calls `SetupRenderingWithComposition` to compute dirty child regions into `DirtyChildrenInternal`.
2. Erases only those regions on the surface.
3. Repaints background (`PaintTintBackground`) for dirty areas.
4. Redraws only dirty children via the layout-specific draw path (`DrawStack`, `DrawChildrenGrid`, `RenderViewsList`).

A child that changed itself is erased and redrawn whole, together with the siblings it overlaps. A change that started
deeper (`Update()` / `Repaint()` on a control inside an uncached child) is redrawn by area: the composite erases the
pixels that control can paint (`DirtyRegion`, shadows and effects included) and redraws the child clipped to them
(`RenderCompositionChild`). When a control between them has a transform, a visual effect or is a backdrop, the child
is redrawn whole instead. A layout change, or more than `MaxCompositionAreas` areas, or areas covering more than
`MaxCompositionShare` of the composite, make the record full. `LastCompositeRecord` tells whether the last record was
partial, which children it redrew, the `Areas` it erased and the controls redrawn by area (`Changed`).

`RenderObjectPrevious` acts as a wrapper: each draw replaces the wrapper reference but reuses the same underlying surface, avoiding a full re-allocation.

**Child invalidation hooks:**
- `OnChildAdded` / `OnChildRemoved` — mark the child dirty (`TrackChildAsDirty`)
- `OnChildrenChanged` — calls `Invalidate()` when `NeedAutoSize` is true

---

## Performance Tips

- Cache as high up the tree as the content stability allows. A stable header cached once at the container level costs far less than caching each child label individually.
- On a live canvas (camera preview, animated background, video), even small but visually stable overlay controls benefit from cache — the subtree is blitted instead of rebuilt every frame.
- For controls with `IsParentIndependent=true` and explicit `HeightRequest`, property changes do not force parent re-measure — useful for status labels inside auto-sized containers.
- `Repaint()` instead of `Update()` when only position or transform changed — it preserves the cache.

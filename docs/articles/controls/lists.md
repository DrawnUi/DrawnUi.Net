---
title: Scrolling Lists
description: Everything about DrawnUI templated scrolling lists — how they work, which strategy fits your content, recycling, big data sources and LoadMore.
categories: [MAUI, DrawnUI]
tags: [drawnui, skiasharp, recycled-cells, virtualization, lists, performance]
---

# Scrolling Lists

Lists are where drawn UI pays off the most: instead of hundreds of native views, a DrawnUI list is a `SkiaScroll` hosting one templated `SkiaLayout` that draws only what's on screen — and can cache, recycle and pre-prepare cells in ways native list controls can't.

This is the general guide: how the pieces fit, which setup matches your content, and how lists behave with big data sources.

> [!TIP]
> Want the smoothest list right away? [Smooth Recycled Lists](smooth-lists.md) has the setup and code for contacts, feeds and endless feeds.

## Anatomy

```xml
<draw:SkiaScroll LoadMoreCommand="{Binding CommandLoadMore}" LoadMoreOffset="200">
    <draw:SkiaLayout
        Type="Column"
        ItemsSource="{Binding Items}"
        RecyclingTemplate="Enabled"
        MeasureItemsStrategy="MeasureFirst"
        Virtualisation="Enabled">
        <draw:SkiaLayout.ItemTemplate>
            <DataTemplate>
                <views:MyCell />
            </DataTemplate>
        </draw:SkiaLayout.ItemTemplate>
    </draw:SkiaLayout>
</draw:SkiaScroll>
```

- **`SkiaScroll`** owns the viewport: offset, gestures, inertia, `LoadMoreCommand`, programmatic scrolls (`ScrollToIndex`).
- **Templated `SkiaLayout`** (usually via `SkiaStack`) owns the items: measurement, cell creation/recycling, virtualization.
- **Cell**: any control created from `ItemTemplate` — for recycling scenarios derive from `SkiaDynamicDrawnCell` (see [Recycled Cells](../advanced/recycled-cells.md)).

## Two main knobs

**`RecyclingTemplate`** (default `Enabled`) — who owns cell instances:
- `Disabled`: one view per item, kept alive and bound. Fast revisits, memory grows with item count.
- `Enabled`: a small pool of cells is re-bound as items scroll in and out. Memory stays flat for infinite feeds; each appearing cell pays a re-bind.

**`MeasureItemsStrategy`** (default `MeasureAll`) — when items get measured:
- `MeasureAll`: every item measured, items added or replaced later measured as they arrive. Simple and exact for rows of any height; startup cost grows with count.
- `MeasureFirst`: measures ONE cell, positions every row arithmetically from that size. Zero per-item measuring — but requires truly uniform row heights: a row of another height is cut or padded to the first row's height.
- `MeasureVisible`: measures what's on screen now, the rest in background batches. Instant startup with thousands of uneven items; content size refines as measurement progresses.

## Which setup for which content

| Your content | Recipe |
|---|---|
| **1. Small static list** — every item keeps its own view, like MAUI `BindableLayout.ItemTemplate` | `MeasureAll` + `RecyclingTemplate="Disabled"` |
| **2. Many uniform-height rows, large cells** — card feeds, few visible per screen | `RecyclingTemplate="Enabled"` + `MeasureFirst` |
| **3. Many uniform rows, small height** — phone book, dozens visible per screen | `SkiaCachedStack` |
| **4. Uneven rows, small height** | `SkiaCachedStack` |
| **5. Uneven rows, medium-large height** — social feed, chat | `MeasureVisible` + `RecyclingTemplate="Enabled"`, plain `SkiaStack` |

Why each wins:

**1 — Small static list.** Everything measured once, every item keeps its bound, cached view. No recycling churn at all — affordable exactly because the list is small.

**2 — Uniform large cells.** `MeasureFirst` turns layout into arithmetic: adds, removes and scrolling cost no measurement. Recycling keeps memory flat. Hard requirement: heights must be **truly uniform** — if any cell can differ, use `MeasureVisible`.

**3 / 4 — Many small rows.** With dozens of cells visible, even cheap per-cell draws add up every frame. `SkiaCachedStack` records the viewport (± one viewport of overscan) into a single cached plane and *blits* it while scrolling, re-recording per half-viewport of drift. Internally it runs `MeasureVisible` with the prepared-views pipeline — cells are bound and measured off the render thread, ahead of the scroll — so uneven heights (case 4) work natively.

Two knobs control that rhythm, and they work as a pair:

| Property | Default | Meaning |
|---|---|---|
| `VirtualisationInflatedRatio` | `1.0` | **Band size.** The plane covers the viewport ± this many viewports. |
| `PlaneRefreshRatio` | `0.5` | **Drift before a re-record**, as a fraction of viewport height. |

Keep `PlaneRefreshRatio` below `VirtualisationInflatedRatio`. The plane can only be blitted while it still covers the visible viewport, so a drift equal to the band ratio exhausts the coverage exactly and the frame falls back to drawing cells live. The defaults re-record after half a screen of scrolling with half a screen of coverage still in hand. Raise both together for fewer, larger records; lower them for more frequent, cheaper ones.

To check the plane is doing its job, read the stack's `DebugString`: it prints `plane [top..bottom] valid=True` when a plane is installed, or `plane none` when every frame is still drawing cells live. A second tell is `drawn X-Y` — blit frames never re-run the stack draw, so those indices stay frozen while the content moves. If `drawn` changes on every few pixels of scrolling, you are not blitting.

**5 — Uneven medium-large cells.** Few cells visible means per-cell caching already carries the frame; a band plane would add little. This is the [News Feed Tutorial](../news-feed-tutorial.md) configuration.

## Big data sources

You can bind a huge in-memory list directly: when a templated `ItemsSource` exceeds `SkiaLayout.WindowSourceThreshold` (300 by default), the layout materializes only a bounded window of items and slides it internally as you scroll. Measurement, cell pools and structures all scale with the window, not with your list. The visible rows stay on the same pixels while the window slides, under a finger, a fling, the mouse wheel or a touchpad.

The window serves vertical lists: a templated `SkiaStack` (one column or a `Split` grid) and a `SkiaWrap` with `Split` columns. For a long grid of cells use a `SkiaStack` with `Split`: it recycles its cells, a templated `SkiaGrid` creates a view per item. A horizontal `SkiaRow`, a `SkiaMasonry` (each item goes under all the items above it) and a flowing `SkiaWrap` (`Split = 0`, its lines re-flow) lay out their whole `ItemsSource`; for very long horizontal or masonry lists prefer `MeasureItemsStrategy="MeasureVisible"` on a `SkiaRow`, or load pages with `LoadMoreCommand`.

`LoadMoreCommand` keeps its meaning: it fires only when the user reaches the true end of your source data — "paging within already-available data" is internal, "fetch more from the API" is yours.

## Try in browser

The same list of 100 000 recycled rows in C#, React and Rust. Only the visible cells exist; scroll fast.

<div data-drawfiddle="L7T2YmlK" data-lang="csharp" data-title="Recycled cells: 100 000 rows (C#)" data-height="460"></div>

<div data-drawfiddle="ryQqbPbc0" data-lang="tsx" data-title="Recycled cells: 100 000 rows (React)" data-height="460"></div>

<div data-drawfiddle="flwlMAAY" data-lang="rust" data-title="Recycled cells: 100 000 rows (Rust)" data-height="460"></div>

<script src="https://drawfiddle.com/embed.js" defer></script>

## Reordering

A templated list is reordered through its data: `ObservableCollection.Move(from, to)` is applied to the cells the layout already has (with `MeasureFirst` a move is a pure re-bind, no rebuild). Drag to reorder, with the list moving live under the pointer, a floating copy of the row and edge auto-scroll, is a recipe on top of that: [Drag to Reorder a List](../advanced/reorder.md).

## Programmatic scrolling

`SkiaScroll.ScrollToIndex(index, animate)` speaks your data's indices — with the built-in window engaged, jumping to a non-resident item rebases the window around the target automatically.

## Keyboard

Give the list a group role and every cell a role and a label: the list becomes one Tab stop and the arrow keys walk all its items, recycled cells that are not on screen included (they are scrolled in and then focused).

```csharp
new SkiaStack
{
    AccessibilityRole = Aria.RoleList,
    ItemsSource = Items,
    ItemTemplate = new DataTemplate(() => new ContactCell()),
}

// in the cell: AccessibilityRole = Aria.RoleButton in the constructor,
// AccessibilityLabel = the item's text in SetContent
```

Without a role on the cells the list has no items to walk and Tab never reaches it. See [Accessibility: arrow-key groups](../advanced/accessibility.md#arrow-key-groups-lists).

## Going deeper

- [Recycled Cells: Advanced Performance Techniques](../advanced/recycled-cells.md) — cell design, `SkiaDynamicDrawnCell`, per-layer caching inside cells.
- [SkiaScroll & Virtualization](../advanced/skiascroll.md) — the scroll side in detail.
- [Drag to Reorder a List](../advanced/reorder.md) — grip gesture, `ObservableCollection.Move` per slot, ghost row in an overlay, edge auto-scroll.
- [News Feed Scroller Tutorial](../news-feed-tutorial.md) — full worked example for case 5.
- [Beyond RecyclerView](https://taublast.github.io/posts/RecycledCells/) — deep-dive: a windowed, inverted chat with recycled cells and a band-plane cache.

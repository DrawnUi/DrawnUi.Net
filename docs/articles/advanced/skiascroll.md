---
description: "SkiaScroll in depth: high-performance scrolling for custom UIs, games and data-heavy apps, with virtualization, customization and best practices."
---

# Advanced Scrolling with SkiaScroll in DrawnUi

DrawnUi's SkiaScroll control provides high-performance, flexible scrolling for custom UIs, games, dashboards, and data-heavy apps. This article covers advanced usage, virtualization, customization, and best practices for SkiaScroll and related controls.

## Why SkiaScroll?
- **Smooth, pixel-perfect scrolling** on all platforms
- **Supports both vertical, horizontal, and bidirectional scrolling**
- **Virtualization** for large data sets
- **Customizable headers, footers, and overlays**
- **Pinch-to-zoom and gesture support**
- **Works with any DrawnUi content: layouts, images, shapes, etc.**

## Basic Usage

```xml
<draw:SkiaScroll Orientation="Vertical" WidthRequest="400" HeightRequest="600">
    <draw:SkiaLayout Type="Column" Spacing="10">
        <draw:SkiaLabel Text="Item 1" />
        <draw:SkiaLabel Text="Item 2" />
        <!-- More items -->
    </draw:SkiaLayout>
</draw:SkiaScroll>
```

## Multi-Directional and Zoomable Scrolling

```xml
<draw:SkiaScroll Orientation="Both" ZoomLocked="False" ZoomMin="1" ZoomMax="3">
    <draw:SkiaLayout>
        <draw:SkiaImage Source="large_map.jpg" />
    </draw:SkiaLayout>
</draw:SkiaScroll>
```

## Virtualization for Large Data Sets

Virtualization is on by default (`Virtualisation="Enabled"` is the default of every control), so a templated list draws only the cells in the viewport, even with thousands of items:

```xml
<draw:SkiaScroll Orientation="Vertical">
    <draw:SkiaLayout
        Type="Column"
        ItemsSource="{Binding LargeItemCollection}">
        <draw:SkiaLayout.ItemTemplate>
            <DataTemplate>
                <draw:SkiaLabel Text="{Binding Title}" />
            </DataTemplate>
        </draw:SkiaLayout.ItemTemplate>
    </draw:SkiaLayout>
</draw:SkiaScroll>
```

- `Virtualisation` on SkiaScroll controls viewport-based rendering.
- `Virtualisation` on SkiaLayout controls the strategy (`Disabled`, `Enabled`, `Smart`, `Managed`).
- `RecyclingTemplate="Enabled"` (default) re-binds a small pool of cells as items scroll in and out; `Disabled` keeps one view per item.
- `MeasureItemsStrategy` decides how rows get measured: `MeasureAll` (default) for rows of any height, `MeasureFirst` when every row has the same height, `MeasureVisible` for thousands of uneven rows. See [Scrolling Lists](../controls/lists.md).
- Use `VirtualisationInflated` to control how much content outside the viewport is still rendered.

## Custom Headers, Footers, and Overlays

```xml
<draw:SkiaScroll HeaderSticky="True" HeaderBehind="False">
    <draw:SkiaScroll.Header>
        <draw:SkiaShape Type="Rectangle" BackgroundColor="#3498DB" HeightRequest="80">
            <draw:SkiaLabel Text="Sticky Header" TextColor="White" FontSize="18" />
        </draw:SkiaShape>
    </draw:SkiaScroll.Header>
    <draw:SkiaLayout Type="Column">
        <!-- Content -->
    </draw:SkiaLayout>
    <draw:SkiaScroll.Footer>
        <draw:SkiaShape Type="Rectangle" BackgroundColor="#2C3E50" HeightRequest="60">
            <draw:SkiaLabel Text="Footer" TextColor="White" />
        </draw:SkiaShape>
    </draw:SkiaScroll.Footer>
</draw:SkiaScroll>
```

## Pull-to-Refresh

```xml
<draw:SkiaScroll x:Name="MyScrollView" RefreshEnabled="True">
    <draw:SkiaScroll.RefreshIndicator>
        <draw:RefreshIndicator />
    </draw:SkiaScroll.RefreshIndicator>
    <draw:SkiaLayout Type="Column">
        <!-- Content items -->
    </draw:SkiaLayout>
</draw:SkiaScroll>
```

In code-behind:
```csharp
// Runs when the user pulls past RefreshDistanceLimit, or when IsRefreshing is set to true
MyScrollView.RefreshCommand = new Command(async () =>
{
    await LoadDataAsync();
    MyScrollView.IsRefreshing = false; // hides the indicator
});
```

## Scroll Bar Indicator

```xml
<draw:SkiaScroll ScrollBarsVisibility="Vertical" Orientation="Vertical">
    <!-- Content -->
</draw:SkiaScroll>
```

`ScrollBarsVisibility` (`[Flags]`: `None`, `Vertical`, `Horizontal`) auto-creates a default `SkiaScrollBar` per axis flagged — one bar slot per axis (`ScrollBar` for vertical, `ScrollBarHorizontal` for horizontal), so `Orientation="Both"` can show both at once with `ScrollBarsVisibility="Vertical,Horizontal"`. Default `None`, zero cost when unused.

`SkiaScroll.ScrollBarThumbColor` / `ScrollBarTrackColor` tint auto-created (or assigned) `SkiaScrollBar` instances on both axes without writing code; defaults match `SkiaScrollBar`'s own.

For a custom bar, assign `ScrollBar` / `ScrollBarHorizontal` directly (shows regardless of the flag) — set `SkiaScrollBar.Dock="Start"` for RTL or a 180-rotated (inverted chat) scroll, `IsDraggable="True"` for desktop thumb drag and track press (with `GrabPadding` widening the hit area of a thin bar), `HideDelaySecs` / `HideDurationSecs` to tune the auto-hide — or implement `IScrollBar` on any `SkiaControl` for a fully custom indicator. See [Scroll Controls](../controls/scroll.md#scroll-bar-indicator) for the full property table, the draggable bar example and the `IScrollBar` example.

An auto-hiding bar also shows while the mouse is over the scroll (`ShowScrollBarsOnHover`, default true), while keyboard focus is inside it, and while `KeepScrollBarsVisible` is true. See [Scroll Controls](../controls/scroll.md#showing-an-auto-hidden-bar-without-scrolling).

`Orientation="Neither"` locks the scroll in place: no pan, no fling, and the mouse wheel is left for a parent scroll.

## Infinite and Looped Scrolling

Use SkiaScrollLooped for a gallery that starts over after its last picture:

```xml
<draw:SkiaScrollLooped Orientation="Horizontal">
    <draw:SkiaLayout Type="Row">
        <draw:SkiaImage Source="image1.jpg" />
        <draw:SkiaImage Source="image2.jpg" />
        <!-- More images -->
    </draw:SkiaLayout>
</draw:SkiaScrollLooped>
```

For a line of text that runs across the screen, see [News ticker](../controls/scroll.md#news-ticker).

## Programmatic Scrolling and Position Tracking

```csharp
// Scroll to an offset in points (down is negative); a time above 0 animates it
myScroll.ScrollTo(0, -500, 0.3f, true);

// Scroll by a distance from where it is (down and right are positive);
// called every frame it scrolls like a fling: IsScrolling, ScrollingEnded
myScroll.ScrollBy(0, 4);

// Scroll to an item of the content layout by its index
myScroll.ScrollToIndex(10, true);

// Scroll every parent SkiaScroll so a child is visible
SkiaScroll.EnsureVisible(targetElement);

// Track scroll position
float y = myScroll.ViewportOffsetY;
```

## Performance Tips
- Keep virtualization on for large lists (it is the default) and pick `MeasureItemsStrategy` from your rows
- Use `UseCache="Operations"` for static or rarely-changing content
- Avoid nesting too many scrolls; prefer flat layouts
- Use SkiaLabelFps to monitor performance
- For custom drawing, override `Paint` in your content controls

## Advanced: Custom Scroll Effects and Gestures
- Implement parallax, sticky headers, or custom scroll physics by extending SkiaScroll
- Use gesture listeners for advanced input (drag, swipe, pinch)
- Combine with SkiaDrawer for overlay panels

## Summary
SkiaScroll and related controls provide a robust, high-performance foundation for any scrolling UI in DrawnUi. With support for virtualization, zoom, custom overlays, and advanced gestures, you can build everything from chat apps to dashboards and games with smooth, responsive scrolling.

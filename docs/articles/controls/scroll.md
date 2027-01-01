---
description: "DrawnUI scroll controls: fast scrolling with virtualization, infinite scrolling, pull to refresh, headers and scroll bars."
---

# Scroll Controls

SkiaScroll moves content that is larger than the screen, from a short form to an endless feed that loads more items and refreshes when pulled. SkiaScrollLooped repeats its content without an end.

## SkiaScroll

SkiaScroll is the core scrolling container in DrawnUI, providing smooth scrolling capabilities with physics-based animations and gesture handling.

### Basic Usage

```xml
<DrawUi:SkiaScroll 
    Orientation="Vertical"
    WidthRequest="400"
    HeightRequest="600">
    
    <DrawUi:SkiaLayout Type="Column" Spacing="10">
        <DrawUi:SkiaLabel Text="Item 1" />
        <DrawUi:SkiaLabel Text="Item 2" />
        <DrawUi:SkiaLabel Text="Item 3" />
        <!-- More items -->
    </DrawUi:SkiaLayout>
    
</DrawUi:SkiaScroll>
```

### Multi-Directional Scrolling

SkiaScroll supports scrolling in multiple directions:

```xml
<DrawUi:SkiaScroll
    Orientation="Both"
    HorizontalOptions="Fill"
    VerticalOptions="Fill">
    
    <DrawUi:SkiaLayout
        HeightRequest="1500"
        WidthRequest="1500">
        <!-- Content larger than viewport -->
        <DrawUi:SkiaImage Source="large_image.jpg" />
    </DrawUi:SkiaLayout>
    
</DrawUi:SkiaScroll>
```

### Zoomable Content

SkiaScroll supports pinch-to-zoom functionality:

```xml
<DrawUi:SkiaScroll
    Orientation="Both"
    ZoomLocked="False"
    ZoomMin="1"
    ZoomMax="3">
    
    <DrawUi:SkiaLayout>
        <DrawUi:SkiaImage Source="zoomable_image.jpg" />
    </DrawUi:SkiaLayout>
    
</DrawUi:SkiaScroll>
```

The zoom properties control the behavior:
- `ZoomLocked`: When true, prevents zooming
- `ZoomMin`: Minimum zoom level (1.0 = original size)
- `ZoomMax`: Maximum zoom level

### Key Properties

| Property | Type | Description |
|----------|------|-------------|
| `Orientation` | ScrollOrientation | Direction of scrolling: `Vertical`, `Horizontal`, `Both`, or `Neither` to lock the scroll in place (no pan, fling or mouse wheel; the wheel reaches a parent scroll) |
| `Content` | SkiaControl | Scrollable content |
| `Header` | SkiaControl | Optional header element |
| `Footer` | SkiaControl | Optional footer element |
| `HeaderSticky` | bool | If true, header remains fixed during scrolling |
| `HeaderBehind` | bool | If true, header appears behind scrollable content |
| `ViewportOffsetX` | float | Horizontal scroll position |
| `ViewportOffsetY` | float | Vertical scroll position |
| `UseVirtual` | bool | Read-only. True for scrolls that draw their content themselves instead of a measured `Content` tree (`VirtualScroll`, wheel pickers); templated lists virtualize through their layout instead |
| `AutoCache` | bool | Default true. Draws the resting scroll from one recorded picture, see [Automatic cache](#automatic-cache) |
| `RespondsToGestures` | bool | Default true. Set false and the scroll ignores pan, fling and mouse wheel; scrolling by code (`ScrollTo...`, offsets) keeps working. Prefer it over `Orientation="Neither"` when the scroll must stay scrollable from code |

### Scrolling Behavior Properties

| Property | Type | Description |
|----------|------|-------------|
| `ScrollVelocityThreshold` | float | Static, for all scrolls. Velocity below which pan micro-gestures are ignored, default 5 |
| `ThesholdSwipeOnUp` | float | Static (spelled this way in code). Minimum velocity in points/sec for a fling when the finger lifts, default 20 |
| `SystemAnimationTimeSecs` | float | Static. Duration of snapping and scroll-to-top animations, default 0.2 |
| `ParallaxOverscrollEnabled` | bool | Enables parallax effect when overscrolling |
| `Bounces` | bool | Bounces at the edges, default true |
| `HeaderParallaxRatio` | double | Controls parallax effect for header |

### Headers and Footers

SkiaScroll supports header and footer elements that can behave in special ways:

```xml
<DrawUi:SkiaScroll HeaderSticky="True" HeaderBehind="False">
    
    <DrawUi:SkiaScroll.Header>
        <DrawUi:SkiaShape Type="Rectangle" BackgroundColor="#3498DB" HeightRequest="80">
            <DrawUi:SkiaLabel 
                Text="Sticky Header" 
                TextColor="White" 
                HorizontalOptions="Center" 
                VerticalOptions="Center"
                FontSize="18" />
        </DrawUi:SkiaShape>
    </DrawUi:SkiaScroll.Header>
    
    <DrawUi:SkiaLayout Type="Column" Spacing="10">
        <!-- Content items -->
    </DrawUi:SkiaLayout>
    
    <DrawUi:SkiaScroll.Footer>
        <DrawUi:SkiaShape Type="Rectangle" BackgroundColor="#2C3E50" HeightRequest="60">
            <DrawUi:SkiaLabel 
                Text="Footer" 
                TextColor="White" 
                HorizontalOptions="Center" 
                VerticalOptions="Center" />
        </DrawUi:SkiaShape>
    </DrawUi:SkiaScroll.Footer>
    
</DrawUi:SkiaScroll>
```

### Scrolling to Position

Offsets are the content offset, so they are negative when scrolled down or right: Y = -500 is 500 points down.

```csharp
// Scroll to a specific position (x, y, maxTimeSecs, clamp)
myScroll.ScrollTo(0, -500, 0, true); // Jump to Y = 500

// Scroll with animation
myScroll.ScrollTo(0, -500, 0.25f, true); // Animated scroll

// Scroll to a child of the content layout by index
myScroll.ScrollToIndex(5, true);

// The same child in the middle of the view
myScroll.ScrollToIndex(5, true, RelativePositionType.Center);

// Bring any control inside the scroll into view
SkiaScroll.EnsureVisible(targetElement);

// First and last item, also in big lists that keep only part of their items loaded
myScroll.ScrollToTop(0.25f);
myScroll.ScrollToBottom(0.25f);
```

### Scrolling by a distance

`ScrollBy(dx, dy)` moves the content by `dx`, `dy` points from where it is, at once, and keeps it inside the content. Positive values move toward the end (down, right).

```csharp
// Auto-scroll: call it every frame from a ticker or your own animator
myScroll.ScrollBy(0, 4);
```

Called frame after frame, it counts as scrolling, as a fling does: `IsScrolling` is true, the content is not re-recorded into a picture each frame, and `ScrollingEnded` fires one frame after the last call.

### Virtualization

Virtualization is on by default: a templated layout inside a `SkiaScroll` draws only the cells in the viewport (`Virtualisation="Enabled"` is the default of every control), and `RecyclingTemplate="Enabled"` (also the default) re-binds a small pool of cells as items scroll in and out.

```xml
<DrawUi:SkiaScroll Orientation="Vertical">
    <DrawUi:SkiaLayout
        Type="Column"
        ItemsSource="{Binding LargeItemCollection}">
        <DrawUi:SkiaLayout.ItemTemplate>
            <DataTemplate>
                <DrawUi:SkiaLabel Text="{Binding Title}" />
            </DataTemplate>
        </DrawUi:SkiaLayout.ItemTemplate>
    </DrawUi:SkiaLayout>
</DrawUi:SkiaScroll>
```

How rows get measured is `MeasureItemsStrategy` on the layout: `MeasureAll` (default) measures every item, so rows of any height come out exact; `MeasureFirst` measures one row and gives every row its size, for lists whose rows all share one height; `MeasureVisible` measures what is on screen and the rest in background, for thousands of uneven rows. See [Scrolling Lists](lists.md) to pick a setup.

### Automatic cache

`AutoCache` is on by default. While the scroll rests, it draws what is visible from one recorded picture. While it moves, it draws with the `UseCache` you set on it. A changed row, an image that arrives and an added item show at once.

Set `AutoCache = false` on a scroll when:

- its content holds a [SkiaBackdrop](layouts.md#skiabackdrop), because the glass copies what is behind it each time it is drawn
- its content holds [native fields](native-integration.md), whose parents need no cache either
- your code moves it on every frame through `ViewportOffsetX` or `ViewportOffsetY`, like the [news ticker](#news-ticker). With [ScrollBy](#scrolling-by-a-distance) instead, `AutoCache` can stay on, because the scroll then counts as moving

Here a glass caption lies over a photo inside the scroll:

```csharp
new SkiaScroll
{
    AutoCache = false, // the glass follows what is behind it
    HorizontalOptions = LayoutOptions.Fill,
    VerticalOptions = LayoutOptions.Fill,
    Content = new SkiaLayer
    {
        HeightRequest = 240,
        Children =
        {
            new SkiaImage
            {
                Source = "harbor.jpg",
                Aspect = TransformAspect.AspectCover,
            }.Fill(),

            new SkiaShape
            {
                UseCache = SkiaCacheType.None,
                HeightRequest = 72,
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.End,
                Children =
                {
                    new SkiaBackdrop
                    {
                        Blur = 12,
                        BackgroundColor = Color.Parse("#66101828"),
                    }.Fill(),

                    new SkiaLabel("Old harbor")
                    {
                        FontSize = 20,
                        TextColor = Colors.White,
                    }.Center(),
                }
            },
        }
    }
}
```

A photo and its glass can also share one parent with `UseCache = SkiaCacheType.Image`. Then the scroll keeps `AutoCache` on.

`SkiaDrawer` has the same property and works the other way round: it draws from a recorded picture while it slides, and with your `UseCache` at rest.

### Forms and the on-screen keyboard

On phones, `AdaptToKeyboardAuto = true` keeps the focused field of a form above the on-screen keyboard: the scroll moves the field up, `AdaptToKeyboardGap` points above the keyboard (8 by default), and makes room for the last field while the keyboard is up. See [On-screen Keyboard over a Form](../advanced/keyboard.md).

### Pull-to-Refresh

SkiaScroll supports pull-to-refresh functionality. It needs `RefreshEnabled`, a `RefreshIndicator` and a `RefreshCommand`:

```xml
<DrawUi:SkiaScroll
    x:Name="MyScrollView"
    RefreshEnabled="True"
    RefreshCommand="{Binding RefreshCommand}"
    IsRefreshing="{Binding IsRefreshing}">
    
    <DrawUi:SkiaScroll.RefreshIndicator>
        <DrawUi:RefreshIndicator />
    </DrawUi:SkiaScroll.RefreshIndicator>
    
    <DrawUi:SkiaLayout Type="Column">
        <!-- Content items -->
    </DrawUi:SkiaLayout>
    
</DrawUi:SkiaScroll>
```

Pulling past the limit sets `IsRefreshing` (two-way by default) and runs `RefreshCommand`. In the view model:
```csharp
// RefreshCommand runs this
private async Task RefreshAsync()
{
    // Perform refresh operation
    await LoadDataAsync();
    
    // End refreshing state, the scroll returns to the top
    IsRefreshing = false;
}
```

`RefreshDistanceLimit` (default 150) and `RefreshShowDistance` (default 50) set, in points, how far the user pulls and where the indicator stays while refreshing.

## SkiaScrollLooped

SkiaScrollLooped is a SkiaScroll that continues with its first item after the last one. Use it for a gallery people can swipe through without reaching an end.

### Basic Usage

```xml
<DrawUi:SkiaScrollLooped 
    Orientation="Horizontal"
    WidthRequest="400"
    HeightRequest="200">
    
    <DrawUi:SkiaLayout Type="Row" Spacing="10">
        <DrawUi:SkiaImage Source="image1.png" WidthRequest="400" HeightRequest="200" />
        <DrawUi:SkiaImage Source="image2.png" WidthRequest="400" HeightRequest="200" />
        <DrawUi:SkiaImage Source="image3.png" WidthRequest="400" HeightRequest="200" />
    </DrawUi:SkiaLayout>
    
</DrawUi:SkiaScrollLooped>
```

### News ticker

One line of text comes in from the right, leaves on the left and starts again. Set `IsBanner` to true, so the end and the start are not joined, and let an animator move the content:

```csharp
using DrawnUi.Draw;

public class NewsTicker : SkiaScrollLooped
{
    private SkiaValueAnimator _animator;
    private double _distance;

    /// <summary>
    /// Points per second.
    /// </summary>
    public double PointsPerSecond { get; set; } = 70;

    public NewsTicker()
    {
        Orientation = ScrollOrientation.Horizontal;
        IsBanner = true;
        AutoCache = false;
        InputTransparent = true;
    }

    protected override void OnMeasured()
    {
        base.OnMeasured();

        // from just outside the right edge until the last letter has left on the left
        var distance = ContentSize.Units.Width + Viewport.Units.Width;
        if (distance <= 0 || distance == _distance)
            return;

        _distance = distance;

        _animator?.Stop();
        _animator?.Dispose();

        _animator = new SkiaValueAnimator(this)
        {
            mMinValue = 0,
            mMaxValue = distance,
            Speed = distance / PointsPerSecond * 1000,
            Easing = Easing.Linear,
            Repeat = -1,
            OnUpdated = value => ViewportOffsetX = (float)(Viewport.Units.Width - value)
        };

        _animator.Start();
    }

    public override void OnDisposing()
    {
        _animator?.Stop();
        _animator?.Dispose();

        base.OnDisposing();
    }
}
```

Put it on a page like any other control. Its content can be a label, or a row with pictures and text:

```csharp
new NewsTicker
{
    HeightRequest = 40,
    HorizontalOptions = LayoutOptions.Fill,
    BackgroundColor = Colors.Black,
    Content = new SkiaLabel("Ferry 14 leaves at 18:20 from pier 3.")
    {
        FontSize = 20,
        TextColor = Colors.White,
        UseCache = SkiaCacheType.Operations
    }
}
```

The label keeps its own cache, so each frame only moves a recorded picture. `AutoCache = false` stops the scroll from recording itself again on every frame. `InputTransparent = true` lets taps and swipes reach the page behind.

### Current Index Tracking

SkiaScrollLooped can track the current visible index. Set `TrackIndexPosition` to the point of the viewport to track, then read `CurrentIndex` or handle `IndexChanged`:

```csharp
var scrollLooped = new SkiaScrollLooped
{
    Orientation = ScrollOrientation.Horizontal,
    TrackIndexPosition = RelativePositionType.Center,
    WidthRequest = 400,
    HeightRequest = 200,
    Content = new SkiaRow
    {
        Children =
        {
            new SkiaLabel("Lucerne")
            {
                WidthRequest = 240
            },
            new SkiaLabel("Positano")
            {
                WidthRequest = 240
            },
            new SkiaLabel("Kawaguchi")
            {
                WidthRequest = 240
            }
        }
    }
}
.Adapt(me => me.IndexChanged += (_, index) => Debug.WriteLine($"Center item {index}"));
```

## Advanced Usage

### Row of cards

Cards follow each other without an end. When each card should stop in the middle, use [SkiaCarousel](carousels.md).

```xml
<DrawUi:SkiaScrollLooped 
    x:Name="Carousel"
    Orientation="Horizontal"
    WidthRequest="400"
    HeightRequest="300">
    
    <DrawUi:SkiaLayout Type="Row" Spacing="20" Padding="20,0">
        <!-- Card 1 -->
        <DrawUi:SkiaShape Type="Rectangle" BackgroundColor="White" CornerRadius="16"
                   WidthRequest="300" HeightRequest="250">
            <DrawUi:SkiaShape.Shadows>
                <DrawUi:SkiaShadow Color="#40000000" Blur="10" Y="4" />
            </DrawUi:SkiaShape.Shadows>
            
            <DrawUi:SkiaLayout Type="Column" Padding="20">
                <DrawUi:SkiaLabel Text="Card 1" FontSize="24" TextColor="#333333" />
                <DrawUi:SkiaLabel Text="Swipe to see more cards" FontSize="16" TextColor="#666666" />
            </DrawUi:SkiaLayout>
        </DrawUi:SkiaShape>
        
        <!-- Card 2 -->
        <DrawUi:SkiaShape Type="Rectangle" BackgroundColor="White" CornerRadius="16"
                   WidthRequest="300" HeightRequest="250">
            <DrawUi:SkiaShape.Shadows>
                <DrawUi:SkiaShadow Color="#40000000" Blur="10" Y="4" />
            </DrawUi:SkiaShape.Shadows>
            
            <DrawUi:SkiaLayout Type="Column" Padding="20">
                <DrawUi:SkiaLabel Text="Card 2" FontSize="24" TextColor="#333333" />
                <DrawUi:SkiaLabel Text="Swipe to see more cards" FontSize="16" TextColor="#666666" />
            </DrawUi:SkiaLayout>
        </DrawUi:SkiaShape>
        
        <!-- Card 3 -->
        <DrawUi:SkiaShape Type="Rectangle" BackgroundColor="White" CornerRadius="16"
                   WidthRequest="300" HeightRequest="250">
            <DrawUi:SkiaShape.Shadows>
                <DrawUi:SkiaShadow Color="#40000000" Blur="10" Y="4" />
            </DrawUi:SkiaShape.Shadows>
            
            <DrawUi:SkiaLayout Type="Column" Padding="20">
                <DrawUi:SkiaLabel Text="Card 3" FontSize="24" TextColor="#333333" />
                <DrawUi:SkiaLabel Text="Swipe to see more cards" FontSize="16" TextColor="#666666" />
            </DrawUi:SkiaLayout>
        </DrawUi:SkiaShape>
    </DrawUi:SkiaLayout>
    
</DrawUi:SkiaScrollLooped>
```

### Looped image gallery

```xml
<DrawUi:SkiaScrollLooped 
    Orientation="Horizontal"
    WidthRequest="400"
    HeightRequest="400">
    
    <DrawUi:SkiaLayout Type="Row">
        <DrawUi:SkiaImage Source="image1.jpg" WidthRequest="400" HeightRequest="400" />
        <DrawUi:SkiaImage Source="image2.jpg" WidthRequest="400" HeightRequest="400" />
        <DrawUi:SkiaImage Source="image3.jpg" WidthRequest="400" HeightRequest="400" />
        <DrawUi:SkiaImage Source="image4.jpg" WidthRequest="400" HeightRequest="400" />
    </DrawUi:SkiaLayout>
    
</DrawUi:SkiaScrollLooped>
```

## RefreshIndicator

`RefreshIndicator` can use Lottie and anything as ActivityIndicator or for your scroll RefreshView. It provides customizable pull-to-refresh functionality. It draws only the content you put inside it. The refresh state and command live on the `SkiaScroll`.

### Basic Usage

```xml
<DrawUi:SkiaScroll
    RefreshEnabled="True"
    IsRefreshing="{Binding IsRefreshing}"
    RefreshCommand="{Binding RefreshCommand}">
    <DrawUi:SkiaScroll.RefreshIndicator>
        <DrawUi:RefreshIndicator />
    </DrawUi:SkiaScroll.RefreshIndicator>

    <!-- Scroll content -->
</DrawUi:SkiaScroll>
```

### Lottie Animation Indicator

```xml
<DrawUi:RefreshIndicator>
    <DrawUi:SkiaLottie
        Source="Lottie/refresh.json"
        AutoPlay="True"
        Repeat="-1"
        WidthRequest="40"
        HeightRequest="40" />
</DrawUi:RefreshIndicator>
```

### Custom Refresh Indicator

```xml
<DrawUi:RefreshIndicator>
    <DrawUi:SkiaLayout Type="Row" Spacing="10">
        <DrawUi:SkiaShape Type="Circle"
                   BackgroundColor="Blue"
                   WidthRequest="8"
                   HeightRequest="8" />
        <DrawUi:SkiaShape Type="Circle"
                   BackgroundColor="Blue"
                   WidthRequest="8"
                   HeightRequest="8" />
        <DrawUi:SkiaShape Type="Circle"
                   BackgroundColor="Blue"
                   WidthRequest="8"
                   HeightRequest="8" />
    </DrawUi:SkiaLayout>
</DrawUi:RefreshIndicator>
```

### Building a Feed with Pull-to-Refresh

```xml
<DrawUi:SkiaScroll
    x:Name="FeedScroll"
    RefreshEnabled="True"
    IsRefreshing="{Binding IsRefreshing}"
    RefreshCommand="{Binding RefreshCommand}">

    <DrawUi:SkiaScroll.RefreshIndicator>
        <DrawUi:RefreshIndicator />
    </DrawUi:SkiaScroll.RefreshIndicator>
    
    <DrawUi:SkiaLayout 
        Type="Column" 
        Spacing="12" 
        Padding="16"
        ItemsSource="{Binding FeedItems}">
        <DrawUi:SkiaLayout.ItemTemplate>
            <DataTemplate>
                <DrawUi:SkiaShape Type="Rectangle" BackgroundColor="White" CornerRadius="8">
                    <DrawUi:SkiaShape.Shadows>
                        <DrawUi:SkiaShadow Color="#20000000" Blur="4" Y="2" />
                    </DrawUi:SkiaShape.Shadows>
                    
                    <DrawUi:SkiaLayout Type="Column" Padding="16">
                        <DrawUi:SkiaLabel Text="{Binding Title}" FontSize="18" TextColor="#333333" />
                        <DrawUi:SkiaLabel Text="{Binding Description}" FontSize="14" TextColor="#666666" />
                    </DrawUi:SkiaLayout>
                </DrawUi:SkiaShape>
            </DataTemplate>
        </DrawUi:SkiaLayout.ItemTemplate>
    </DrawUi:SkiaLayout>
    
</DrawUi:SkiaScroll>
```

## Scroll Bar Indicator

SkiaScroll can show a scroll bar overlay indicating position and content size, same customization principle as `RefreshIndicator`: implement `IScrollBar` for a fully custom look, or use the built-in `SkiaScrollBar`.

### Declarative (no code)

Set `ScrollBarsVisibility` to auto-create a default `SkiaScrollBar` per axis. Default is `None` (no bar, zero cost).

```xml
<DrawUi:SkiaScroll ScrollBarsVisibility="Vertical" Orientation="Vertical">
    <!-- content -->
</DrawUi:SkiaScroll>
```

`ScrollBarsVisibility` is `[Flags]`: `None`, `Vertical`, `Horizontal` — set both for `Orientation="Both"` to get one bar per axis (vertical bar docked right, horizontal bar docked bottom):

```xml
<DrawUi:SkiaScroll Orientation="Both" ScrollBarsVisibility="Vertical,Horizontal">
    <!-- content -->
</DrawUi:SkiaScroll>
```

Tint auto-created bars without instantiating your own via `ScrollBarThumbColor` / `ScrollBarTrackColor` on `SkiaScroll` — pushed to both `ScrollBar` and `ScrollBarHorizontal` whenever they are `SkiaScrollBar` instances (auto-created or assigned). Defaults match `SkiaScrollBar`'s own defaults (`#66888888` thumb, transparent track):

```xml
<DrawUi:SkiaScroll
    Orientation="Both"
    ScrollBarsVisibility="Vertical,Horizontal"
    ScrollBarThumbColor="#99FF6600"
    ScrollBarTrackColor="#22000000">
    <!-- content -->
</DrawUi:SkiaScroll>
```

### Custom bar instance

Assign `ScrollBar` (vertical axis) and/or `ScrollBarHorizontal` directly (code-behind) for full control over appearance — an explicit assignment always shows regardless of `ScrollBarsVisibility`:

```csharp
new SkiaScroll
{
    Orientation = ScrollOrientation.Vertical,
    ScrollBar = new SkiaScrollBar
    {
        ThumbColor = Color.FromArgb("#99FF6600"),
        Thickness = 6,
        HideDelaySecs = 2,
    },
    Content = new SkiaLayout { Type = LayoutType.Column, /* items */ },
}
```

`SkiaScrollBar` properties:

| Property | Type | Description |
|----------|------|-------------|
| `Dock` | `ScrollBarDock` | `End` (default, right/bottom) or `Start` (left/top) — use `Start` for RTL or a 180-rotated (inverted chat) scroll |
| `ThumbColor` | `Color` | Moving thumb color |
| `TrackColor` | `Color` | Static track color, transparent by default |
| `Thickness` | `double` | Bar thickness in points |
| `EdgeMargin` | `double` | Distance from the docked edge |
| `MinThumbSize` | `double` | Minimum thumb length for very long content, default 32 |
| `AutoHide` | `bool` | Fades out after scrolling stops, default true |
| `HideDelaySecs` | `double` | Seconds after scrolling stops before the fade-out starts, default 1 |
| `HideDurationSecs` | `double` | Seconds the fade-out takes, default 0.25 |
| `IsDraggable` | `bool` | Desktop behavior: drag the thumb, press the track to jump there. Default false, the bar only indicates and every gesture passes through to the content |
| `GrabPadding` | `double` | Extra hit area in points on both sides of a draggable bar, so a thin bar is easy to grab with a mouse, default 8 |

A bar set on a `SkiaScroll` is `IsParentIndependent`: its thumb resizing (overscroll squash, content growth) never re-measures the scroll or the layout around it.

### Showing an auto-hidden bar without scrolling

An auto-hiding bar also fades in and stays visible, without any scrolling, while:

- the mouse or pen is over the scroll, including over buttons and other content inside it. `ShowScrollBarsOnHover` on `SkiaScroll`, default `true`; touch never hovers, so phones and tablets are unaffected;
- keyboard focus is on a control inside the scroll (Tab navigation, see [Accessibility](../advanced/accessibility.md#keyboard-navigation));
- `KeepScrollBarsVisible` is `true`, for your own reasons, for example while an item of the list is selected.

Once none of them holds it, the bar hides after `HideDelaySecs` as usual. A bar only shows when there is something to scroll.

```csharp
new SkiaScroll
{
    ScrollBarsVisibility = ScrollBarVisibility.Vertical,
    ShowScrollBarsOnHover = true,                       // default
    KeepScrollBarsVisible = viewModel.HasSelection,     // bindable
    Content = /* items */,
}
```

On .NET MAUI, Blazor and the pure WebAssembly head, leaving the canvas straight from the scroll (out of the window, or onto a native control next to the canvas) does not end the hover: the bar stays until the mouse comes back over the canvas. On WPF and OpenTK leaving the window ends it.

### Draggable bar (desktop)

Set `IsDraggable` on your `SkiaScrollBar` instance (there is no flag for it on `SkiaScroll`, auto-created bars stay display-only). A gesture that starts on the bar, thumb or track, belongs to the bar until the pointer goes up: dragging the thumb scrolls, pressing the track jumps there with the thumb centered under the pointer. An auto-hidden bar shows again the moment it is grabbed.

```csharp
new SkiaScroll
{
    Orientation = ScrollOrientation.Vertical,
    ScrollBar = new SkiaScrollBar
    {
        IsDraggable = true,
        GrabPadding = 10,   // a 4pt bar gets a 24pt wide hit area
        Thickness = 4,
        AutoHide = false,   // desktop apps usually keep the bar visible
    },
    Content = new SkiaLayout { Type = LayoutType.Column, /* items */ },
}
```

### Fully custom indicator

Implement `IScrollBar` directly (any `SkiaControl`) for a non-default look — a minimap, an animated thumb, etc:

```csharp
public class MyScrollBar : SkiaLayout, IScrollBar
{
    public void SetScrollProgress(ScrollOrientation orientation, float progress,
        float thumbSizeRatio, float overscrollPts, bool isScrolling)
    {
        // progress: 0-1 position along the axis
        // thumbSizeRatio: viewport/content size, >=1 means nothing to scroll
        // overscrollPts: current overscroll distance
        // isScrolling: user panning or animation running
    }

    // optional: the scroll asks the bar to stay visible (mouse over it, keyboard focus inside it)
    public void SetKeepVisible(bool keep) { }
}
```

## Screen readers

Screen readers page a `SkiaScroll` along its axis (TalkBack scroll forward / back, VoiceOver three-finger swipe) and scroll any control they move to into view. `AccessibilityPage(vertical, forward)` does it from code: it moves by the viewport less a tenth and returns false when the content cannot move that way, so the reader says there are no more pages. See [Accessibility](../advanced/accessibility.md#screen-reader-actions).

## Performance Considerations

### Virtualization

For optimal performance with large datasets:
- Keep the defaults: `Virtualisation="Enabled"` and `RecyclingTemplate="Enabled"` on the templated layout
- Pick `MeasureItemsStrategy` from your rows: `MeasureAll` (default) for any heights, `MeasureFirst` when every row has the same height, `MeasureVisible` for thousands of uneven rows
- See [Scrolling Lists](lists.md) for the full strategy picker

### Content Size

When working with infinite scrolling:
- Monitor memory usage, especially with large images
- Use `UseCache="Operations"` for content that changes frequently
- For better performance with large collections, consider using data virtualization alongside UI virtualization

### Gestures

To take gestures away from a scroll entirely (a scroll driven only by code, a locked page while an overlay is up) set `RespondsToGestures="False"`. The same property exists on `SkiaDrawer`, `SkiaCarousel`, `SkiaSlider`, `SkiaSwitch`/`SkiaCheckbox`/`SkiaRadioButton` and `SkiaSpinner`, always meaning "the user cannot move it, code still can".

If scroll gesture handling conflicts with other gesture recognizers:
- Adjust `ScrollVelocityThreshold` to control sensitivity
- For nested scrolling scenarios, ensure proper gesture propagation
- Set `IgnoreWrongDirection="True"` on a scroll that should ignore gestures across its axis
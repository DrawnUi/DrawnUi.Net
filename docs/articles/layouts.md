---
description: "Layouts in DrawnUI: SkiaLayout types for stacks, rows, grids and wrap, plus specialized layouts, for fast and flexible drawn UI."
---

# Layouts in DrawnUI

DrawnUI provides powerful layout controls based on the `SkiaLayout` class for organizing and positioning UI elements efficiently. The core `SkiaLayout` supports various layout types through its `Type` property, and there are specialized derived classes for convenience.

DrawnUI layouts use familiar layout properties similar to WPF and MAUI, such as `HorizontalOptions`, `VerticalOptions`, `WidthRequest`, `HeightRequest`, and `Margin` for positioning and sizing controls within layouts.

Layouts can auto-size to content or take explicit size according to properties.

## Layout Aliases

For convenience, DrawnUI provides alias classes that inherit from `SkiaLayout` with pre-configured `Type` values, contrary to base controls they usually come with `HorizontalOptions="Fill"`:

- `SkiaStack`: Alias for `SkiaLayout` with `Type="Column"` (vertical stack)
- `SkiaRow`: Alias for `SkiaLayout` with `Type="Row"` (horizontal stack)  
- `SkiaWrap`: Alias for `SkiaLayout` with `Type="Wrap"` (responsive wrapping)
- `SkiaMasonry`: Alias for `SkiaLayout` with `Type="Masonry"` and `Split="2"` (columns without gaps)
- `SkiaLayer`: Alias for `SkiaLayout` with `Type="Absolute"` (absolute positioning)
- `SkiaGrid`: Alias for `SkiaLayout` with `Type="Grid"` (grid layout)

## Layout Types

### Absolute Layout
This is the default type for `SkiaLayout`. Children are positionned inside like they would inside a single column/row grid: one over anouther inside available size.   
It's sometime better for performance to use this type instead of a grid, for example if you have a 2 columns scenario "icon of known size + text" you can use a simple (absolute) layout, put an icon inside, and put a `SkiaLabel` with the left margin of the icon size+spacing, avoiding redundant calculations.

**Usage:**
```xml
<draw:SkiaLayout HorizontalOptions="Fill" HeightRequest="50">
    <draw:SkiaLabel Text="Top Left" />
    <draw:SkiaLabel Text="Center Bottom" HorizontalOptions="Center" VerticalOptions="End"/>
</draw:SkiaLayout>
```

**Convenience Class:** `SkiaLayer` (inherits from `SkiaLayout`, described as "Absolute layout like MAUI Grid with just one column and row")

### Column Layout
Vertical stack layout that arranges children from top to bottom. When using `ItemsSource` supports `Split` property for an explicit number of columns.

**Usage:**
```xml
<draw:SkiaLayout Type="Column" Spacing="10" Padding="20">
    <draw:SkiaLabel Text="Item 1" />
    <draw:SkiaLabel Text="Item 2" />
    <draw:SkiaLabel Text="Item 3" />
</draw:SkiaLayout>
```

**Convenience Class:** `SkiaStack` (inherits from `SkiaLayout` with `Type="Column"` and horizontal fill by default)

**Additional Properties:**
- `Split`: Number of columns to split items into (for data-bound content). Items are arranged left to right, top to bottom.
- `DynamicColumns`: For `SkiaStack` with `ItemsSource`, allows dynamic column count to avoid empty cells. When enabled, the last row can have fewer columns that expand to fill available width.

### Row Layout
Horizontal stack layout that arranges children from left to right.

**Usage:**
```xml
<draw:SkiaLayout Type="Row" Spacing="15" Padding="10">
    <draw:SkiaButton Text="Button 1" />
    <draw:SkiaButton Text="Button 2" />
</draw:SkiaLayout>
```

**Convenience Class:** `SkiaRow` (inherits from `SkiaLayout` with `Type="Row"`)

### Wrap Layout
Responsive layout that wraps children to new lines when they exceed available width. Useful for a wrap and forget scenario to to take all available space. Supports `Split` property for an explicit number of columns.

**Usage:**
```xml
<draw:SkiaLayout Type="Wrap" Spacing="10" Padding="20">
    <!-- Children will wrap to next line when needed -->
</draw:SkiaLayout>
```

**Convenience Class:** `SkiaWrap` (inherits from `SkiaLayout` with `Type="Wrap"` and horizontal fill by default)

**Additional Properties:**
- `Split`: Number of columns to split items into (for data-bound content). Items are arranged left to right, top to bottom.

### Masonry Layout
Columns of equal width, like a Pinterest feed: every item goes to the bottom of the shortest column, so items of different heights leave no empty space under the shorter ones. A `Wrap` with `Split` places items in rows instead, and each row is as tall as its tallest item.

`Split` sets the number of columns, `Spacing` the gap between columns and between items. Item order runs across the columns as far as the heights allow: the first item is at the top left. Works with children and with `ItemsSource` + `ItemTemplate` (recycled cells, `LoadMore`, `ScrollToIndex` inside a `SkiaScroll`). Every item is measured, whatever `MeasureItemsStrategy` says, because each column's height depends on all the items above. Vertical only: give the layout a width, and place it in a vertical `SkiaScroll` for long feeds.

With `ItemsSource`, items added at the end (a `LoadMore` page) are the only ones measured, and an item that changes size (an image arrives, a text grows) is measured alone before the items are placed again. A masonry always lays out the whole `ItemsSource` (it never works on a slice of it as a long `Column` does), so the first layout and any other change, such as an insert in the middle, cost time in proportion to the number of items.

**Columns that follow the width:** with `Split = 0`, `MinimumColumnWidth` (points) sets the narrowest a column may be. The masonry fits as many columns as the width allows at that width, with `Spacing` between them, and counts them again on every resize: one column on a phone, more on a desktop. Cells that `Fill` their column need no minimum width of their own. Column widths are whole pixels that always fit the layout. With less room than one column needs, the one column takes the width it has; `MinimumColumnWidth = 0` (the default) gives one column.

```csharp
new SkiaMasonry
{
    Split = 0,
    MinimumColumnWidth = 312,
    Spacing = 16,
    Children = { /* cards with HorizontalOptions = LayoutOptions.Fill */ }
}
```

**Usage:**
```xml
<draw:SkiaScroll>
    <draw:SkiaMasonry
        Split="2"
        Spacing="8"
        ItemsSource="{Binding Photos}"
        ItemTemplate="{StaticResource PhotoCard}" />
</draw:SkiaScroll>
```

```csharp
new SkiaScroll
{
    Content = new SkiaMasonry
    {
        Split = 3,
        Spacing = 8,
        ItemsSource = Photos,
        ItemTemplate = new DataTemplate(() => new PhotoCard()),
    }
}
```

**Convenience Class:** `SkiaMasonry` (inherits from `SkiaLayout` with `Type="Masonry"`, `Split="2"` and horizontal fill by default)

### Grid Layout
Two-dimensional grid layout with rows and columns. When using `ItemsSource` supports `Split` property for an explicit number of columns.

**Usage:**
```xml
<draw:SkiaLayout Type="Grid">
    <!-- Define grid structure -->
    <draw:SkiaLayout.ColumnDefinitions>
        <ColumnDefinition Width="*" />
        <ColumnDefinition Width="2*" />
    </draw:SkiaLayout.ColumnDefinitions>
    <draw:SkiaLayout.RowDefinitions>
        <RowDefinition Height="Auto" />
        <RowDefinition Height="*" />
    </draw:SkiaLayout.RowDefinitions>
    
    <!-- Position children in grid -->
    <draw:SkiaLabel Text="Cell 1" Grid.Column="0" Grid.Row="0" />
    <draw:SkiaLabel Text="Cell 2" Grid.Column="1" Grid.Row="0" />
</draw:SkiaLayout>
```

**Convenience Class:** `GridLayout` (helper class for `SkiaLayout` with `Type="Grid"`) or `SkiaGrid` (MAUI Grid alternative)

**Data-Bound Grid with Split:**
When using `ItemsSource`, the `Split` property creates a grid automatically:
- `Split`: Number of columns to create
- `Invert`: Controls fill direction
  - `Invert="false"` (default): Items fill left to right, top to bottom (A B, C D)
  - `Invert="true"`: Items fill top to bottom, left to right (A C, B D)

## Positioning Children Inside Containers

DrawnUI positions like WPF: you never set a free X/Y — the layout system computes the position and stamps the control's arranged rectangle (`DrawingRect`). There are four ways to position a child. Prefer them in this order:

### 1. Let the layout own it (default)

Column/Row/Wrap/Grid parents position their children — you set nothing. Tune the result with the container's `Spacing`/`Padding` and each child's alignment (`HorizontalOptions`/`VerticalOptions`) and size requests.

### 2. Margin + alignment (the WPF-style workhorse)

Works in any container, including Absolute. `Margin` combined with alignment gives precise edge-relative placement, still arranged by the layout system, so `DrawingRect` and hit-testing stay truthful:

```csharp
// place after a logical 50pt column
new SkiaLabel("text") { Margin = new Thickness(50, 0, 0, 0) }

// exactly 100pt above the container's bottom edge
new SkiaShape { VerticalOptions = LayoutOptions.End, Margin = new Thickness(0, 0, 0, 100) }
```

This often replaces a whole grid — see the icon + label example in the Absolute Layout section above.

### 3. Left / Top (cached controls)

For a control with `UseCache != None`, `Left` and `Top` offset the cached output directly — no matrix transform involved, faster than translation, and friendly to background-thread updates. Mind the default cache types: labels and shapes default to `Operations`, `SkiaLottie`/`SkiaGif` to `ImageDoubleBuffered`, most other controls to `None`.

### 4. TranslationX / TranslationY (last resort)

Render transforms with a save/restore around every draw — the most expensive option. Use them only when nothing else fits: live gesture dragging, transform animations. Note that transforms move the rendering only: a translated container does not shift its children's layout rectangles, so gesture/hit-test math over translated subtrees must account for that.

## Key Properties

All layouts inherit from `SkiaLayout` and support these common properties:

- `Spacing`: Space between child elements
- `Padding`: Internal padding around the layout
- `HorizontalOptions`/`VerticalOptions`: Layout alignment options
- `UseCache`: Performance caching strategy (`Operations`, `Image`, `ImageComposite`)
- `BackgroundColor`: Layout background
- `LockChildrenGestures`: Which gestures reach child controls
- `Split`: Number of columns for multi-column layouts (Column, Wrap, Masonry, and Grid with ItemsSource)

For rounded corners, wrap the layout in a `SkiaShape` (`SkiaFrame`) — layouts themselves have no corner radius.

## Data Binding and Templating

All DrawnUI layout controls support two ways of defining content:

### Static Children
Add child controls directly in XAML or code:
```xml
<draw:SkiaStack Spacing="10">
    <draw:SkiaLabel Text="Item 1" />
    <draw:SkiaLabel Text="Item 2" />
</draw:SkiaStack>
```

### Data-Bound Content
Use `ItemsSource` with `ItemTemplate` for dynamic content. In code-behind, a lambda template `ItemTemplate = new DataTemplate(() => new MyCell())` runs a compiled delegate and is the fastest cell-creation path. The layout will automatically create subviews for each item in the data source:

```xml
<draw:SkiaStack ItemsSource="{Binding MyItems}" Spacing="10">
    <draw:SkiaStack.ItemTemplate>
        <DataTemplate>
            <draw:SkiaLabel Text="{Binding Name}" />
        </DataTemplate>
    </draw:SkiaStack.ItemTemplate>
</draw:SkiaStack>
```

**Multi-Column Layouts with Split:**
For Column, Wrap, and Grid layouts with `ItemsSource`, use the `Split` property to create multiple columns:

```xml
<draw:SkiaLayout Type="Column" ItemsSource="{Binding MyItems}" Split="2" Spacing="10">
    <draw:SkiaLayout.ItemTemplate>
        <DataTemplate>
            <draw:SkiaLabel Text="{Binding Name}" />
        </DataTemplate>
    </draw:SkiaLayout.ItemTemplate>
</draw:SkiaLayout>
```

For Grid layouts with `ItemsSource` and `Split`, use `Invert` to control fill direction:
- `Invert="false"` (default): Left to right, top to bottom
- `Invert="true"`: Top to bottom, left to right

**Key Properties:**
- `ItemsSource`: The data collection to bind to
- `ItemTemplate`: DataTemplate defining how each item should be rendered
- `RecyclingTemplate`: Controls view recycling behavior
- `MeasureItemsStrategy`: How items get measured: `MeasureAll` (default) for items of any size, `MeasureFirst` when every item has the same size, `MeasureVisible` for thousands of uneven rows
- `Split`: Number of columns for multi-column data-bound layouts
- `Invert`: Controls fill direction for Grid layouts with ItemsSource

**RecyclingTemplate Behavior:**
- `RecyclingTemplate="Enabled"` (default): Reuses views for performance with large lists
- `RecyclingTemplate="Disabled"`: Creates a new view for each item, equivalent to .NET MAUI's `BindableLayout`

## Grid-Specific Properties

For grid layouts (`Type="Grid"`):

- `ColumnDefinitions`: Define column widths
- `RowDefinitions`: Define row heights
- `ColumnSpacing`: Space between columns
- `RowSpacing`: Space between rows
- `Split`: Number of columns for auto-generated grids (when using `ItemsSource`)
- `Invert`: Controls fill direction for auto-generated grids (`false` = left-to-right, `true` = top-to-bottom)

Child positioning in grids:
- `Grid.Column`: Column index (0-based)
- `Grid.Row`: Row index (0-based)
- `Grid.ColumnSpan`: Number of columns to span
- `Grid.RowSpan`: Number of rows to span

### Decorated Layouts

Specialized layout classes that add visual separators:

- `SkiaDecoratedGrid`: Extends `SkiaGrid` with separator lines between columns and rows
- `SkiaDecoratedColumn`: Extends `SkiaStack` with separator lines between rows, and between columns where a row has several (`Split`)

**Customization Properties:**
Decorators can be customized through gradient properties:
- `HorizontalLine`: SkiaGradient for horizontal separator lines
- `VerticalLine`: SkiaGradient for vertical separator lines

## Performance Considerations

- Use appropriate `UseCache` values based on content complexity
- If you cache the whole layout cells would be created just once, can be used for small-medium layouts inside scroll. 
- When using `ItemsSource` control whether you need to recycle cells or use `RecyclingTemplate="Disabled"`.

## Safe Insets

If you do nothing special MAUI should handle this by itsself. On iOS the root view must be a MAUI view to respect insets, for example a `Grid`, and you can inlcude your `Canvas` inside.  
You can explicitely enable/disable safe insets for a MAUI app by setting a startup option:
```csharp
// MauiProgram.cs
builder.UseDrawnUi(new() { MobileIsFullscreen = true });
```

## See Also

- [First App Tutorial](first-app.md) - Basic layout examples
- [Fluent Extensions](fluent-extensions.md) - Code-based layout creation
- `DrawnUi.Draw.SkiaLayout` - Complete SkiaLayout API
- `DrawnUi.Draw.LayoutType` - LayoutType enum values
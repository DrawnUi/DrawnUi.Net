---
description: "How DrawnUI draws a frame: from measure and arrange to painting and caching on a Skia canvas, step by step."
---

# Understanding the Drawing Pipeline

DrawnUI's drawing pipeline transforms your logical UI controls into pixel-perfect drawings on a Skia canvas. 
This article explains how the pipeline works, from initial layout calculations to final rendering.  
DrawnUI is rather a rendering engine, not a UI-framework, and is not designed for an "unaware" usage.  
In order to use it effectively, one needs to understand how it works in order to achieve the best performance and results.  
At the same time it's possible to create abstractional wrappers around performance-oriented controls, to automatically set caching types, layout options etc. that could be used without deep understanding of internals. 

## Overview

The DrawnUI drawing pipeline consists of several key stages:

1. **Executing pre-draw actions** - including gestures processing, animations, etc.
2. **Measuring and arranging** - measure and arrange self and children if layout was invalidated
3. **Drawing and caching**   - painting and caching for future fast re-draws of recorded SKPicture or rasterized SKImage
4. **Executing post-draw actions** - like post-animations for overlays, etc.

## Pipeline Flow

### 1. Executing Pre-Draw Actions

Before any drawing occurs, DrawnUI executes several pre-draw actions including gestures processing, animations, etc.

#### Invalidation Triggers

The pipeline begins when a control needs to be redrawn. This can happen due to:

- Some controls property changed (color, size, text, etc.)
- Layout changes (adding/removing children)
- Animation updates
- User interactions
- Canvas received a "redraw" request from the engine (app went foreground, graphics context changed etc).
- The top framework decided to re-draw our Canvas

```csharp
// Most commonly used invalidation methods
control.Update();            // Mark for redraw (Update), invalidates cache
control.Repaint();           // Mark parent for redraw (Update), to repaint without destroying cache, at new positions, transformed etc
control.Invalidate();        // Invalidate and (maybe, depending on this control  logic) update
control.InvalidateMeasureInternal(); // Just recalculate size and layout and update (InvalidateMeasure() is protected)
control.Parent?.Invalidate() // When the above doesn't work if parent refuses to invalidate due to its internal logic
```

#### Pre-Draw Operations

**Gesture Processing:**
- Process pending touch events and gestures
- Update gesture states and animations
- Handle user input through the control hierarchy

**Animation Updates:**
- Execute frame-based animations
- Update animated properties
- Calculate interpolated values for smooth transitions

**Layout Validation:**
- Check if measure/arrange is needed
- Process layout invalidations
- Prepare for drawing operations

### 2. Measuring and Arranging

This stage handles the layout system - measure and arrange self and children if layout was invalidated.

#### Measure Stage

Controls calculate their desired size based on available space and content requirements.

```csharp
public ScaledSize Measure(float widthConstraint, float heightConstraint, float scale)
{
    // Returns the previous result when nothing changed, otherwise:
    return OnMeasuring(widthConstraint, heightConstraint, scale);
}

public virtual ScaledSize OnMeasuring(float widthConstraint, float heightConstraint, float scale)
{
    // Create measure request with constraints
    var request = CreateMeasureRequest(widthConstraint, heightConstraint, scale);

    // Measure content and return desired size (SkiaLayout calls MeasureLayout(request, false))
    return MeasureInternal(request);
}
```

**Measure Process:**
1. **Constraints Calculation** - Determine available space considering margins and padding
2. **Content Measurement** - Measure child controls based on layout type
3. **Size Request** - Calculate final desired size

**Layout Types:**
- `Absolute` - Children layered, each placed by its own options, margins and translation
- `Column/Row` - Stack children vertically or horizontally
- `Grid` - Arrange children in rows and columns
- `Wrap` - Flow children with wrapping

#### Arrange Stage

The arrange stage positions controls within their allocated space and calculates final drawing rectangles.

```csharp
public virtual void Arrange(SKRect destination, float widthRequest, float heightRequest, float scale)
{
    // Pre-arrange validation
    if (!PreArrange(destination, widthRequest, heightRequest, scale))
    {
        DrawingRect = SKRect.Empty;
        return;
    }

    // Measured size, or -1 on a Fill axis without a size request
    var width = (HorizontalOptions.Alignment == LayoutAlignment.Fill && WidthRequest < 0)
        ? -1
        : MeasuredSize.Units.Width;
    var height = (VerticalOptions.Alignment == LayoutAlignment.Fill && HeightRequest < 0)
        ? -1
        : MeasuredSize.Units.Height;

    // Calculate final layout (CalculateLayout) and set DrawingRect
    PostArrange(destination, width, height, scale);
}
```

**Arrange Process:**
1. **Pre-Arrange** - Validate and prepare for layout
2. **Layout Calculation** - `PostArrange` calls `CalculateLayout` to determine final position and size
3. **Drawing Rectangle** - Set the area where control will be drawn
4. **Post-Arrange** - Cache layout information and handle changes

### 3. Drawing and Caching

This is the core rendering stage - painting and caching for future fast re-draws of recorded SKPicture or rasterized SKImage.

#### Paint Stage

The paint stage renders the actual visual content to the Skia canvas.

```csharp
protected virtual void Paint(DrawingContext ctx)
{
    // Execute custom paint operations (WhenPaint callbacks)
    ExecuteOnPaintCallbacks(ctx);

    // Paint background
    PaintTintBackground(ctx.Context.Canvas, ctx.Destination);
}
```

**Drawing Context:**
- `SkiaDrawingContext Context` - Holds the `SKCanvas Canvas` to draw on
- `SKRect Destination` - Where to draw in pixels
- `float Scale` - Pixel density scaling factor
- `object Parameters` - Optional custom parameters

#### Caching System

DrawnUI uses sophisticated caching to optimize rendering performance through render objects. This is crucial for achieving smooth 60fps animations and responsive UI.

##### Cache Types

```csharp
public enum SkiaCacheType
{
    None,                    // No caching, direct drawing every frame
    Auto,                    // Library chooses, currently the same as Image
    Operations,              // Cache drawing operations as SKPicture  
    OperationsFull,          // Cache operations ignoring clipping bounds
    Image,                   // Cache as rasterized SKBitmap  
    ImageDoubleBuffered,     // Background thread rendering of cache of same size, while showing previous cache
    ImageComposite,          // Advanced bitmap caching with composition
    ImageCompositeGPU,       // ImageComposite on the canvas GPU context
    GPU                      // Hardware-accelerated GPU memory caching
}
```

**Choosing the Right Cache Type:**
- **None** - Do not cache scrolls, drawers etc, native views and their containers.
- **Operations** - For anything, but maybe best for static vector content like text, icons, SVG. A picture holds no image, so a control with a shader effect reading `iImage1` gets no texture of itself here; children cached as `GPU` or `ImageCompositeGPU` nest under it without trouble.
- **Image** - Rasterize anything once and then just draw the bitmap on every frame.
- **ImageDoubleBuffered** - Perfect for recycled cells of same size
- **GPU** - Use GPU memory for storing overlays, avoid large sizes. Fine under a shader effect: it snapshots its surface like `Image` does.

##### Render Object Pipeline

```csharp
public virtual bool DrawUsingRenderObject(DrawingContext context,
    float widthRequest, float heightRequest)
{
    // 1. Arrange the control
    Arrange(context.Destination, widthRequest, heightRequest, context.Scale);

    if (UsingCacheType != SkiaCacheType.None)
    {
        // 2. Draw the cached render object if it is still valid (CheckCachedObjectValid),
        // 3. otherwise record a new one with PaintWithEffects and draw it.
        //    ImageDoubleBuffered records in background and draws the previous cache meanwhile.
        TryUseExistingRenderingObjectOrCreateNewAndPaint(context, DrawingRect);
    }
    else
    {
        // No cache: paint directly
        DrawDirectInternal(context, DrawingRect);
    }

    FinalizeDrawingWithRenderObject(context);

    return true;
}
```

##### Cache Sharing

When many instances of the same control type appear on one Canvas (e.g. divider lines, repeated icons) each would normally allocate its own `CachedObject`. `CacheSharing` eliminates that — all instances share one object stored in `Canvas.SharedCache`.

**Eligible cache types:** `Operations`, `Image`, `GPU` (`OperationsFull` and composite types are excluded).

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
        CacheSharing = CacheSharingType.Shared; // one CachedObject for all instances
    }
}
```

First instance to render creates the `CachedObject` and stores it in `Superview.SharedCache`. Every subsequent instance of the same type fetches and reuses it without re-rendering.

**Invalidation in shared mode:** per-instance `InvalidateCache()` is bypassed — the shared object is valid for all peers. To force a full re-render for all instances of a type:

```csharp
myCanvas.SharedCache.Free<DividerLine>();       // by generic type
myCanvas.SharedCache.Free(typeof(DividerLine)); // by type reference
myCanvas.SharedCache.Free();                    // clear entire shared cache
```

Individual instance disposal does **not** clear the shared entry — it lives until the Canvas is disposed or you call `SharedCache.Free(...)` explicitly.

> **When to use:** Controls that are visually identical across all instances and change infrequently. Avoid for controls whose appearance differs per instance — they would all render as a clone of the first.

##### Cache Validation

Render objects are invalidated when:
- Control size or position changes
- Visual properties change (colors, effects, transforms)
- Child controls are added, removed, or modified
- Animation state updates require re-rendering
- Hardware context changes (e.g., returning from background)

### 4. Executing Post-Draw Actions

After the main drawing is complete, DrawnUI executes post-draw operations like post-animations for overlays, etc.

**Post-Animations:**
- Overlay effects and animations
- Particle systems and visual effects
- UI feedback animations (ripples, highlights)

**Smart Resource Management:**
- Frame-based disposal through DisposeManager
- Update animation states
- Prepare for next frame

#### DisposeManager

The **DisposeManager** is a resource management system that prevents crashes disposing resources in the middle of the drawing and ensures smooth performance by disposing packs of objects at once at the end of the frame. It is concurrent usage safe

**Why It's Needed:**
In high-performance rendering, resources like SKBitmap, SKPicture, and render objects might still be referenced by background threads, GPU operations, or cached render objects even after they're "logically" no longer needed. Immediate disposal can cause crashes or visual glitches.

**How to use:**
```csharp
//call this
control.DisposeObject(resource);
```

**Practice:**
```csharp
// Updating a cached image
var oldBitmap = this.CachedBitmap;
this.CachedBitmap = newBitmap;

// Don't dispose immediately - let DisposeManager handle it
DisposeObject(oldBitmap); // Will be disposed safely after drawing few frames
```
 
**Benefits:**
- **Crash Prevention** - Resources are safely disposed after GPU/background operations complete
- **Performance** - No blocking waits or expensive synchronization
- **Automatic** - Works transparently without developer intervention

## Gesture Processing Integration

Gesture processing is integrated throughout the pipeline, primarily during pre-draw actions. Canvas asynchronously receives gesture events from the native platform and accumulates them to be passed through the control hierarchy at the start of a new frame. Gesture events are processed in the order they were received, to the concerned control's `ISkiaGestureListener.OnSkiaGestureEvent` implementation. This is a technical method that should not be used directly - it calls `SkiaControl.ProcessGestures` method that can be safely overridden.

### Gesture Parameters

#### SkiaGesturesParameters
Contains the core gesture information:

```csharp
public class SkiaGesturesParameters
{
    public TouchActionResult Type { get; set; }        // Down, Up, Tapped, Panning, etc.
    public TouchActionEventArgs Event { get; set; }    // Touch details and coordinates
}
```

**TouchActionResult Types:**
- `Down` - Initial touch contact
- `Up` - Touch release
- `Tapped` - Quick tap gesture
- `Panning` - Drag/swipe movement
- `LongPressing` - Extended press
- `Wheel` - Mouse wheel
- `Pointer` - Pointer movement without a press (hover)
- `ContextMenu` - Context menu request

**TouchActionEventArgs Properties:**
- `Location` - Current touch position
- `StartingLocation` - Initial touch position
- `Id` - Unique touch identifier for multi-touch
- `NumberOfTouches` - Count of simultaneous touches
- `Distance` - Movement delta and velocity information

#### GestureEventProcessingInfo
Manages coordinate transformations and gesture ownership:

```csharp
public struct GestureEventProcessingInfo
{
    public SKPoint MappedLocation { get; set; }        // Touch location with transforms applied
    public SKPoint ChildOffset { get; set; }           // Coordinate offset for child controls
    public SKPoint ChildOffsetDirect { get; set; }     // Direct offset without cached transforms
    public ISkiaGestureListener AlreadyConsumed { get; set; } // Tracks gesture ownership
}
```

### Hit Testing System

Hit testing determines which controls can receive touch input through a multi-stage process:

#### Primary Hit Testing
```csharp
public virtual bool HitIsInside(float x, float y)
{
    var hitbox = HitBoxAuto;  // Gets transformed drawing rectangle
    return hitbox.ContainsInclusive(x, y);
}

public virtual SKRect HitBoxAuto
{
    get
    {
        var moved = ApplyTransforms(DrawingRect);  // Apply all transforms
        return moved;
    }
}
```

#### Transform-Aware Hit Testing
The system accounts for control transformations (rotation, scale, translation):

```csharp
public virtual bool IsGestureForChild(SkiaControlWithRect child, SKPoint point)
{
    if (child.Control != null && !child.Control.InputTransparent && child.Control.CanDraw)
    {
        if (child.Control.HasTransform && child.Control.RenderTransformMatrix.TryInvert(out SKMatrix inverse))
        {
            // Map the point into the child's local space
            var localPoint = inverse.MapPoint(point);
            return child.HitRect.ContainsInclusive(localPoint.X, localPoint.Y);
        }

        var transformed = child.Control.ApplyTransforms(child.HitRect);
        return transformed.ContainsInclusive(point.X, point.Y);
    }
    return false;
}
```

#### Coordinate Transformation
Touch coordinates are transformed through the control hierarchy:

```csharp
public SKPoint TransformPointToLocalSpace(SKPoint pointInParentSpace)
{
    // Apply inverse transformation to get point in local space
    if (RenderTransformMatrix != SKMatrix.Identity &&
        RenderTransformMatrix.TryInvert(out SKMatrix inverse))
    {
        return inverse.MapPoint(pointInParentSpace);
    }
    return pointInParentSpace;
}
```

### Gesture Processing Flow

#### Canvas-Level Processing
The Canvas manages the main gesture processing loop:

```csharp
protected virtual void ProcessGestures(SkiaGesturesParameters args)
{
    // Create initial processing info with touch location
    var adjust = new GestureEventProcessingInfo(
        args.Event.Location.ToSKPoint(),
        SKPoint.Empty,
        SKPoint.Empty,
        null);

    // First pass: Process controls that already had input
    foreach (var hadInput in HadInput.Values)
    {
        var consumed = hadInput.OnSkiaGestureEvent(args, adjust);
        if (consumed != null) break;
    }

    // Second pass: Hit test all gesture listeners
    foreach (var listener in GestureListeners.GetListeners())
    {
        if (listener.HitIsInside(args.Event.StartingLocation.X, args.Event.StartingLocation.Y))
        {
            var consumed = listener.OnSkiaGestureEvent(args, adjust);
            if (consumed != null) break;
        }
    }
}
```

#### Control-Level Processing
Individual controls process gestures with coordinate transformation. `OnSkiaGestureEvent` calls `ProcessGestures`, and the base `ProcessGestures` starts by applying the inverse transform:

```csharp
public ISkiaGestureListener OnSkiaGestureEvent(SkiaGesturesParameters args,
    GestureEventProcessingInfo apply)
{
    // Process the gesture
    var result = ProcessGestures(args, apply);
    return result; // Return consumer or null
}

public virtual ISkiaGestureListener ProcessGestures(SkiaGesturesParameters args,
    GestureEventProcessingInfo apply)
{
    // Apply inverse transforms if control has transformations
    if (HasTransform && RenderTransformMatrix.TryInvert(out SKMatrix inverse))
    {
        apply = new GestureEventProcessingInfo(
            inverse.MapPoint(apply.MappedLocation),
            apply.ChildOffset,
            apply.ChildOffsetDirect,
            apply.AlreadyConsumed
        );
    }

    // ... pass the gesture to children and handle it
}
```

#### Practical Usage Example
```csharp
public override ISkiaGestureListener ProcessGestures(SkiaGesturesParameters args,
    GestureEventProcessingInfo apply)
{
    // Get local coordinates
    var point = TranslateInputOffsetToPixels(args.Event.Location, apply.ChildOffset);

    switch (args.Type)
    {
        case TouchActionResult.Down:
            IsPressed = true;
            return this; // Consume the gesture

        case TouchActionResult.Up:
            if (IsPressed)
            {
                IsPressed = false;
                OnClicked();
                return this;
            }
            break;
    }

    return null; // Don't consume, pass to other controls
}
```

### Key Concepts

**Gesture Consumption:**
- Return `this` to consume the gesture and prevent it from reaching other controls
- Return `null` to allow the gesture to continue through the hierarchy
- `BlockGesturesBelow` property can block all gestures from reaching lower controls

**Coordinate Spaces:**
- **Canvas Space** - Root coordinate system
- **Parent Space** - Coordinates relative to immediate parent
- **Local Space** - Coordinates relative to the control itself
- **Transformed Space** - Coordinates accounting for all applied transforms

**Multi-Touch Support:**
- Each touch has a unique `Id` for tracking
- `NumberOfTouches` indicates simultaneous touches
- Controls can handle complex multi-finger gestures

## Performance Optimizations

Understanding these optimizations is crucial for building high-performance DrawnUI applications.

### 1. Smart Caching Strategy

**Choose Cache Types Wisely:**
- **Static Content** - Use `Operations` for text, icons, simple shapes
- **Complex Graphics** - Use `Image` for content with effects, shadows, gradients
- **Animated Content** - Use `ImageDoubleBuffered` for smooth 60fps animations
- **High-Performance** - Use `GPU` caching when hardware acceleration is available

**Cache Invalidation Best Practices:**
- Batch property changes to minimize cache invalidations
- Use `Repaint()` instead of `Update()` when only position/transform changes
- Avoid frequent size changes that invalidate image caches

### 2. Layout System Optimization

**Efficient Invalidation:**
- **Layout Dirty Tracking** - Only re-layout when absolutely necessary
- **Measure Caching** - Reuse previous measurements when constraints haven't changed
- **Viewport Limiting** - Only process and measure visible content
- **Hierarchical Updates** - Invalidate only affected branches of the control tree

**Layout Performance Tips:**
- Prefer `Absolute` layout for static positioning
- Use `Column/Row` for simple stacking scenarios
- Reserve `Grid` for complex layouts that truly need it
- Minimize deep nesting of layout containers

### 3. Drawing Pipeline Optimizations

**Rendering Efficiency:**
- **Clipping Optimization** - Skip drawing operations outside visible bounds
- **Transform Caching** - Reuse transformation matrices across frames
- **Effect Batching** - Group similar drawing operations to reduce state changes
- **Background Rendering** - Use double-buffered caching for complex animations

### 4. App in the background

While the app is hidden, DrawnUI asks for no frames and pauses its orientation sensor, so a backgrounded app uses about as much CPU as plain SkiaSharp (0.25-0.45% of one core on a mid-range Android phone). Both start again when the app comes back.

- `Super.OnFrame` ticks once per screen refresh while the app shows, also on a still screen, and pauses while the app is hidden. On Android the app counts as hidden when none of its activities is visible.
- `Super.DeviceOrientation` updates again after the app returns.
- Code that must run in the background uses its own timer.

## Common Patterns

### Custom Control Drawing

```csharp
public class MyCustomControl : SkiaControl
{
    protected override void Paint(DrawingContext ctx)
    {
        base.Paint(ctx); // Paint background
        
        var canvas = ctx.Context.Canvas;
        var rect = ctx.Destination;
        
        // Custom drawing code here
        using var paint = new SKPaint
        {
            Color = SKColors.Blue,
            IsAntialias = true
        };
        
        canvas.DrawCircle(rect.MidX, rect.MidY, 
            Math.Min(rect.Width, rect.Height) / 2, paint);
    }
}
```

### Layout Container

There is no separate arrange pass for children: each child is arranged when it is drawn, inside the layout rect, and is placed by its own options, margins and translation. A custom `Absolute` layout positions its children before measuring them:

```csharp
public class MyLayout : SkiaLayout
{
    public override ScaledSize MeasureAbsolute(SKRect rectForChildrenPixels, float scale)
    {
        // Position each child, in points
        foreach (var child in Views)
        {
            var offset = CalculateChildOffset(child);
            child.TranslationX = offset.X;
            child.TranslationY = offset.Y;
        }

        // Measure all children and return the total size needed
        return base.MeasureAbsolute(rectForChildrenPixels, scale);
    }
}
```

See [Creating a Custom Layout Type](advanced/layout-system.md#creating-a-custom-layout-type) for a full example.

## Debugging the Pipeline

### Performance Monitoring

```csharp
// Monitor frame rates
var fps = canvasView.FPS;             // average FPS
var frameTime = canvasView.FrameTime; // when the current frame started rendering, in nanoseconds
```

### Visual Debugging

```csharp
// Show FPS on screen: add this label to your canvas content
new SkiaLabelFps()
{
    HorizontalOptions = LayoutOptions.End,
    VerticalOptions = LayoutOptions.End
};

// Log the control tree with sizes
control.PrintDebug();

// SkiaLayout: visible and drawn items, plus cell pool info when templated
var info = layout.DebugString;
```

## Best Practices for Performance

1. **Master Cache Types** - Choose the right `SkiaCacheType` based on content characteristics
2. **Understand Invalidation** - Use the most appropriate invalidation method for each scenario
3. **Optimize Paint Methods** - Keep custom `Paint()` implementations lightweight and efficient
4. **Profile Continuously** - Use built-in performance monitoring to identify bottlenecks
5. **Design for Caching** - Structure your UI to take advantage of render object caching
6. **Handle Gestures Smartly** - Return appropriate consumers to optimize hit-testing performance
7. **Batch Updates** - Group property changes to minimize pipeline overhead

## Debugging and Profiling

```csharp
// Monitor frame rates and timing
var fps = canvasView.FPS;
var frameTime = canvasView.FrameTime;

// Debugging output
control.PrintDebug();      // control tree with sizes
var info = layout.DebugString; // SkiaLayout items and cells info
```

## Conclusion

DrawnUI is a rendering engine that requires understanding its pipeline to achieve optimal results. Unlike traditional UI frameworks that hide rendering complexity, DrawnUI exposes these details to give you control over performance and visual quality.

**Key Takeaways:**

- **Pipeline Awareness** - Understanding the 4-stage pipeline helps you make informed decisions
- **Caching Strategy** - Proper cache type selection is crucial for performance
- **Invalidation Control** - Knowing when and how to invalidate prevents unnecessary work
- **Performance-First Design** - Design your UI architecture with the pipeline in mind

Understanding DrawnUI's internals enables applications that can achieve smooth 60fps animations, pixel-perfect custom controls, and responsive user experiences across all platforms.

Work with the pipeline design to create applications with smooth performance and visual quality.

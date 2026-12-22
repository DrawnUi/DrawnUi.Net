---
description: "Build game UIs and 2D games in .NET with DrawnUI: game loop, sprites, real-time animation and input on a Skia canvas, from arcade games to dashboards."
---

# Building Game UIs and Interactive Games with DrawnUI

DrawnUi is not just for business apps — with direct SkiaSharp rendering, real-time animation, and flexible input handling, you can create everything from simple arcade games to rich, animated dashboards.

Check out [Breakout (Bricks Breaker) source code](https://github.com/DrawnUi/DrawnUi.Net.Breakout)

Play [Parallax](https://drawnui.net/sandbox/parallax-gameloop) in your browser: a side-scroller where the pillars in front turn see-through around the heroine and a sparkle trail follows her as she runs and jumps, two shader effects at 60 fps.

## Why Use DrawnUi for 2D-Games?

- **True cross-platform**  
   No more Windows-only, your game will look and run the same way on Apple and Android devices along with Windows and Mac desktops, with sound and all the goodies .NET MAUI provides for those platforms. 
- **High-performance canvas rendering**   
   On most platforms DrawnUi uses its own hardware-accelerated views handlers to ensure smooth display-synched multi-buffered rendering. They also provide an experimental "retained feature" (Canvas property `RenderingMode=RenderingModeType.AcceleratedRetained`) that on every frame returns to you the previous frame result for you to draw on top, instead of an empty surface. This can be useful for old-shool game engines that save/restore background for moving sprites, and other similar scenarios, for drawing only changed areas and obtain max performance.
- **Frame-based animation controls**  
   You can use built-in frame-based contols like SkiaSprite, SkiaLottie, SkiaGif (create your own) to easily use your existing art.
- **Drawing primitives**  
   You can use SkiaShape, SkiaLabel, SkiaImage, and other controls to build your game UI in a fast and declarative way.
- **Flexible input**  
   Canvas supports all multi-touch gestures, desktop mouse and keyboard. Controllers are on the roadmap.
- **Custom drawing**  
   You can override `Paint` inside any control and use all the power of SkiaSharp to draw directly on the canvas.
- **Easy integration**  
    with other .NET MAUI native controls and layouts to use-platform-specific features.

## Try in browser

<div data-drawfiddle="z0BSodtF" data-lang="csharp" data-title="Breakout with power-ups" data-height="560" data-autoplay="false"></div>

<div data-drawfiddle="6w1nZz56" data-lang="rust" data-title="Pong: a game loop, an AI paddle, keyboard and touch" data-height="520"></div>

<script src="https://drawfiddle.com/embed.js" defer></script>

## Game addon per host

The `DrawnGame` base class (game loop with a frame-time interpolator, keyboard state, pause and resume) ships as one addon package per host, all built from the same source, so a game is shared code between them:

| Host | Package | Sample |
| --- | --- | --- |
| .NET MAUI | `DrawnUi.Maui.Game` | [MauiPong](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Maui/Samples/MauiPong) |
| OpenTK | `DrawnUi.OpenTk.Game` | [OpenTkPong](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/OpenTk/Samples/OpenTkPong) |
| Blazor | `DrawnUi.Blazor.Game` | [Pong page](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Blazor/Samples/BlazorSandbox) |
| Pure WebAssembly | `DrawnUi.Web.Game` | [PongWeb](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Wasm/Samples/PongWeb) |
| WPF | `DrawnUi.Wpf.Game` | [WpfPong](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Wpf/Samples/WpfPong) |

The Pong samples share one game project, `src/Shared/Samples/Pong.Shared`; each host adds a window, fonts and a `RescalingCanvas` that keeps the game's aspect ratio. A bigger MAUI game with sound and levels: [Breakout](https://github.com/DrawnUi/DrawnUi.Net.Breakout).

## Game Loop and Real-Time Updates

For interactive games, you need a game loop that updates the game state and redraws the UI at regular intervals.

### Example: Simple Game Loop

```csharp
public class GamePage : SkiaLayout
{
    private bool _running;
    private Timer _timer;
    private int _playerX = 100;
    private int _playerY = 100;
    private readonly SKPaint _paint = new() { Color = SKColors.Blue };

    public GamePage()
    {
        // Start the game loop
        _running = true;
        _timer = new Timer(OnTick, null, 0, 16); // ~60 FPS
    }

    private void OnTick(object state)
    {
        if (!_running) return;
        // Update game state
        _playerX += 1;
        // Redraw
        Update();
    }

    protected override void Paint(DrawingContext ctx)
    {
        base.Paint(ctx);
        // Draw player as a circle
        ctx.Context.Canvas.DrawCircle(_playerX, _playerY, 20, _paint);
    }

    public override void OnDisposing()
    {
        _running = false;
        _timer?.Dispose();
        base.OnDisposing();
    }
}
```

## Using SkiaSprite for Animated Characters

SkiaSprite makes it easy to animate sprite sheets:

```xml
<DrawUi:SkiaSprite
    x:Name="PlayerSprite"
    Source="character_run.png"
    Columns="8"
    Rows="1"
    FramesPerSecond="12"
    AutoPlay="True"
    WidthRequest="128"
    HeightRequest="128"
    HorizontalOptions="Center"
    VerticalOptions="Center" />
```

In code-behind, you can control animation state:

```csharp
PlayerSprite.Start(); // Start animation
PlayerSprite.Stop();  // Stop animation
PlayerSprite.CurrentFrame = 0; // Set frame
```

## Handling Input: Tap, Drag, and Gestures

Every DrawnUi control has a `Tapped` event, so interactive game elements need no wrapper:

```xml
<DrawUi:SkiaSprite Tapped="OnPlayerTapped" ... />
```

In code-behind:

```csharp
private void OnPlayerTapped(object sender, ControlTappedEventArgs e)
{
    // Respond to tap (e.g., jump, attack)
}
```

For drag or swipe, use gesture listeners or override touch methods in your control.

## Combining UI and Game Elements

You can mix game elements with standard DrawnUi controls:

```xml
<draw:SkiaLayout Type="Column">
    <draw:SkiaLabel Text="Score: 123" FontSize="24" />
    <draw:SkiaSprite ... />
    <draw:SkiaButton Text="Pause" Tapped="OnPause" />
</draw:SkiaLayout>
```

## Browser Games With Fixed Aspect Ratio

For Blazor game pages, keep the browser host sizing separate from the fitted game canvas.

Use `AspectLockedViewportHost` as the HTML/CSS space provider and `AspectLockedCanvas` as the DrawnUI canvas that fits your logical game resolution into that host.

```razor
<AspectLockedViewportHost
    AspectWidth="940"
    AspectHeight="430"
    BackgroundColor="#060A12"
    EmbeddedMargin="12px auto 0"
    FitVisibleHeight="true">

    <AspectLockedCanvas
        Content="_canvasContent"
        LogicalWidth="940"
        LogicalHeight="430"
        HorizontalOptions="LayoutOptions.Fill"
        VerticalOptions="LayoutOptions.Fill"
        UpdateMode="@UpdateModeType.Constant"
        RenderingMode="@RenderingModeType.Accelerated"
        Gestures="@GesturesMode.Enabled" />

</AspectLockedViewportHost>
```

Important behavior:

- Default host mode is width-driven. If you omit `FitVisibleHeight`, the embedded game area uses page width and derives height from the aspect ratio.
- Set `FitVisibleHeight="true"` when the game should fit the remaining visible browser height below page chrome instead of only following width.
- Keep `AspectWidth` and `AspectHeight` on the host aligned with `LogicalWidth` and `LogicalHeight` on the canvas.
- `AspectLockedCanvas` fits the inner canvas to the host bounds without Skia translate/scale hacks, so pointer and gesture coordinates stay correct.

This pattern is the right default for browser-playable samples such as Pong, Parallax, arcade loops, and other fixed-resolution game scenes.

## Example: Simple Tap Game

```xml
<draw:SkiaLayout>
    <draw:SkiaShape Type="Circle" WidthRequest="100" HeightRequest="100" BackgroundColor="Red" Tapped="OnTap" />
    <draw:SkiaLabel x:Name="ScoreLabel" Text="Score: 0" FontSize="24" />
</draw:SkiaLayout>
```

```csharp
private int _score = 0;
private void OnTap(object sender, ControlTappedEventArgs e)
{
    _score++;
    ScoreLabel.Text = $"Score: {_score}";
}
```

## Tips for Game UI Performance
- Use `UseCache="Operations"` or `UseCache="Image"` for static backgrounds or UI elements
- Minimize redraws: only call `Update()` when needed
- Use SkiaLabelFps to monitor frame rate
- For complex games, manage game state and rendering in a dedicated class

## Integrating Addons (Camera, Maps, Charts)
- Use DrawnUi.Maui.Camera for AR or camera-based games
- Overlay charts or live data with DrawnUi.Maui.LiveCharts
- Add maps or location-based features with DrawnUi.Maui.MapsUi

## Summary
DrawnUi enables you to build interactive, animated, and performant game UIs on any platform. Combine sprites, custom drawing, and flexible input to create unique experiences—whether for games, dashboards, or playful business apps.

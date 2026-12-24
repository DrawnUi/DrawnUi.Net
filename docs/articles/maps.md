---
description: "Maps in DrawnUI for .NET MAUI with the DrawnUi.Maui.MapsUi add-on: OpenStreetMap tiles in one line with your app's User-Agent and a disk cache, tinted tiles, pins."
---

# Maps with OpenStreetMap

`DrawnUi.Maui.MapsUi` draws interactive [Mapsui](https://mapsui.com) maps on DrawnUI canvas for .NET MAUI. `SkiaMapsUi` pans, zooms and flings with DrawnUI gestures, shows pins, and caches like any other control.

```bash
dotnet add package DrawnUi.Maui.MapsUi
```

```xml
<mapsUi:SkiaMapsUi x:Name="MapControl" HorizontalOptions="Fill" VerticalOptions="Fill" UseCache="GPU" />
```

## OpenStreetMap tiles in one line

OpenStreetMap tile servers answer requests that name the app in their User-Agent. Give your app's name, version and site:

```csharp
var map = MapControl.Map;
map.Layers.Clear();
map.Layers.Add(CustomizeDownloadedTiles.CreateOpenStreetMapLayer("MyApp/1.2 (+https://myapp.com)"));
```

`CreateOpenStreetMapLayer(userAgent, cacheFolder = null)` sends that User-Agent, uses single `tile.openstreetmap.org` host and caches tiles on disk (`LocalApplicationData/MapTiles`, or the folder you pass), as [OpenStreetMap tile usage policy](https://operations.osmfoundation.org/policies/tiles/) asks. For heavy traffic use a commercial tile provider.

## Tinted tiles

`CreateOpenStreetMap(userAgent, cacheFolder = null)` returns the tile source itself. Set `RenderBitmap` to draw each tile your way:

```csharp
var source = CustomizeDownloadedTiles.CreateOpenStreetMap("MyApp/1.2 (+https://myapp.com)");
source.RenderBitmap = (draw, canvas) =>
{
    using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(SKColors.Teal.WithAlpha(60), SKBlendMode.SrcATop) };
    draw(tint);
};
map.Layers.Add(new TileLayer(source) { Name = "OpenStreetMap" });
```

Tiles that could not download are skipped, the map keeps drawing the rest.

## On every head: SkiaMap (in development)

`SkiaMap` is a map drawn by DrawnUI itself, for every .NET head: Blazor, pure WebAssembly, MAUI, OpenTK and WPF. It has the same names as the map in DrawnUI for Rust. Give it a tile server, a route and a few pins, and fit the view to the route:

```csharp
var map = new SkiaMap(TileSource.OpenStreetMap("MyApp/1.2 (+https://myapp.com)"))
{
    Layers = [new MapPolyline(route, Color.Parse("#E91E63"), 5)],
    Pins = [new MapPin(44.8206, 20.4489) { Label = "Start" }],
};
map.Fit(route, 40);
```

Drag, wheel, pinch and keys move the map, and `FlyTo` glides to a place. It also draws areas. `TilesColorFilter` gives a dark map while lines and pins keep their colors. `InputTransparent = true` makes a still preview for a list. `TilesLoaded` tells when every visible tile is in, so you can take a picture of the map off screen. The tile server's credit stays on the map, as OpenStreetMap asks.

It is in development and not on NuGet yet. It will come as `DrawnUi.<Head>.Maps`, one package per head. The browser version runs today.

## More

- Own `HttpTileSource`: pass `configureHttpRequestMessage: r => r.Headers.TryAddWithoutValidation("User-Agent", "MyApp/1.2 (+https://myapp.com)")` and `persistentCache: new FileCache(folder, "png")`.
- Sample: `src/Maui/Samples/Sandbox/Views/MainPageMapsUi.xaml` in [DrawnUi.Net](https://github.com/DrawnUi/DrawnUi.Net), with pins, tinted tiles and scale bar.
- Rust apps: [drawnui-maps add-on](https://github.com/DrawnUi/DrawnUi.Rust/tree/main/drawnui-maps).

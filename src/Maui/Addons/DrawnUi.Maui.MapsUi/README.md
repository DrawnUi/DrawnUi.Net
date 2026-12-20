# DrawnUi.Maui.MapsUi

Interactive maps drawn on DrawnUI canvas for .NET MAUI, built on [Mapsui](https://mapsui.com). `SkiaMapsUi` is a DrawnUI control: it pans, zooms and flings with DrawnUI gestures, shows pins, and can be cached and layered like any other control.

## Install

```bash
dotnet add package DrawnUi.Maui.MapsUi
```

## Map in XAML

```xml
<mapsUi:SkiaMapsUi
    x:Name="MapControl"
    HorizontalOptions="Fill"
    VerticalOptions="Fill"
    UseCache="GPU" />
```

## OpenStreetMap tiles

OpenStreetMap tile servers answer only requests whose User-Agent names the app; others get "Access blocked" tiles instead of map. Build tile layer with add-on's helper and pass your app's name, version and site:

```csharp
var map = MapControl.Map;
map.Layers.Clear();
map.Layers.Add(CustomizeDownloadedTiles.CreateOpenStreetMapLayer("MyApp/1.2 (+https://myapp.com)"));
```

`CreateOpenStreetMapLayer(userAgent, cacheFolder = null)`:

- sends that User-Agent with every tile request;
- uses single `tile.openstreetmap.org` host;
- caches tiles on disk in `LocalApplicationData/MapTiles`, or in folder you pass,

as [OpenStreetMap tile usage policy](https://operations.osmfoundation.org/policies/tiles/) asks. For heavy traffic use commercial tile provider.

## Tinted tiles

`CustomizeDownloadedTiles.CreateOpenStreetMap(userAgent, cacheFolder = null)` returns tile source itself. Set its `RenderBitmap` to draw each tile your way (tint, desaturate) and wrap it in `TileLayer`:

```csharp
var source = CustomizeDownloadedTiles.CreateOpenStreetMap("MyApp/1.2 (+https://myapp.com)");
source.RenderBitmap = (draw, canvas) =>
{
    using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(SKColors.Teal.WithAlpha(60), SKBlendMode.SrcATop) };
    draw(tint);
};
map.Layers.Add(new TileLayer(source) { Name = "OpenStreetMap" });
```

Tiles that could not be downloaded are skipped, so map keeps drawing the rest.

## Own tile source

With your own `HttpTileSource`, pass User-Agent and disk cache yourself:

```csharp
configureHttpRequestMessage: r => r.Headers.TryAddWithoutValidation("User-Agent", "MyApp/1.2 (+https://myapp.com)"),
persistentCache: new FileCache(cacheFolder, "png")
```

## Sample

`src/Maui/Samples/Sandbox/Views/MainPageMapsUi.xaml` in [DrawnUi.Net](https://github.com/DrawnUi/DrawnUi.Net): map with pins, tinted tiles and scale bar.

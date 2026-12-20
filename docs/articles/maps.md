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

## More

- Own `HttpTileSource`: pass `configureHttpRequestMessage: r => r.Headers.TryAddWithoutValidation("User-Agent", "MyApp/1.2 (+https://myapp.com)")` and `persistentCache: new FileCache(folder, "png")`.
- Sample: `src/Maui/Samples/Sandbox/Views/MainPageMapsUi.xaml` in [DrawnUi.Net](https://github.com/DrawnUi/DrawnUi.Net), with pins, tinted tiles and scale bar.
- Rust apps: [drawnui-maps add-on](https://github.com/DrawnUi/DrawnUi.Rust/tree/main/drawnui-maps).

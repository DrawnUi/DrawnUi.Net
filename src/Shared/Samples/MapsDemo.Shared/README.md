# Maps demo: Lisbon on foot

One page over the map add-on (`SkiaMap`): a walk through Lisbon with photo pins, a control as a pin, a route, day and night
colors. Runs in the browser (`src/Wasm/Samples/MapsDemoWeb`) and on phones and desktops (`src/Maui/Samples/MapsDemoMaui`) and in a WinUI 3
window (`src/WinUI/Samples/MapsDemoWinUI`).

Tiles come from `tile.openstreetmap.org`, whose [usage policy](https://operations.osmfoundation.org/policies/tiles/) allows a public
demo that people pan and zoom themselves, with the credit visible, the app named in the User-Agent (a site: its Referer header) and
tiles kept in a cache; no offline or bulk loading, no robots panning the map, no guarantee of service, and heavy use can be blocked
without notice: take a paid or own tile server for an app or a busy site.

Photo, route and font licences: `Assets/PHOTOS-LICENSE.txt`, `Assets/DMSerifDisplay-OFL.txt`.

using BruTile;
using BruTile.Cache;
using BruTile.Predefined;
using BruTile.Web;
using Mapsui.Tiling.Layers;
using SkiaSharp;

namespace DrawnUi.MapsUi;

public class CustomizeDownloadedTiles : HttpTileSource
{
    public CustomizeDownloadedTiles(ITileSchema tileSchema,
        string urlFormatter,
        IEnumerable<string> serverNodes = null,
        string apiKey = null, string name = null,
        IPersistentCache<byte[]> persistentCache = null,
        Attribution attribution = default,
        Action<HttpRequestMessage>? configureHttpRequestMessage = null)
        : base(tileSchema, urlFormatter, serverNodes, apiKey, name, persistentCache, attribution, configureHttpRequestMessage)
    {
    }

    public Action<Action<SKPaint>, SKCanvas> RenderBitmap;

    public override async Task<byte[]?> GetTileAsync(HttpClient httpClient, TileInfo tileInfo,
        CancellationToken? cancellationToken = null)
    {
        var data = await base.GetTileAsync(httpClient, tileInfo, cancellationToken);

        if (RenderBitmap != null && data != null)
        {
            using var skData = SKData.CreateCopy(data);
            using var image = SKImage.FromEncodedData(skData);
            using var bitmap = SKBitmap.FromImage(image);

            using var surface = SKSurface.Create(new SKImageInfo(bitmap.Width, bitmap.Height));
            var canvas = surface.Canvas;

            RenderBitmap.Invoke((paint) =>
            {
                canvas.DrawBitmap(bitmap, new SKRect(0, 0, bitmap.Width, bitmap.Height), paint);
            },
                canvas);

            using var modifiedImage = surface.Snapshot();
            using var modifiedData = modifiedImage.Encode();
            data = modifiedData.ToArray();
        }

        return data;
    }

    /// <summary>
    /// OpenStreetMap tiles the way its tile usage policy asks: every request names your app in its User-Agent
    /// (requests without one get "Access blocked" tiles), one tile.openstreetmap.org host, tiles cached on disk.
    /// </summary>
    /// <param name="userAgent">Your app and a contact, e.g. "MyApp/1.2 (+https://myapp.com)". Required.</param>
    /// <param name="cacheFolder">Disk cache folder; null = LocalApplicationData/MapTiles.</param>
    public static CustomizeDownloadedTiles CreateOpenStreetMap(string userAgent, string cacheFolder = null)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
            throw new ArgumentException("OpenStreetMap needs a User-Agent naming your app", nameof(userAgent));

        cacheFolder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MapTiles");

        return new CustomizeDownloadedTiles(new GlobalSphericalMercator(),
            "https://tile.openstreetmap.org/{z}/{x}/{y}.png",
            name: "OpenStreetMap",
            persistentCache: new FileCache(cacheFolder, "png"),
            attribution: new Attribution("© OpenStreetMap contributors", "https://www.openstreetmap.org/copyright"),
            configureHttpRequestMessage: request => request.Headers.TryAddWithoutValidation("User-Agent", userAgent));
    }

    /// <summary>A tile layer over <see cref="CreateOpenStreetMap"/>.</summary>
    public static TileLayer CreateOpenStreetMapLayer(string userAgent, string cacheFolder = null)
        => new(CreateOpenStreetMap(userAgent, cacheFolder)) { Name = "OpenStreetMap" };
}

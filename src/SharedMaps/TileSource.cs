using System;

namespace DrawnUi.Maps;

/// <summary>
/// Where the pictures of a <see cref="SkiaMap"/> come from: any slippy-map server (z/x/y pictures of 256 pixels).
/// </summary>
public class TileSource
{
    internal const string OpenStreetMapHost = "tile.openstreetmap.org";

    /// <summary>
    /// OpenStreetMap's standard tiles, levels 0 to 19. <paramref name="userAgent"/> names your app, such as
    /// "MyApp/1.2 (+https://myapp.com)": the tile usage policy asks for it and refuses requests without it.
    /// The browser always sends its own. For heavy use take your own tile server or a commercial provider.
    /// </summary>
    public static TileSource OpenStreetMap(string userAgent)
    {
        return new TileSource($"https://{OpenStreetMapHost}/{{z}}/{{x}}/{{y}}.png", userAgent,
            "© OpenStreetMap contributors")
        {
            AttributionLink = "https://www.openstreetmap.org/copyright",
        };
    }

    /// <summary>
    /// Any slippy-map server: an address with {z}, {x}, {y}, your app's User-Agent and the credit its terms ask for.
    /// </summary>
    public TileSource(string template, string userAgent, string attribution)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
            throw new ArgumentException("A tile server needs a User-Agent that names your app.", nameof(userAgent));

        Template = template;
        UserAgent = userAgent;
        Attribution = attribution;
    }

    /// <summary>Address with {z}, {x}, {y}.</summary>
    public string Template { get; }

    /// <summary>Sent with every tile request, except in the browser, which sends its own.</summary>
    public string UserAgent { get; }

    /// <summary>The credit in the map's bottom right corner.</summary>
    public string Attribution { get; }

    /// <summary>Opened when the credit is tapped, null = nothing.</summary>
    public string AttributionLink { get; init; }

    public int MinZoom { get; init; }

    public int MaxZoom { get; init; } = 19;

    /// <summary>How long a downloaded tile stays on disk before it is asked for again. The browser follows the server.</summary>
    public TimeSpan MaxAge { get; init; } = TimeSpan.FromDays(7);

    internal Uri GetUri(TileKey tile)
    {
        return new Uri(Template
            .Replace("{z}", tile.Z.ToString())
            .Replace("{x}", tile.X.ToString())
            .Replace("{y}", tile.Y.ToString()));
    }
}

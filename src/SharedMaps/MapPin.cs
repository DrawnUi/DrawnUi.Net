namespace DrawnUi.Maps;

/// <summary>A pin on the map: a dot on a stem with an optional label. Give the map a new list to change its pins.</summary>
public class MapPin(double latitude, double longitude)
{
    public double Latitude { get; } = latitude;

    public double Longitude { get; } = longitude;

    /// <summary>Yours, to find the pin again.</summary>
    public string Id { get; init; }

    public string Label { get; init; }

    public Color Color { get; init; } = Color.Parse("#E53935");

    /// <summary>Pins with a higher index are drawn over the others and tapped first.</summary>
    public int ZIndex { get; init; }

    public bool IsVisible { get; init; } = true;
}

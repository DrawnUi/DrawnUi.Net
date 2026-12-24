using DrawnUi.Draw;

namespace DrawnUi.Maps;

/// <summary>
/// A pin on the map: a dot on a stem, a picture (<see cref="Icon"/>) or any control (<see cref="View"/>). Give the map a
/// new list to change its pins.
/// </summary>
public class MapPin(double latitude, double longitude)
{
    public double Latitude { get; } = latitude;

    public double Longitude { get; } = longitude;

    /// <summary>Yours, to find the pin again.</summary>
    public string Id { get; init; }

    /// <summary>Text beside the dot or the icon.</summary>
    public string Label { get; init; }

    /// <summary>Yours, for what a tap shows. Not drawn.</summary>
    public string Address { get; init; }

    /// <summary>The dot and its stem.</summary>
    public Color Color { get; init; } = Color.Parse("#E53935");

    /// <summary>A picture instead of the dot.</summary>
    public PinIcon Icon { get; init; }

    /// <summary>
    /// A control instead of the dot or the icon, at its own size. It takes its taps and drags first; a tap it leaves
    /// raises <see cref="SkiaMap.PinTapped"/>. The map is its parent while a pin shows it: one control for one pin, and
    /// a pin that moves takes its control along into the new list.
    /// </summary>
    public SkiaControl View { get; init; }

    /// <summary>The point of <see cref="View"/> that sits on the place, 0 to 1 of its width and height.</summary>
    public (double X, double Y) ViewAnchor { get; init; } = (0.5, 1);

    /// <summary>Pins with a higher index are drawn over the others and tapped first.</summary>
    public int ZIndex { get; init; }

    public bool IsVisible { get; init; } = true;
}

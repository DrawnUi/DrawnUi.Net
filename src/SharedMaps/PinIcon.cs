using System;

namespace DrawnUi.Maps;

/// <summary>
/// A picture for pins: <paramref name="source"/> as for SkiaImage (a file of the app, a web address, a resource), its
/// size in points. Pins with the same source share one picture.
/// </summary>
public class PinIcon(string source, double width, double height)
{
    public string Source { get; } = string.IsNullOrWhiteSpace(source)
        ? throw new ArgumentException("A pin's icon needs a source.", nameof(source))
        : source;

    public double Width { get; } = width;

    public double Height { get; } = height;

    /// <summary>The point of the picture that sits on the place, 0 to 1 of its size. Default: bottom middle, the tip of a marker.</summary>
    public (double X, double Y) Anchor { get; init; } = (0.5, 1);
}

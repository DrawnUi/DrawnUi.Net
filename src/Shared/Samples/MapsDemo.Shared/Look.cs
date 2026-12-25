namespace MapsDemo;

/// <summary>Colors of the app, by day and by night.</summary>
public class Look
{
    public const string Text = "FontText";

    public const string Strong = "FontTextTitle";

    public const string Display = "FontDisplay";

    public static readonly Look Day = new()
    {
        Page = Color.Parse("#FBF8F3"),
        Card = Color.Parse("#FFFFFF"),
        Line = Color.Parse("#E6DFD3"),
        Ink = Color.Parse("#1E2A3A"),
        Muted = Color.Parse("#5F6B7A"),
        Accent = Color.Parse("#C8472B"),
        Route = Color.Parse("#1F5FA8"),
        RouteEdge = Color.Parse("#FFFFFF"),
        Water = Color.Parse("#C3D6DD"),
        // calmer than the server's colors: the photos and the route stand out
        Tiles = Recolor(0.35f, 0.78f, (0.215f, 0.205f, 0.185f)),
    };

    public static readonly Look Night = new()
    {
        IsNight = true,
        Page = Color.Parse("#12171F"),
        Card = Color.Parse("#1C232E"),
        Line = Color.Parse("#2E3846"),
        Ink = Color.Parse("#F3EFE8"),
        Muted = Color.Parse("#A3AEBD"),
        Accent = Color.Parse("#D4553A"),
        Route = Color.Parse("#6FB1F5"),
        RouteEdge = Color.Parse("#0C1016"),
        Water = Color.Parse("#2B3440"),
        Tiles = Recolor(0.5f, -0.8f, (0.86f, 0.89f, 0.95f)),
    };

    public static Look Now { get; private set; } = Day;

    /// <summary>Day turned to night or back: the host colors what is around the canvas (safe areas, status bar).</summary>
    public static event Action Changed;

    public static void Switch()
    {
        Now = Now.IsNight ? Day : Night;
        Changed?.Invoke();
    }

    public bool IsNight { get; private init; }

    public Color Page { get; private init; }

    public Color Card { get; private init; }

    public Color Line { get; private init; }

    public Color Ink { get; private init; }

    public Color Muted { get; private init; }

    public Color Accent { get; private init; }

    public Color Route { get; private init; }

    public Color RouteEdge { get; private init; }

    public Color Water { get; private init; }

    public SKColorFilter Tiles { get; private init; }

    /// <summary>A color moved a little toward the ink: what the mouse over a control shows.</summary>
    public Color Lift(Color color, float part = 0.05f)
    {
        return Color.FromRgba(
            color.Red + (Ink.Red - color.Red) * part,
            color.Green + (Ink.Green - color.Green) * part,
            color.Blue + (Ink.Blue - color.Blue) * part,
            color.Alpha);
    }

    /// <param name="color">How much of the colors stays, 0 = gray.</param>
    /// <param name="light">How much of the light and dark stays. Below 0 turns light into dark, water stays blue.</param>
    private static SKColorFilter Recolor(float color, float light, (float R, float G, float B) add)
    {
        float r = 0.2126f * (light - color), g = 0.7152f * (light - color), b = 0.0722f * (light - color);
        return SKColorFilter.CreateColorMatrix(
        [
            r + color, g, b, 0, add.R,
            r, g + color, b, 0, add.G,
            r, g, b + color, 0, add.B,
            0, 0, 0, 1, 0,
        ]);
    }
}

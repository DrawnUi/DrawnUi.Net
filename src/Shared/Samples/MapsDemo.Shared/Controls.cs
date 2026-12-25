namespace MapsDemo;

/// <summary>The icons, 24 x 24.</summary>
public static class Icons
{
    public static readonly string Plus = Line("M12 5v14M5 12h14");

    public static readonly string Minus = Line("M5 12h14");

    public static readonly string Fit = Line("M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5");

    public static readonly string Moon = Line("M20 14.5A8.5 8.5 0 0 1 9.5 4 8.5 8.5 0 1 0 20 14.5z");

    public static readonly string Sun = Line("M12 8a4 4 0 1 0 0 8 4 4 0 0 0 0-8zM12 2v2M12 20v2M2 12h2M20 12h2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4");

    public static readonly string Close = Line("M6 6l12 12M18 6L6 18");

    public static readonly string Next = Line("M5 12h14M13 6l6 6-6 6");

    private static string Line(string path)
    {
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\"><path d=\"{path}\" fill=\"none\" stroke=\"#000\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/></svg>";
    }
}

/// <summary>Everything here that a click acts on: a shape that lights up under the mouse and reads as a button.</summary>
public class Pressable : SkiaShape
{
    private readonly Color _fill;

    private readonly Color _over;

    public Pressable(string name, Color fill, Color over, Action tapped)
    {
        _fill = fill;
        _over = over;
        BackgroundColor = fill;
        UseCache = SkiaCacheType.Image;
        AccessibilityRole = Aria.RoleButton;
        AccessibilityLabel = name;
        this.OnHovered((_, on) => BackgroundColor = on ? _over : _fill);
        this.OnTapped(_ => tapped());
    }
}

/// <summary>A square button with an icon, for the corner of the map.</summary>
public class IconButton : Pressable
{
    public IconButton(string name, string icon, Action tapped) : base(name, Look.Now.Card, Look.Now.Lift(Look.Now.Card, 0.1f), tapped)
    {
        WidthRequest = 44;
        HeightRequest = 44;
        CornerRadius = 12;
        this.WithTooltip(name);
        Shadows = [new SkiaShadow
        {
            Blur = 6,
            Y = 2,
            Opacity = 0.22,
            Color = Colors.Black,
        }];
        Children =
        [
            new SkiaSvg
            {
                SvgString = icon,
                TintColor = Look.Now.Ink,
                WidthRequest = 22,
                HeightRequest = 22,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            },
        ];
    }
}

/// <summary>The accent button: a caption and an arrow.</summary>
public class ActionButton : Pressable
{
    public ActionButton(string caption, Action tapped) : base(caption, Look.Now.Accent, Look.Now.Lift(Look.Now.Accent, 0.14f), tapped)
    {
        HeightRequest = 44;
        CornerRadius = 12;
        Children =
        [
            new SkiaRow
            {
                Spacing = 8,
                Margin = new Thickness(18, 0),
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                Children =
                [
                    new SkiaLabel(caption)
                    {
                        FontFamily = Look.Strong,
                        FontSize = 15,
                        TextColor = Colors.White,
                        VerticalOptions = LayoutOptions.Center,
                        AccessibilityRole = Aria.RolePresentation,
                    },
                    new SkiaSvg
                    {
                        SvgString = Icons.Next,
                        TintColor = Colors.White,
                        WidthRequest = 18,
                        HeightRequest = 18,
                        VerticalOptions = LayoutOptions.Center,
                    },
                ],
            },
        ];
    }
}

/// <summary>A stop in the list: its photo, number, name and what it is.</summary>
public class StopCard : Pressable
{
    public StopCard(int index, bool withDetails, Action tapped) : base(
        $"Stop {index + 1}, {Walk.Stops[index].Name}. {Walk.Stops[index].About}", Look.Now.Card, Look.Now.Lift(Look.Now.Card), tapped)
    {
        var stop = Walk.Stops[index];
        AccessibilityHint = "Shows it on the map";
        CornerRadius = 14;
        StrokeWidth = 2;
        StrokeColor = Look.Now.Line;
        HorizontalOptions = LayoutOptions.Fill;
        Children =
        [
            new SkiaShape
            {
                CornerRadius = 9,
                WidthRequest = 104,
                HeightRequest = withDetails ? 116 : 88,
                Margin = new Thickness(8),
                Children =
                [
                    new SkiaImage(stop.Photo)
                    {
                        Aspect = TransformAspect.AspectCover,
                        HorizontalOptions = LayoutOptions.Fill,
                        VerticalOptions = LayoutOptions.Fill,
                    },
                    new SkiaShape
                    {
                        Type = ShapeType.Circle,
                        WidthRequest = 26,
                        HeightRequest = 26,
                        Margin = new Thickness(6),
                        BackgroundColor = Look.Now.Accent,
                        Children =
                        [
                            new SkiaLabel($"{index + 1}")
                            {
                                FontFamily = Look.Strong,
                                FontSize = 13,
                                TextColor = Colors.White,
                                HorizontalOptions = LayoutOptions.Center,
                                VerticalOptions = LayoutOptions.Center,
                                AccessibilityRole = Aria.RolePresentation,
                            },
                        ],
                    },
                ],
            },
            new SkiaStack
            {
                Spacing = 3,
                Margin = new Thickness(126, 10, 14, 10),
                VerticalOptions = LayoutOptions.Center,
                Children = Texts(index, stop, withDetails),
            },
        ];
    }

    private static List<SkiaControl> Texts(int index, Stop stop, bool withDetails)
    {
        var texts = new List<SkiaControl>
        {
            new SkiaLabel(stop.Name)
            {
                FontFamily = Look.Display,
                FontSize = 19,
                MaxLines = withDetails ? 1 : 2, // the strip has one height, a card of the list may grow
                LineBreakMode = LineBreakMode.TailTruncation,
                TextColor = Look.Now.Ink,
                AccessibilityRole = Aria.RolePresentation,
            },
            new SkiaLabel(stop.About)
            {
                FontFamily = Look.Text,
                FontSize = 13,
                MaxLines = withDetails ? 3 : 5,
                LineBreakMode = LineBreakMode.TailTruncation,
                TextColor = Look.Now.Muted,
                AccessibilityRole = Aria.RolePresentation,
            },
        };
        if (withDetails)
        {
            texts.Add(new SkiaLabel(index == 0 ? "The walk starts here" : $"{stop.Minutes} min from stop {index}")
            {
                FontFamily = Look.Strong,
                FontSize = 12,
                TextColor = Look.Now.Accent,
                AccessibilityRole = Aria.RolePresentation,
            });
            texts.Add(new SkiaLabel($"© {stop.PhotoBy}")
            {
                FontFamily = Look.Text,
                FontSize = 10,
                MaxLines = 2,
                LineBreakMode = LineBreakMode.TailTruncation,
                TextColor = Look.Now.Muted,
            });
        }

        return texts;
    }

    /// <summary>The frame keeps its width, only its color tells: nothing inside moves.</summary>
    public bool IsSelected
    {
        set
        {
            StrokeColor = value ? Look.Now.Accent : Look.Now.Line;
            AccessibilityIsPressed = value;
        }
    }
}

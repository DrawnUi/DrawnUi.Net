namespace MapsDemo;

/// <summary>
/// The whole app: a walk through Lisbon. Wide, or a phone held sideways: the stops in a list beside the map. Narrow: the
/// map with a strip of cards to swipe under it. The stops are picture pins, the chosen one opens a card, a control of its own, on the map.
/// </summary>
public class MapPage : SkiaLayer
{
    /// <summary>From this size on everything is as big as on a desktop.</summary>
    private const double WideFrom = 820, TallFrom = 560;

    /// <summary>From this width on a page wider than high has the list beside the map: a phone held sideways.</summary>
    private const double SidewaysFrom = 560;

    private double PanelWidth => _wide == true ? 400 : Math.Min(340, (_size.Width - SafeArea.HorizontalThickness) * 0.46);

    private const double StripHeight = 172;

    private const double StopZoom = 16.4;

    private readonly StopCard[] _cards = new StopCard[Walk.Stops.Length];

    private SkiaMap _map;

    private SkiaLayer _panel;

    private SkiaLayer _tools;

    private SkiaScroll _list;

    private SkiaCarousel _strip;

    /// <summary>The control on the map: the way in at the first stop, or the card of the chosen one.</summary>
    private SkiaControl _callout;

    private bool? _wide;

    /// <summary>The list stands beside the map.</summary>
    private bool _beside;

    private SKSize _size;

    /// <summary>Room around the route: its pins stand above it, the way in hangs under the first stop.</summary>
    private Thickness FitPadding => _wide == true
        ? new Thickness(84, 84, 84 + SafeArea.Right, 84 + UnderMap)
        : new Thickness(40, 62, 40 + SafeArea.Right, 68 + UnderMap);

    /// <summary>The part of the map under the system bar at the bottom: with the strip of cards the strip covers it.</summary>
    private double UnderMap => _beside ? SafeArea.Bottom : 0;

    private Thickness _safeArea;

    /// <summary>
    /// What the rounded corners, the camera and the system bars of a phone take: the map and the colors run under them,
    /// buttons, texts and the credit stay clear. The host sets it, again when the phone turns.
    /// </summary>
    public Thickness SafeArea
    {
        get => _safeArea;
        set
        {
            if (_safeArea == value)
                return;

            _safeArea = value;
            SafeAction(() =>
            {
                if (_wide == null)
                    return; // not on screen yet

                Build();
                if (_selected >= 0)
                    FlyToStop(_selected);
            });
        }
    }

    private int _selected = -1;

    private int _hovered = -1;

    /// <param name="app">The name of the app for the map server, see <see cref="TileSource.OpenStreetMap"/>.</param>
    public MapPage(string app)
    {
        VerticalOptions = LayoutOptions.Fill;
        Children =
        [
            new SkiaMap(TileSource.OpenStreetMap(app))
            {
                AccessibilityLabel = "Map of the walk",
                FontFamily = Look.Strong,
                MinZoom = 11,
            }.Assign(out _map),
            new SkiaLayer
            {
                VerticalOptions = LayoutOptions.Fill,
            }.Assign(out _panel),
            new SkiaLayer
            {
                HorizontalOptions = LayoutOptions.End,
                VerticalOptions = LayoutOptions.Start,
                Margin = new Thickness(16),
            }.Assign(out _tools),
        ];
        _map.PinTapped += (_, pin) => Select(IndexOf(pin));
        _map.PinHovered += (_, pin) => Hover(IndexOf(pin));
        this.OnKeyDown((_, key) =>
        {
            if (key == InputKey.Escape && !KeyboardManager.IsKeyHandled && _selected >= 0)
            {
                KeyboardManager.MarkKeyHandled(key);
                Select(-1);
            }
        });
    }

    protected override void OnMeasured()
    {
        base.OnMeasured();
        var size = new SKSize(MeasuredSize.Units.Width, MeasuredSize.Units.Height);
        if (size.Width <= 0 || float.IsInfinity(size.Width) || size == _size)
            return;

        _size = size;
        var wide = size.Width >= WideFrom && size.Height >= TallFrom;
        var beside = wide || (size.Width >= SidewaysFrom && size.Width > size.Height);
        var rebuild = _wide != wide || _beside != beside || (beside && !wide); // the small list takes a share of the width
        _wide = wide;
        _beside = beside;
        SafeAction(() =>
        {
            if (rebuild)
                Build();

            if (_selected >= 0)
                FlyToStop(_selected);
        });
    }

    /// <summary>Everything that has colors of the day or the night, or a place that depends on the width.</summary>
    private void Build()
    {
        var wide = _wide == true;
        BackgroundColor = Look.Now.Page;
        _map.BackgroundColor = Look.Now.Water;
        _map.TilesColorFilter = Look.Now.Tiles;
        _map.LabelColor = Look.Now.Ink;
        _map.LabelBackgroundColor = Look.Now.Card.WithAlpha(0.9f);
        _map.TilesDensity = wide ? 0 : 1.41; // street names big enough on a phone
        _map.Margin = _beside ? new Thickness(PanelWidth + SafeArea.Left, 0, 0, 0) : new Thickness(0, 0, 0, StripHeight + SafeArea.Bottom);
        _map.CreditMargin = new Thickness(0, 0, SafeArea.Right, UnderMap);
        _tools.Margin = new Thickness(16, 16, 16 + SafeArea.Right, 16);

        if (_selected < 0)
            _map.Fit(Walk.Route, FitPadding);

        Replace(_tools, BuildTools());
        Replace(_panel, _beside ? BuildList() : BuildStrip());
        MarkCards();
        ShowOnMap();
    }

    private static void Replace(SkiaLayer host, SkiaControl content)
    {
        foreach (var old in host.Views.ToArray())
            Drop(host, old);

        host.AddSubView(content);
    }

    private static void Drop(SkiaControl host, SkiaControl old)
    {
        var canvas = host.Superview;
        host.RemoveSubView(old);
        canvas?.DisposeObject(old);
    }

    #region PARTS

    private SkiaControl BuildTools()
    {
        return new SkiaLayout
        {
            // a row on a phone: a column would stand over the walk
            Type = _wide == true ? LayoutType.Column : LayoutType.Row,
            Spacing = 10,
            HorizontalOptions = LayoutOptions.End,
            AccessibilityRole = Aria.RoleToolbar,
            AccessibilityLabel = "Map tools",
            Children =
            [
                new IconButton("Zoom in", Icons.Plus, () => ZoomBy(1)),
                new IconButton("Zoom out", Icons.Minus, () => ZoomBy(-1)),
                new IconButton("Show the whole walk", Icons.Fit, () => Select(-1)),
                new IconButton(Look.Now.IsNight ? "Day map" : "Night map", Look.Now.IsNight ? Icons.Sun : Icons.Moon, () =>
                {
                    Look.Switch();
                    SafeAction(Build);
                }),
            ],
        };
    }

    private SkiaControl BuildList()
    {
        _strip = null;
        var side = _wide == true ? 24 : 14;
        var rows = new List<SkiaControl>();
        for (var i = 0; i < Walk.Stops.Length; i++)
        {
            if (i > 0)
                rows.Add(Leg(Walk.Stops[i]));

            var index = i;
            rows.Add(new StopCard(i, false, () => Select(index))
                .Assign(out _cards[i])
                .OnHovered((_, on) => Hover(on ? index : _hovered == index ? -1 : _hovered)));
        }

        return new SkiaLayer
        {
            WidthRequest = PanelWidth + SafeArea.Left,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Fill,
            BackgroundColor = Look.Now.Page,
            Children =
            [
                new SkiaScroll
                {
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill,
                    Content = new SkiaStack
                    {
                        Spacing = 0,
                        Padding = new Thickness(side + SafeArea.Left, side + 4, side, side + 4 + SafeArea.Bottom),
                        Children =
                        [
                            Title(_wide == true ? 34 : 28),
                            Subtitle(),
                            new ActionButton("Start the walk", () => Select(0))
                            {
                                HorizontalOptions = LayoutOptions.Start,
                                Margin = new Thickness(0, 14, 0, 22),
                            },
                            new SkiaStack
                            {
                                Spacing = 0,
                                AccessibilityRole = Aria.RoleList, // one Tab stop, the arrows walk through the cards
                                AccessibilityLabel = "Stops",
                                Children = rows,
                            },
                            new SkiaLabel("Photos from Wikimedia Commons: "
                                          + string.Join("; ", Walk.Stops.Select((stop, i) => $"{i + 1} {stop.PhotoBy}")))
                            {
                                FontFamily = Look.Text,
                                FontSize = 11,
                                TextColor = Look.Now.Muted,
                                Margin = new Thickness(0, 22, 0, 0),
                            },
                        ],
                    },
                }.Assign(out _list),
            ],
        };
    }

    private SkiaControl BuildStrip()
    {
        _list = null;
        var slides = new List<SkiaControl>
        {
            new SkiaStack
            {
                Spacing = 2,
                Padding = new Thickness(6, 8, 6, 0),
                VerticalOptions = LayoutOptions.Fill,
                Children =
                [
                    Title(28),
                    Subtitle(),
                    new ActionButton("Start the walk", () => Select(0))
                    {
                        HorizontalOptions = LayoutOptions.Start,
                        Margin = new Thickness(0, 10, 0, 0),
                    },
                ],
            },
        };
        for (var i = 0; i < Walk.Stops.Length; i++)
        {
            var index = i;
            slides.Add(new StopCard(i, true, () => Select(index)).Assign(out _cards[i]));
        }

        var strip = new SkiaCarousel
        {
            SidesOffset = 22,
            Spacing = 10,
            Margin = new Thickness(0, 12, 0, 12 + SafeArea.Bottom),
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            SelectedIndex = _selected + 1,
            Children = slides,
        };
        strip.SelectedIndexChanged += (_, index) => Select(index - 1);
        _strip = strip;
        return new SkiaLayer
        {
            HeightRequest = StripHeight + SafeArea.Bottom,
            VerticalOptions = LayoutOptions.End,
            BackgroundColor = Look.Now.Page,
            Children = [strip],
        };
    }

    private static SkiaControl Title(double size)
    {
        return new SkiaLabel("Lisbon on foot")
        {
            FontFamily = Look.Display,
            FontSize = size,
            TextColor = Look.Now.Ink,
            AccessibilityRole = Aria.RoleHeading,
        };
    }

    private static SkiaControl Subtitle()
    {
        return new SkiaLabel(Walk.Summary)
        {
            FontFamily = Look.Text,
            FontSize = 14,
            TextColor = Look.Now.Muted,
        };
    }

    /// <summary>The way between two cards.</summary>
    private static SkiaControl Leg(Stop to)
    {
        return new SkiaLayer
        {
            HeightRequest = 34,
            Children =
            [
                new SkiaShape
                {
                    WidthRequest = 3,
                    CornerRadius = 1.5,
                    BackgroundColor = Look.Now.Route,
                    Margin = new Thickness(59, 5),
                    VerticalOptions = LayoutOptions.Fill,
                },
                new SkiaLabel($"{to.Minutes} min walk, {to.Meters} m")
                {
                    FontFamily = Look.Text,
                    FontSize = 12,
                    TextColor = Look.Now.Muted,
                    Margin = new Thickness(76, 0, 0, 0),
                    VerticalOptions = LayoutOptions.Center,
                },
            ],
        };
    }

    #endregion

    #region CALLOUT

    /// <summary>A control as a pin: it stands on its place, takes its own clicks and moves with the map.</summary>
    private SkiaControl BuildCallout()
    {
        SkiaControl body = _selected < 0
            ? new ActionButton("Start here", () => Select(0))
            {
                HeightRequest = 40,
            }
            : _wide == true ? BigCallout() : SmallCallout();
        var start = _selected < 0;
        var tail = new SkiaSvg
        {
            SvgString = start
                ? "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 12\"><path d=\"M0 12h24L12 0z\"/></svg>"
                : "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 12\"><path d=\"M0 0h24L12 12z\"/></svg>",
            TintColor = start ? Look.Now.Accent : Look.Now.Card,
            WidthRequest = 24,
            HeightRequest = 12,
            Margin = start ? new Thickness(0, 0, 0, -1) : new Thickness(0, -1, 0, 0),
            HorizontalOptions = LayoutOptions.Center,
        };
        return new SkiaStack
        {
            Spacing = 0,
            HorizontalOptions = LayoutOptions.Start,
            UseCache = SkiaCacheType.Image, // blitted while the map moves
            Children = start ? [tail, body] : [body, tail],
        };
    }

    private SkiaControl BigCallout()
    {
        var stop = Walk.Stops[_selected];
        return Bubble(272,
        [
            new SkiaImage(stop.Photo)
            {
                Aspect = TransformAspect.AspectCover,
                HeightRequest = 158,
                HorizontalOptions = LayoutOptions.Fill,
                AccessibilityRole = Aria.RoleImg,
                AccessibilityLabel = stop.Name,
            },
            new SkiaLabel(stop.Name)
            {
                FontFamily = Look.Display,
                FontSize = 21,
                TextColor = Look.Now.Ink,
                Margin = new Thickness(16, 12, 16, 0),
            },
            new SkiaLabel(HowFar())
            {
                FontFamily = Look.Text,
                FontSize = 13,
                TextColor = Look.Now.Muted,
                Margin = new Thickness(16, 2, 16, 0),
            },
            NextButton(new Thickness(16, 12, 16, 16)),
        ]);
    }

    private SkiaControl SmallCallout()
    {
        return Bubble(250,
        [
            new SkiaLabel(Walk.Stops[_selected].Name)
            {
                FontFamily = Look.Display,
                FontSize = 17,
                MaxLines = 1,
                LineBreakMode = LineBreakMode.TailTruncation,
                TextColor = Look.Now.Ink,
                Margin = new Thickness(14, 10, 42, 0),
            },
            new SkiaLabel(HowFar())
            {
                FontFamily = Look.Text,
                FontSize = 12,
                TextColor = Look.Now.Muted,
                Margin = new Thickness(14, 1, 14, 0),
            },
            NextButton(new Thickness(10, 8, 10, 10)),
        ]);
    }

    private SkiaControl Bubble(double width, List<SkiaControl> content)
    {
        return new SkiaShape
        {
            WidthRequest = width,
            CornerRadius = 16,
            BackgroundColor = Look.Now.Card,
            Shadows = [new SkiaShadow
            {
                Blur = 14,
                Y = 4,
                Opacity = 0.32,
                Color = Colors.Black,
            }],
            Children =
            [
                new SkiaStack
                {
                    Spacing = 0,
                    Children = content,
                },
                new Pressable("Close", Look.Now.Card, Look.Now.Lift(Look.Now.Card, 0.12f), () => Select(-1))
                {
                    Type = ShapeType.Circle,
                    WidthRequest = 32,
                    HeightRequest = 32,
                    Margin = new Thickness(6),
                    HorizontalOptions = LayoutOptions.End,
                    Children =
                    [
                        new SkiaSvg
                        {
                            SvgString = Icons.Close,
                            TintColor = Look.Now.Ink,
                            WidthRequest = 16,
                            HeightRequest = 16,
                            HorizontalOptions = LayoutOptions.Center,
                            VerticalOptions = LayoutOptions.Center,
                        },
                    ],
                },
            ],
        };
    }

    private SkiaControl NextButton(Thickness margin)
    {
        var last = _selected == Walk.Stops.Length - 1;
        return new ActionButton(last ? "See the whole walk" : "Next stop", () => Select(last ? -1 : _selected + 1))
        {
            HorizontalOptions = LayoutOptions.Fill,
            Margin = margin,
        };
    }

    private string HowFar()
    {
        var stop = Walk.Stops[_selected];
        return _selected == 0
            ? $"Stop 1 of {Walk.Stops.Length}"
            : $"Stop {_selected + 1} of {Walk.Stops.Length}, {stop.Minutes} min walk";
    }

    #endregion

    private static int IndexOf(MapPin pin) => pin?.Id == null ? -1 : Array.FindIndex(Walk.Stops, stop => stop.Key == pin.Id);

    /// <summary>Opens a stop, -1 = the whole walk.</summary>
    private void Select(int index)
    {
        var changed = index != _selected;
        _selected = index;
        if (changed)
        {
            MarkCards();
            if (_strip != null)
                _strip.SelectedIndex = index + 1;

            ShowOnMap();
        }

        if (index < 0)
            FlyToAll();
        else
            FlyToStop(index);
    }

    /// <summary>The mouse over a card lifts its pin, over a pin too.</summary>
    private void Hover(int index)
    {
        if (index == _hovered)
            return;

        _hovered = index;
        ShowPins();
    }

    private void MarkCards()
    {
        for (var i = 0; i < _cards.Length; i++)
            _cards[i].IsSelected = i == _selected;

        if (_list != null && _selected >= 0)
            SkiaScroll.EnsureVisible(_cards[_selected], 0.3f, 24);
    }

    /// <summary>The route with the way to the next stop in the accent color, and the pins.</summary>
    private void ShowOnMap()
    {
        var layers = new List<MapLayer>
        {
            new MapPolyline(Walk.Route, Look.Now.RouteEdge, 9),
            new MapPolyline(Walk.Route, Look.Now.Route, 5),
        };
        if (_selected >= 0 && _selected < Walk.Legs.Length)
            layers.Add(new MapPolyline(Walk.Legs[_selected], Look.Now.Accent, 5));

        _map.Layers = layers;

        var old = _callout;
        _callout = BuildCallout();
        ShowPins();
        if (old != null)
            Superview?.DisposeObject(old);
    }

    private void ShowPins()
    {
        var pins = new List<MapPin>();
        for (var i = 0; i < Walk.Stops.Length; i++)
        {
            var stop = Walk.Stops[i];
            if (i == _selected)
                continue; // its card stands there

            var size = (_wide == true ? 1 : 0.8) * (i == _hovered ? 1.2 : 1);
            pins.Add(new MapPin(stop.Latitude, stop.Longitude)
            {
                Id = stop.Key,
                Address = stop.About,
                Label = i == _hovered ? stop.Name : null,
                ZIndex = i == _hovered ? 3 : 0,
                Icon = Picture(stop.Pin, size),
            });
            // the numbers over all the pictures: pins close together keep theirs readable
            pins.Add(new MapPin(stop.Latitude, stop.Longitude)
            {
                Id = stop.Key,
                ZIndex = i == _hovered ? 4 : 1,
                Icon = Picture(stop.Badge, size),
            });
        }

        var at = Walk.Stops[Math.Max(0, _selected)];
        pins.Add(new MapPin(at.Latitude, at.Longitude)
        {
            View = _callout,
            // the way in hangs under the first stop: its picture and the route stay free
            ViewAnchor = _selected < 0 ? (0.5, -0.12) : (0.5, 1),
            ZIndex = 2,
        });
        _map.Pins = pins;

        static PinIcon Picture(string source, double size) => new(source, 60 * size, 72 * size)
        {
            Anchor = (0.5, 192 / 216.0), // the tip, the shadow goes on under it
        };
    }

    #region VIEW

    private void ZoomBy(double levels)
    {
        var (latitude, longitude) = _map.Center;
        _map.FlyTo(latitude, longitude, _map.Zoom + levels);
    }

    /// <summary>
    /// The stop with room for its card, and the next one beside or above the card, both clear of the buttons:
    /// the zoom nearest to <see cref="StopZoom"/> that has such a place, and there the place nearest to the middle.
    /// </summary>
    private void FlyToStop(int index)
    {
        var stop = Walk.Stops[index];
        var wide = _wide == true;
        var width = (float)(MeasuredSize.Units.Width - (_beside ? PanelWidth + SafeArea.Left : 0));
        var height = (float)(MeasuredSize.Units.Height - (_beside ? 0 : StripHeight + SafeArea.Bottom));
        var (right, bottom) = (width - (float)SafeArea.Right, height - (float)UnderMap); // clear of the system bars
        var (cardWidth, cardHeight) = wide ? (272, 304) : (250, 130);
        var (pinWidth, pinHeight) = wide ? (60, 72) : (48, 58);
        var room = SKRect.Create(8, 8, right - 16, bottom - 32); // the credit is under it
        var buttons = wide ? SKRect.Create(right - 76, 0, 76, 240) : SKRect.Create(right - 240, 0, 240, 76);

        for (var step = 0; step <= 16; step++)
        {
            // 16.4, 16.6, 16.2, 16.8, 16.0 ...
            var zoom = StopZoom + (step % 2 == 0 ? -step : step + 1) / 2 * 0.2;
            var metersInPoint = MetersInPoint(stop.Latitude, zoom);
            SKPoint? next = null;
            if (index + 1 < Walk.Stops.Length)
            {
                var to = Walk.Stops[index + 1];
                next = new SKPoint(
                    (float)((to.Longitude - stop.Longitude) * MetersInDegree * Math.Cos(stop.Latitude * Math.PI / 180) / metersInPoint),
                    (float)((stop.Latitude - to.Latitude) * MetersInDegree / metersInPoint));
                if (Above(next.Value, pinWidth, pinHeight).IntersectsWith(Above(SKPoint.Empty, cardWidth, cardHeight)))
                    continue; // under the card at this zoom, wherever the stop is
            }

            var middle = new SKPoint(right / 2, (bottom + cardHeight) / 2);
            SKPoint? best = null;
            for (var x = 0f; x <= width; x += 8)
            {
                for (var y = 0f; y <= height; y += 8)
                {
                    var at = new SKPoint(x, y);
                    if (Fits(Above(at, cardWidth, cardHeight))
                        && (next == null || Fits(Above(at + next.Value, pinWidth, pinHeight)))
                        && (best == null || SKPoint.DistanceSquared(at, middle) < SKPoint.DistanceSquared(best.Value, middle)))
                        best = at;
                }
            }

            if (best is not { } place)
                continue;

            Fly(place, zoom);
            return;
        }

        // a window too small for both: the card alone, on a phone left of the buttons
        Fly(new SKPoint(wide ? right / 2 : Math.Min(right / 2, buttons.Left - cardWidth / 2 - 8), (bottom + cardHeight) / 2), StopZoom);

        bool Fits(SKRect box) => room.Contains(box) && !buttons.IntersectsWith(box);

        static SKRect Above(SKPoint tip, float boxWidth, float boxHeight) => SKRect.Create(tip.X - boxWidth / 2, tip.Y - boxHeight, boxWidth, boxHeight);

        void Fly(SKPoint place, double zoom)
        {
            var metersInPoint = MetersInPoint(stop.Latitude, zoom);
            _map.FlyTo(
                stop.Latitude + (place.Y - height / 2) * metersInPoint / MetersInDegree,
                stop.Longitude - (place.X - width / 2) * metersInPoint / (MetersInDegree * Math.Cos(stop.Latitude * Math.PI / 180)),
                zoom);
        }
    }

    private const double MetersInDegree = 111320;

    private static double MetersInPoint(double latitude, double zoom) => 156543.03 * Math.Cos(latitude * Math.PI / 180) / Math.Pow(2, zoom);

    private void FlyToAll()
    {
        var (from, fromZoom) = (_map.Center, _map.Zoom);
        _map.Fit(Walk.Route, FitPadding);
        var (to, toZoom) = (_map.Center, _map.Zoom);
        _map.Center = from;
        _map.Zoom = fromZoom;
        _map.FlyTo(to.Latitude, to.Longitude, toZoom);
    }

    #endregion
}

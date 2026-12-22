namespace EmptyCode;

/// <summary>
/// The whole app: one drawing surface filling the browser window (the canvas element is in
/// wwwroot/index.html). No Blazor here: .NET WebAssembly drives the canvas directly.
/// </summary>
public static class MainPage
{
    public static Canvas CreateCanvas() => new Canvas()
    {
        Gestures = GesturesMode.Lock,
        RenderingMode = RenderingModeType.Accelerated,
        BackgroundColor = Color.Parse("#0B0E14"),
        HorizontalOptions = LayoutOptions.Fill,
        VerticalOptions = LayoutOptions.Fill,
        Content = CreateContent()
    };

    /// <summary>
    /// Builds what the canvas draws: your content plus the debug overlay.
    /// </summary>
    private static SkiaControl CreateContent()
    {
        return new SkiaLayer()
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Children =
            {
                //YOUR MAIN CONTENT
                CreateMainContent(),

                // Shown when a newer version is published (AppHost reload B)
                CreateUpdatePrompt(),

#if DEBUG
                new SkiaLabelFps()
                {
                    Margin = new Thickness(0, 0, 4, 24),
                    VerticalOptions = LayoutOptions.End,
                    HorizontalOptions = LayoutOptions.End,
                    Rotation = -45,
                    FontSize = 11,
                    BackgroundColor = Colors.DarkRed,
                    TextColor = Colors.White,
                    ZIndex = 110,
                },
#endif
            }
        };
    }

    /// <summary>
    /// Reload B prompt: a bar at the top when a newer version is published. Reload applies it, Later hides it
    /// for this session.
    /// </summary>
    private static SkiaControl CreateUpdatePrompt()
    {
        SkiaShape prompt = null;
        string version = null;

        void Show(string v)
        {
            if (prompt == null || prompt.IsDisposed)
                return;
            version = v;
            prompt.IsVisible = true;
        }

        return new SkiaShape()
            {
                IsVisible = false,
                UseCache = SkiaCacheType.Image,
                ZIndex = 120,
                CornerRadius = 12,
                BackgroundColor = Color.Parse("#1A2130"),
                StrokeColor = Color.Parse("#4C8DFF"),
                StrokeWidth = 1,
                Padding = new Thickness(16, 8),
                Margin = new Thickness(12),
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Start,
                Children =
                {
                    new SkiaRow()
                    {
                        Spacing = 8,
                        Children =
                        {
                            new SkiaLabel("New version available")
                            {
                                FontFamily = "FontText",
                                FontSize = 14,
                                TextColor = Colors.White,
                                Margin = new Thickness(0, 0, 8, 0),
                                VerticalOptions = LayoutOptions.Center,
                            },
                            new SkiaButton("Reload")
                                {
                                    BackgroundColor = Color.Parse("#4C8DFF"),
                                    TextColor = Colors.White,
                                    CornerRadius = 8,
                                    WidthRequest = 88,
                                    HeightRequest = 36,
                                }
                                .OnTapped(me => AppHost.ApplyUpdate(version)),
                            new SkiaButton("Later")
                                {
                                    BackgroundColor = Color.Parse("#2A3346"),
                                    TextColor = Color.Parse("#A9B4C6"),
                                    CornerRadius = 8,
                                    WidthRequest = 88,
                                    HeightRequest = 36,
                                }
                                .OnTapped(me => prompt.IsVisible = false),
                        }
                    }
                }
            }
            .Assign(out prompt)
            .Initialize(me =>
            {
                AppHost.UpdateAvailable += Show;
                if (AppHost.PendingUpdate != null)
                    Show(AppHost.PendingUpdate);
            });
    }

    // <fiddle:content>
    // Everything between these two markers is the exported UI: a method body that returns one
    // SkiaControl. It is the same contract as a DrawnUI Fiddle snippet, so a snippet pastes in
    // whole, and the Fiddle "Export .NET" button replaces this region verbatim.
    /// <summary>
    /// Your UI starts here. Replace the body with your own tree.
    /// </summary>
    private static SkiaControl CreateMainContent()
    {
        var taps = 0;
        SkiaLabel counter = null;

        return new SkiaStack()
        {
            UseCache = SkiaCacheType.Image,
            Spacing = 16,
            Padding = new Thickness(24),
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new SkiaSvg()
                {
                    Source = "drawnui.svg",
                    TintColor = Color.Parse("#4C8DFF"),
                    WidthRequest = 64,
                    HeightRequest = 64,
                    HorizontalOptions = LayoutOptions.Center,
                },

                new SkiaLabel("DrawnUI")
                {
                    FontFamily = "FontTextTitle",
                    FontSize = 28,
                    TextColor = Colors.White,
                    HorizontalOptions = LayoutOptions.Center,
                },

                new SkiaLabel("Everything here is drawn on one canvas.")
                {
                    FontFamily = "FontText",
                    FontSize = 14,
                    TextColor = Color.Parse("#A9B4C6"),
                    HorizontalTextAlignment = DrawTextAlignment.Center,
                    HorizontalOptions = LayoutOptions.Center,
                },

                new SkiaLabel("Nothing tapped yet")
                    {
                        FontFamily = "FontText",
                        FontSize = 14,
                        TextColor = Color.Parse("#4C8DFF"),
                        HorizontalOptions = LayoutOptions.Center,
                    }
                    .Assign(out counter),

                new SkiaButton("Tap me")
                    {
                        UseCache = SkiaCacheType.Image,
                        BackgroundColor = Color.Parse("#4C8DFF"),
                        TextColor = Colors.White,
                        CornerRadius = 10,
                        WidthRequest = 200,
                        HeightRequest = 44,
                        HorizontalOptions = LayoutOptions.Center,
                    }
                    .OnTapped(async me =>
                    {
                        taps++;
                        counter.Text = taps == 1 ? "Tapped once" : $"Tapped {taps} times";
                        await me.ScaleToAsync(0.96, 0.96, 60);
                        await me.ScaleToAsync(1, 1, 60);
                    }),
            }
        };
    }
    // </fiddle:content>
}

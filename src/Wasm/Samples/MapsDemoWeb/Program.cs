namespace MapsDemo;

/// <summary>The pure WebAssembly host of the shared app (src/Shared/Samples/MapsDemo.Shared): one canvas filling the browser window.</summary>
public static partial class Program
{
    [JSExport]
    public static Task Main() => Super.UseDrawnUi()
        .ConfigureStyles(styles => styles.AddStyle(new Style
        {
            ApplyToDerivedTypes = true,
            TargetType = typeof(SkiaLabel),
            Setters =
            {
                new Setter
                {
                    Property = SkiaLabel.FontFamilyProperty,
                    Value = "FontText",
                },
            },
        }))
        .ConfigureFonts(fonts =>
        {
            fonts.AddFont("fonts/OpenSans-Regular.ttf", "FontText");
            fonts.AddFont("fonts/OpenSans-Semibold.ttf", "FontTextTitle");
            fonts.AddFont("fonts/DMSerifDisplay-Regular.ttf", "FontDisplay");
        })
        .RunAsync("drawnui-canvas", () =>
        {
            SkiaLabel.DefaultAccessibilityRole = Aria.RoleText;
            var canvas = new Canvas
            {
                BackgroundColor = Look.Now.Page,
                RenderingMode = RenderingModeType.Accelerated,
                Gestures = GesturesMode.Lock,
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.Fill,
                Content = new MapPage("DrawnUiMapsDemo/1.0 (+https://drawnui.net)"),
            };
            // the loading screen (wwwroot/index.html) fades out with the first frame drawn
            EventHandler<SkiaDrawingContext> drawn = null;
            drawn = (_, _) =>
            {
                canvas.WasDrawn -= drawn;
                LoaderDone();
            };
            canvas.WasDrawn += drawn;
            Look.Changed += () => PageColor("#" + Look.Now.Page.ToHex()[^6..]); // CSS has the alpha last
            return canvas;
        });

    [JSImport("globalThis.mapsLoaderDone")]
    private static partial void LoaderDone();

    /// <summary>What a phone's browser shows around the canvas.</summary>
    [JSImport("globalThis.mapsPageColor")]
    private static partial void PageColor(string color);
}

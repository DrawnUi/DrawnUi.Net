namespace Atelier;

public static partial class Program
{
    [JSExport]
    public static Task Main() => Super.UseDrawnUi()
        // Labels without a FontFamily draw in FontText.
        .ConfigureStyles(styles => styles.AddStyle(new Style
        {
            ApplyToDerivedTypes = true,
            TargetType = typeof(SkiaLabel),
            Setters = { new Setter { Property = SkiaLabel.FontFamilyProperty, Value = "FontText" } },
        }))
        .ConfigureFonts(fonts =>
        {
            fonts.AddSymbols();
            fonts.AddFont("fonts/OpenSans-Regular.ttf", "FontText");
            fonts.AddFont("fonts/OpenSans-Semibold.ttf", "FontTextTitle");
        })
        .RunAsync("drawnui-canvas", () =>
        {
            var root = new WatchPage();
            var canvas = new Canvas
            {
                BackgroundColor = Color.FromRgb(9,15,21),
                RenderingMode = RenderingModeType.Accelerated,
                Gestures = GesturesMode.Enabled,
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.Fill,
                Content = root,
            };
            // The loading screen (wwwroot/index.html) fades out with the first frame drawn.
            EventHandler<SkiaDrawingContext> drawn = null;
            drawn = (_, _) =>
            {
                canvas.WasDrawn -= drawn;
                LoaderDone();
            };
            canvas.WasDrawn += drawn;
            root.Start(canvas);
            return canvas;
        });

    [JSImport("globalThis.add3dLoaderDone")]
    static partial void LoaderDone();
}

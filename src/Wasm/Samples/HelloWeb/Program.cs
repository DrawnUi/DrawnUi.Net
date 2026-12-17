using System.Runtime.InteropServices.JavaScript;
using Hello;
using HelloBlazor;

namespace HelloWeb;

/// <summary>
/// The Hello app on pure WebAssembly (DrawnUi.Web): HelloBlazor's content on a canvas the library hosts itself. The open
/// page lives in the address hash (#/images) as on the other web heads; a pre-rendered page (/wasm-pong-game/) opens its
/// screen (SEO Pre-render, HelloWeb.Prerender).
/// </summary>
public static partial class Program
{
    [JSExport]
    public static Task Main()
    {
        SkiaLabel.DefaultAccessibilityRole = Aria.RoleText;
        SkiaButton.DefaultAccessibilityRole = Aria.RoleButton;
        Super.TooltipStyle = new TooltipStyle
        {
            BackgroundColor = Color.Parse("#262B3B"),
            BorderColor = Color.Parse("#3B4256"),
            TextColor = Colors.White,
        };

        return Super.UseDrawnUi()
            .ConfigureFonts(fonts =>
            {
                fonts.AddSymbols();
                fonts.AddFont("fonts/NotoColorEmoji-Hello.ttf", "FontEmoji");
                fonts.AddFont("fonts/OpenSans-Regular.ttf", "FontText");
                fonts.AddFont("fonts/OpenSans-Semibold.ttf", "FontText", FontWeight.SemiBold);
                fonts.AddFont("fonts/OpenSans-Semibold.ttf", "FontTextBold");
                fonts.AddFont("fonts/Orbitron-Regular.ttf", "FontGame");
                fonts.AddFont("fonts/NotoSansArabic-Subset.ttf", "FontArabic");
            })
            .ConfigureStyles(styles => styles
                .AddStyle(new Style
                {
                    TargetType = typeof(SkiaLabel),
                    ApplyToDerivedTypes = true,
                    Setters = { new Setter { Property = SkiaLabel.FontFamilyProperty, Value = "FontText" } },
                })
                .AddStyle(new Style
                {
                    TargetType = typeof(SkiaButton),
                    ApplyToDerivedTypes = true,
                    Setters = { new Setter { Property = SkiaButton.FontFamilyProperty, Value = "FontText" } },
                }))
            .RunAsync("drawnui-canvas", () =>
            {
                var canvas = new Canvas
                {
                    BackgroundColor = Color.Parse("#212529"),
                    RenderingMode = RenderingModeType.Accelerated,
                    Gestures = GesturesMode.Enabled,
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill,
                    Content = HelloApp.BuildContent(),
                };
                // first frame: the address opens its page, the Images photo is warmed (drawnui-hello-app rule 3)
                EventHandler<SkiaDrawingContext> drawn = null;
                drawn = (_, _) =>
                {
                    canvas.WasDrawn -= drawn;
                    BrowserHost.FollowRoutes(HelloHead.Shell, HelloHead.Title);
                    _ = SkiaImageManager.Instance.PreloadImages(new List<string> { "images/baboon.jpg" });
                };
                canvas.WasDrawn += drawn;
                return canvas;
            });
    }
}

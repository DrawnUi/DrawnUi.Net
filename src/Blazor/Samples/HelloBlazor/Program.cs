using HelloBlazor;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");

// Every label is read as text, every button is a button, as in the React demo.
SkiaLabel.DefaultAccessibilityRole = Aria.RoleText;
SkiaButton.DefaultAccessibilityRole = Aria.RoleButton;
// tooltips in the app's popup palette (the menus' panel and edge), so they stand out on the #2B3035 cards
Super.TooltipStyle = new TooltipStyle
{
    BackgroundColor = Color.Parse("#262B3B"),
    BorderColor = Color.Parse("#3B4256"),
    TextColor = Colors.White,
};

// Startup, same shape as the other Hello heads (drawnui-hello-app rule 4).
await Super.UseDrawnUi(builder)
    .WithBaseUrl(builder.HostEnvironment.BaseAddress)
    .WithOptions(o => o.UseDesktopKeyboard = true)
    .ConfigureFonts(fonts =>
    {
        // the library's FontSymbols + FontSymbols2; FontEmoji is the app's own subset (HelloReact's), which has every
        // emoji the Text page shows, skin tones included
        fonts.AddSymbols();
        fonts.AddFont("fonts/NotoColorEmoji-Hello.ttf", "FontEmoji");
        fonts.AddFont("fonts/OpenSans-Regular.ttf", "FontText");
        fonts.AddFont("fonts/OpenSans-Semibold.ttf", "FontText", FontWeight.SemiBold);
        fonts.AddFont("fonts/OpenSans-Semibold.ttf", "FontTextBold");
        fonts.AddFont("fonts/Orbitron-Regular.ttf", "FontGame");
        fonts.AddFont("fonts/NotoSansArabic-Subset.ttf", "FontArabic"); // Text page right-to-left card
    })
    // Without this every control that leaves FontFamily empty draws in Skia's built-in face; SkiaButton pushes its own
    // FontFamily onto its label, so buttons get the style too.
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
    .BuildAndRunAsync();

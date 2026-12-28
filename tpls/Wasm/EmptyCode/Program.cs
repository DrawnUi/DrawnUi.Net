namespace EmptyCode;

public static partial class Program
{
    /// <summary>Called by wwwroot/main.js once the .NET runtime is up.</summary>
    [JSExport]
    public static Task Main()
    {
        // Reload A: a new deploy reloads once, before anything starts.
        if (AppHost.ReloadIfVersionChanged())
            return Task.CompletedTask;

        // Reload B: offer newer published versions (version.json is written at publish).
        _ = AppHost.WatchForUpdatesAsync();

        // The keyboard and screen readers reach every button and read every label.
        SkiaButton.DefaultAccessibilityRole = DrawnUi.Models.Aria.RoleButton;
        SkiaLabel.DefaultAccessibilityRole = DrawnUi.Models.Aria.RoleText;

        return Super.UseDrawnUi()
        // Same default as the DrawnUI Fiddle: labels without a FontFamily draw in FontText.
        .ConfigureStyles(styles => styles.AddStyle(new Style
        {
            ApplyToDerivedTypes = true,
            TargetType = typeof(SkiaLabel),
            Setters = { new Setter { Property = SkiaLabel.FontFamilyProperty, Value = "FontText" } },
        })
        // Button captions too: a SkiaButton hands its own FontFamily (empty by default) to its caption,
        // so the label style alone leaves them in the browser's fallback font.
        .AddStyle(new Style
        {
            ApplyToDerivedTypes = true,
            TargetType = typeof(SkiaButton),
            Setters = { new Setter { Property = SkiaButton.FontFamilyProperty, Value = "FontText" } },
        })
        // Text fields too: a SkiaEditor hands its own FontFamily to its text and placeholder the same way.
        .AddStyle(new Style
        {
            ApplyToDerivedTypes = true,
            TargetType = typeof(SkiaEditor),
            Setters = { new Setter { Property = SkiaEditor.FontFamilyProperty, Value = "FontText" } },
        }))
        .ConfigureFonts(fonts =>
        {
            // Emoji and symbol subsets shipped with DrawnUI: a browser has no system fonts to fall back on.
            fonts.AddEmojis();
            fonts.AddSymbols();
            // Same aliases the DrawnUI Fiddle registers, so exported snippets
            // find the fonts they were written against.
            fonts.AddFont("OpenSans-Regular.ttf", "FontText");
            fonts.AddFont("OpenSans-Semibold.ttf", "FontTextTitle");
        })
        // The factory runs again on every hot reload (dotnet watch), so it builds a fresh tree each time.
        .RunAsync("drawnui-canvas", MainPage.CreateCanvas);
    }
}

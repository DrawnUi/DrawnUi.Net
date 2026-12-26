using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>Styles are registered for the whole process: these tests run alone and take theirs back.</summary>
[CollectionDefinition(nameof(ShellTabFontTests), DisableParallelization = true)]
public class ShellTabFontCollection
{
}

/// <summary>The captions of the shell's tabs that are not selected keep the font of the app's label style.</summary>
[Collection(nameof(ShellTabFontTests))]
public class ShellTabFontTests
{
    static List<SkiaLabel> Captions(SkiaControl root)
    {
        var found = new List<SkiaLabel>();
        void Walk(SkiaControl control)
        {
            if (control is SkiaLabel { Text: "One" or "Two" } label)
                found.Add(label);
            foreach (var view in control.Views)
                Walk(view);
        }

        Walk(root);
        return found.OrderBy(x => x.Text).ToList();
    }

    [Fact]
    public async Task Tabs_not_selected_use_the_label_style()
    {
        var style = new Style
        {
            TargetType = typeof(SkiaLabel),
            ApplyToDerivedTypes = true,
            Class = nameof(ShellTabFontTests),
            Setters = { new Setter { Property = SkiaLabel.FontFamilyProperty, Value = "FontOfTheApp" } },
        };
        StylesCollection.Styles.Add(style);
        SkiaControl.InvalidateStylesCache();
        try
        {
            using var host = new HeadlessCanvasHost(400, 600, 1f, Colors.Black);
            var shell = new SkiaShell
            {
                Tabs = new List<ShellTab> { new("one", "One"), new("two", "Two") },
                Routes =
                {
                    ["one"] = _ => new SkiaLayer(),
                    ["two"] = _ => new SkiaLayer(),
                },
            };
            host.Canvas.Content = shell;
            host.AdvanceFrames(6);
            Assert.Equal(new[] { "FontTextBold", "FontOfTheApp" }, Captions(shell).Select(x => x.FontFamily));

            var going = shell.SelectTabAsync(1);
            for (var i = 0; i < 200 && !going.IsCompleted; i++)
                host.AdvanceFrames(1);
            await going;
            Assert.Equal(new[] { "FontOfTheApp", "FontTextBold" }, Captions(shell).Select(x => x.FontFamily));
        }
        finally
        {
            StylesCollection.Styles.Remove(style);
            SkiaControl.InvalidateStylesCache();
        }
    }
}

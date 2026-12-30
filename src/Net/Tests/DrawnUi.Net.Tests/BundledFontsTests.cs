using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// AddSymbols() and AddEmojis() register the fonts inside the library, under the browser heads' aliases.
/// </summary>
[Collection("FontRegistration")] // registers fonts: never in parallel with another class that does
public class BundledFontsTests
{
    private const string Text = "BundledTestText";

    static BundledFontsTests()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Path.Exists(Path.Combine(dir!.FullName, ".git"))) // a worktree has a .git file
            dir = dir.Parent;
        var openSans = Path.Combine(dir.FullName, "src", "Net", "Tests", "DrawnUi.Net.Tests", "Resources", "Fonts", "OpenSans-Regular.ttf");
        new FontCollection().AddFont(openSans, Text).AddSymbols().AddEmojis();
        SkiaFontManager.Instance.Initialize();
    }

    private static SKTypeface Face(string alias) => SkiaFontManager.Instance.GetFont(alias);

    private static SkiaLabel Render(string text, string fallback, out int ink, out int colored)
    {
        using var host = new HeadlessCanvasHost(500, 200, scale: 1f, background: Colors.Black);
        var label = new SkiaLabel
        {
            Text = text,
            FontSize = 24,
            TextColor = Colors.White,
            FontFamily = Text,
            FontFamilyFallback = fallback,
        };
        host.Canvas.Content = new SkiaLayout
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Children = { label }
        };
        host.AdvanceFrames(3);
        using var bitmap = SKBitmap.FromImage(host.Snapshot());
        ink = bitmap.Pixels.Count(c => c.Red > 60 || c.Green > 60 || c.Blue > 60);
        colored = bitmap.Pixels.Count(c => Math.Max(c.Red, Math.Max(c.Green, c.Blue)) - Math.Min(c.Red, Math.Min(c.Green, c.Blue)) > 40);
        return label;
    }

    [Fact]
    public void Aliases_HoldTheBundledFonts()
    {
        Assert.Equal("Open Sans", Face(Text).FamilyName);
        Assert.Equal(0, Face(Text).GetGlyph(0x2192)); // why the fallback is needed
        Assert.Equal("Noto Sans Math", Face("FontSymbols").FamilyName);
        Assert.Equal("Noto Sans Symbols 2", Face("FontSymbols2").FamilyName);
        Assert.Equal("Noto Color Emoji", Face("FontEmoji").FamilyName);
    }

    [Fact]
    public void Arrow_InOpenSansText_IsDrawnWithFontSymbols()
    {
        var label = Render("LIS → OPO", "FontSymbols, FontSymbols2", out var ink, out _);

        var line = Assert.Single(label.Lines);
        Assert.Equal("LIS → OPO", line.Value);
        Assert.Equal("Noto Sans Math", line.Spans.Single(s => s.Text == "→").Span.TypeFace.FamilyName);
        Render("LIS  OPO", "FontSymbols, FontSymbols2", out var without, out _);
        Assert.True(ink > without + 10, $"ink: with the arrow {ink}, without {without}");
    }

    [Fact]
    public void Emoji_IsDrawnInColor()
    {
        Render("😀", "FontEmoji", out _, out var colored);

        Assert.True(colored > 100, $"colored px: {colored}");
    }

}
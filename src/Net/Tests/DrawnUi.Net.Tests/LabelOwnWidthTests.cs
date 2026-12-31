using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A label sized by its own text shows that text whole: the width it asks for is enough for it, whatever fraction of a
/// pixel the text ends at.
/// </summary>
[Collection("FontRegistration")] // registers fonts: never in parallel with another class that does
public class LabelOwnWidthTests
{
    static readonly string[] Texts =
    {
        "2m ago", "9m ago", "8m ago", "17m ago", "tests", "release", "Read more", "10 of 25", "a b c", "Save as copy"
    };

    static LabelOwnWidthTests()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Path.Exists(Path.Combine(dir.FullName, ".git")))
            dir = dir.Parent;
        SkiaFontManager.Instance.RegisterFont("OwnWidthText", Path.Combine(dir!.FullName, @"src\Net\Tests\DrawnUi.Net.Tests\Resources\Fonts\OpenSans-Regular.ttf"));
        SkiaFontManager.Instance.Initialize();
    }

    static SkiaLabel Create(string kind, string text, double size)
    {
        SkiaLabel label = kind switch
        {
            "rich" => new SkiaRichLabel(text),
            "spans" => new SkiaLabel { Spans = { new TextSpan { Text = text[..2] }, new TextSpan { Text = text[2..] } } },
            _ => new SkiaLabel(text)
        };
        label.FontFamily = "OwnWidthText";
        label.FontSize = size;
        if (kind == "one line")
            label.MaxLines = 1;
        return label;
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    [InlineData(1.5f)]
    [InlineData(1.75f)]
    [InlineData(2f)]
    [InlineData(2.625f)]
    [InlineData(3f)]
    public void Label_ShowsItsWholeTextInItsOwnWidth(float scale)
    {
        var bad = new List<string>();
        foreach (var kind in new[] { "plain", "one line", "spans", "rich" })
        {
            var labels = new List<(string Text, double Size, SkiaLabel Label)>();
            var layer = new SkiaLayer().Fill(); // all in one place: a label out of sight is not measured
            foreach (var text in Texts)
            {
                for (var size = 10; size <= 20; size++)
                {
                    var label = Create(kind, text, size);
                    labels.Add((text, size, label));
                    // the place that gives a label back exactly the width it asked for
                    layer.AddSubView(new SkiaShape
                    {
                        HorizontalOptions = LayoutOptions.End,
                        Children = { label }
                    });
                }
            }

            var host = new HeadlessCanvasHost(900, 900, scale: scale, background: Colors.Black);
            host.Canvas.Content = layer;
            host.AdvanceFrames(4);

            // measured again with exactly the width it reported
            foreach (var item in labels)
                item.Label.WidthRequest = item.Label.MeasuredSize.Units.Width;
            host.AdvanceFrames(4);

            foreach (var (text, size, label) in labels)
            {
                var shown = label.Lines == null ? "" : string.Concat(label.Lines.SelectMany(x => x.Spans.Count > 0 ? x.Spans.Select(s => s.Text) : new[] { x.Value }));
                if (label.Lines?.Length != 1 || shown.Trim() != text)
                    bad.Add($"{kind} '{text}' {size}: {label.Lines?.Length} lines '{shown}'");
            }
        }

        Assert.True(bad.Count == 0, $"{bad.Count} at scale {scale}:\n" + string.Join("\n", bad.Take(12)));
    }
}
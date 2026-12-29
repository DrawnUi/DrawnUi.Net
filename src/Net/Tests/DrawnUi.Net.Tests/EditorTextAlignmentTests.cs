using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// The text of a SkiaEditor stands where HorizontalTextAlignment and VerticalTextAlignment say, from the first layout on,
/// and the caret and the placeholder with it.
/// </summary>
public class EditorTextAlignmentTests
{
    private static (HeadlessCanvasHost Host, SkiaEditor Editor) Scene(string text, int lines, DrawTextAlignment horizontal, TextAlignment vertical)
    {
        var host = new HeadlessCanvasHost(360, 120);
        var editor = new SkiaEditor
        {
            Text = text,
            MaxLines = lines,
            HeightRequest = 100,
            FontSize = 19,
            Padding = new Thickness(10),
            HorizontalOptions = LayoutOptions.Fill,
            HorizontalTextAlignment = horizontal,
            VerticalTextAlignment = vertical,
        };
        host.Canvas.Content = new SkiaLayer { VerticalOptions = LayoutOptions.Fill, Children = { editor } };
        host.AdvanceFrames(6);
        return (host, editor);
    }

    [Theory]
    [InlineData(DrawTextAlignment.Start, 10)]
    [InlineData(DrawTextAlignment.Center, 176)] // the field keeps a little room at the right for the caret
    [InlineData(DrawTextAlignment.End, 342)]
    public void One_line_set_before_the_first_layout_is_aligned(DrawTextAlignment alignment, float at)
    {
        var (host, editor) = Scene("Naples", 1, alignment, TextAlignment.Start);
        using var _ = host;

        var line = editor.Label.Lines[0].Bounds;
        var stands = alignment switch
        {
            DrawTextAlignment.Center => line.MidX,
            DrawTextAlignment.End => line.Right,
            _ => line.Left,
        };
        Assert.InRange(stands, at - 2, at + 2);
    }

    [Theory]
    [InlineData(1, TextAlignment.Start, 10)]
    [InlineData(1, TextAlignment.Center, 50)]
    [InlineData(1, TextAlignment.End, 90)]
    [InlineData(3, TextAlignment.Start, 10)]
    [InlineData(3, TextAlignment.Center, 50)]
    [InlineData(3, TextAlignment.End, 90)]
    public void Text_and_caret_stand_where_the_vertical_alignment_says(int lines, TextAlignment alignment, float at)
    {
        var (host, editor) = Scene("Naples", lines, DrawTextAlignment.Start, alignment);
        using var _ = host;
        editor.IsFocused = true;
        host.AdvanceFrames(6);

        var line = editor.Label.Lines[0].Bounds;
        var stands = alignment switch
        {
            TextAlignment.Center => line.MidY,
            TextAlignment.End => line.Bottom,
            _ => line.Top,
        };
        Assert.InRange(stands, at - 2, at + 2);
        Assert.InRange(editor.Cursor.Top + 10, line.Top - 2, line.Top + 2);

        editor.Text = "";
        host.AdvanceFrames(6);
        Assert.InRange(editor.Cursor.Top + 10, line.Top - 2, line.Top + 2);
    }

    [Fact]
    public void Text_taller_than_the_field_starts_at_the_top()
    {
        var (host, editor) = Scene(string.Join("\n", Enumerable.Range(1, 9)), 0, DrawTextAlignment.Start, TextAlignment.End);
        using var _ = host;

        Assert.InRange(editor.Label.Lines[0].Bounds.Top, 8, 12);
    }
}

/// <summary>A span whose font is the platform's default one draws with it, not with the label's font.</summary>
public class SpanDefaultFontTests
{
    [Fact]
    public void A_span_set_to_the_default_font_keeps_it()
    {
        using var labelFont = new SKFont(SKTypeface.FromFamilyName("Courier New"), 20);
        using var paint = new SKPaint();
        var span = new TextSpan { Text = "abc", TypeFace = SkiaFontManager.DefaultTypeface };

        span.SetupPaint(1, paint, labelFont);

        Assert.True(span.HasSetFont);
        Assert.Same(SkiaFontManager.DefaultTypeface, span.Font.Typeface);
    }

    [Fact]
    public void A_span_without_a_font_takes_the_labels()
    {
        using var labelFont = new SKFont(SKTypeface.FromFamilyName("Courier New"), 20);
        using var paint = new SKPaint();
        var span = new TextSpan { Text = "abc" };

        span.SetupPaint(1, paint, labelFont);

        Assert.Equal(labelFont.Typeface.FamilyName, span.Font.Typeface.FamilyName);
    }
}

/// <summary>A file that is not an SVG raises Error and leaves no content.</summary>
public class BrokenSvgTests
{
    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 10 10\"><rect width=\"10\" height=\"10\"/></svg>", true)]
    [InlineData("this is not a picture", false)]
    public async Task Says_what_it_loaded(string text, bool good)
    {
        var file = Path.Combine(Path.GetTempPath(), $"drawnui-{Guid.NewGuid():N}.svg");
        await File.WriteAllTextAsync(file, text);
        try
        {
            var svg = new SkiaSvg();
            string loaded = null;
            Exception error = null;
            svg.Success += (_, name) => loaded = name;
            svg.Error += (_, e) => error = e;

            await svg.LoadSource(file);

            Assert.Equal(good, svg.HasContent);
            Assert.Equal(good, loaded != null);
            Assert.Equal(good, error == null);
        }
        finally
        {
            File.Delete(file);
        }
    }
}

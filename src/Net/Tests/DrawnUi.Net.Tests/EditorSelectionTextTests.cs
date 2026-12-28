using DrawnUi.Draw;
using DrawnUi.Testing;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>A selection never reaches past the text when code replaces the text under it.</summary>
public class EditorSelectionTextTests
{
    [Theory]
    [InlineData("", 0)]
    [InlineData(null, 0)]
    [InlineData("abc", 3)]
    [InlineData("a longer text than before", 11)]
    public void Selection_ends_with_the_new_text(string text, int length)
    {
        using var host = new HeadlessCanvasHost(400, 200, 1f, Colors.Black);
        var editor = new SkiaEditor { WidthRequest = 300, HeightRequest = 44, MaxLines = 1, Text = "Hello world" };
        host.Canvas.Content = editor;
        host.AdvanceFrames(3, 16);
        editor.SelectAll();
        Assert.Equal(11, editor.SelectionLength);

        editor.Text = text;

        Assert.Equal(length, editor.SelectionLength);
    }
}
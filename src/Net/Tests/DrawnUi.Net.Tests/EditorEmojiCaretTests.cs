using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>The caret around an emoji drawn with a fallback font: after it at the text's end, and the arrows step over it whole.</summary>
[Collection("FontRegistration")] // registers fonts: never in parallel with another class that does
public class EditorEmojiCaretTests
{
    private static string RepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Path.Exists(Path.Combine(dir.FullName, ".git"))) // a worktree has a .git file
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, relative);
    }

    static EditorEmojiCaretTests()
    {
        SkiaFontManager.Instance.RegisterFont("EmojiCaretText", RepoFile(@"src\Net\Tests\DrawnUi.Net.Tests\Resources\Fonts\OpenSans-Regular.ttf"));
        SkiaFontManager.Instance.RegisterFont("EmojiCaretEmoji", RepoFile(@"src\Wpf\Samples\HelloWpf\fonts\NotoColorEmoji-Subset-COLRv0.ttf"));
        SkiaFontManager.Instance.Initialize();
    }

    private static (HeadlessCanvasHost Host, SkiaEditor Editor) Create()
    {
        var host = new HeadlessCanvasHost(400, 200, scale: 2f, background: Colors.Black);
        var editor = new SkiaEditor
        {
            WidthRequest = 300,
            HeightRequest = 44,
            MaxLines = 1,
            FontSize = 20,
            FontFamily = "EmojiCaretText",
        };
        host.Canvas.Content = new SkiaLayer
        {
            VerticalOptions = LayoutOptions.Fill,
            Children = { editor }
        };
        host.AdvanceFrames(4);
        editor.Label.FontFamilyFallback = "EmojiCaretEmoji";
        editor.IsFocused = true;
        host.AdvanceFrames(4);
        return (host, editor);
    }

    [Theory]
    [InlineData("ab ", "\U0001F600")]
    [InlineData("ab", "\U0001F600")]
    [InlineData("", "\U0001F600")]
    public void Caret_goes_after_a_typed_emoji(string before, string emoji)
    {
        var (host, editor) = Create();
        if (before.Length > 0)
            editor.StubTypeText(before);
        host.AdvanceFrames(4);
        var left = editor.Cursor.Left;

        editor.StubTypeText(emoji);
        host.AdvanceFrames(4);

        var line = editor.Label.Lines[0];
        var end = (line.Bounds.Right - editor.Label.DrawingRect.Left) / editor.Label.RenderingScale;
        Assert.True(editor.Cursor.Left > left + 10, $"caret {editor.Cursor.Left}, before the emoji {left}, line end {end}");
    }

    [Theory]
    [InlineData("one two \U0001F600 three four\U0001F600 five")]
    [InlineData("a b\U0001F600")]
    public void Runs_keep_the_spaces_of_the_text(string text)
    {
        var (host, editor) = Create();
        editor.StubTypeText(text);
        host.AdvanceFrames(4);

        Assert.Equal(text, editor.Label.Lines[0].Value.TrimEnd());
    }

    [Fact]
    public void Arrows_step_over_an_emoji()
    {
        var (host, editor) = Create();
        editor.StubTypeText("a\U0001F600b");
        host.AdvanceFrames(4);
        var stops = new List<int> { editor.CursorPosition };
        foreach (var right in new[] { false, false, false, true, true, true })
        {
            editor.StubArrow(right);
            host.AdvanceFrames(2);
            stops.Add(editor.CursorPosition);
        }

        Assert.Equal(new[] { 4, 3, 1, 0, 1, 3, 4 }, stops);
    }

    [Fact]
    public void Shift_and_an_arrow_select_an_emoji_whole()
    {
        var (host, editor) = Create();
        editor.StubTypeText("a\U0001F600");
        host.AdvanceFrames(4);

        editor.StubArrow(false, true);
        host.AdvanceFrames(2);

        Assert.Equal((1, 2), (editor.CursorPosition, editor.SelectionLength));
    }
}

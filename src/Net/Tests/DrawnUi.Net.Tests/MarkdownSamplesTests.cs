using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DrawnUi.Draw;
using DrawnUi.Testing;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// markdown-samples.json: texts every DrawnUI engine reads the same way (the Rust and React engines hold a copy).
/// A span is [marks, text] or [marks, text, url]: b bold, i italic, s strikethrough, c code, k code block, l link,
/// 1 2 3 heading. Neighbours with the same marks are one span, a line break belongs to the span before it.
/// </summary>
public class MarkdownSamplesTests
{
    static string Folder([CallerFilePath] string path = null) => Path.GetDirectoryName(path);

    static JsonArray Read(string markdown)
    {
        using var host = new HeadlessCanvasHost(400, 200, scale: 1f, background: Colors.Black);
        var label = new SkiaRichLabel
        {
            Text = markdown,
            FontSize = 16,
            CodeBackgroundColor = Colors.Red,
        };
        host.Canvas.Content = label;
        host.AdvanceFrames(3);

        var all = new List<(string Marks, string Text, string Url)>();
        foreach (var span in label.Spans)
        {
            var heading = span.FontSize == 25 ? "1" : span.FontSize == 20 ? "2" : span.FontSize == 18 ? "3" : "";
            var url = span.Tag ?? "";
            var marks = heading
                        + (span.IsBold && heading == "" ? "b" : "")
                        + (span.IsItalic ? "i" : "")
                        + (span.Strikeout ? "s" : "")
                        + (span.BackgroundColor == Colors.Red ? "c" : "")
                        + (span.ParagraphColor == SkiaRichLabel.ColorCodeBlock ? "k" : "")
                        + (url != "" ? "l" : "");
            if (all.Count > 0 && all[^1].Marks == marks && all[^1].Url == url)
                all[^1] = (marks, all[^1].Text + span.Text, url);
            else
                all.Add((marks, span.Text, url));
        }

        // The line end that closes a code block is an empty line of its own in this engine, not in the others.
        for (var i = 0; i < all.Count; i++)
        {
            if (all[i].Marks == "k" && all[i].Text.EndsWith('\n'))
                all[i] = all[i] with { Text = all[i].Text[..^1] };
        }

        return new JsonArray(all.Select(s => (JsonNode)(s.Url == ""
            ? new JsonArray(s.Marks, s.Text)
            : new JsonArray(s.Marks, s.Text, s.Url))).ToArray());
    }

    [Fact]
    public void EverySample_ReadsAsWritten()
    {
        var file = Path.Combine(Folder(), "markdown-samples.json");
        var samples = JsonNode.Parse(File.ReadAllText(file))!.AsArray();
        var options = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var wrong = new List<string>();
        foreach (var sample in samples)
        {
            var expected = sample!["spans"]?.ToJsonString(options);
            var actual = Read((string)sample["markdown"]).ToJsonString(options);
            if (expected != actual)
                wrong.Add($"{sample["name"]}\n  expected {expected}\n  actual   {actual}");
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }
}
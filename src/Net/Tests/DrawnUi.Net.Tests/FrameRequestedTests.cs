using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// DrawnView.FrameRequested: a host that draws on demand learns that the canvas needs a frame, once per frame, so it
/// never has to check IsDirty on a timer.
/// </summary>
public class FrameRequestedTests
{
    [Fact]
    public void RaisedOncePerFrame_WhenSomethingChanges()
    {
        using var host = new HeadlessCanvasHost(200, 200);
        SkiaShape box = null;
        host.Canvas.Content = new SkiaShape { WidthRequest = 50, HeightRequest = 50, BackgroundColor = Colors.Red }.Assign(out box);
        host.AdvanceFrames(3);

        var requests = 0;
        host.Canvas.FrameRequested += (_, _) => requests++;

        box.BackgroundColor = Colors.Blue;
        box.BackgroundColor = Colors.Green;
        host.Canvas.Update();
        Assert.Equal(1, requests); // several changes before the frame: one request

        host.RenderFrame(16);
        box.BackgroundColor = Colors.Yellow;
        Assert.Equal(2, requests); // after a frame, the next change asks again

        for (var i = 0; i < 10 && host.NeedsFrame; i++)
            host.RenderFrame(16);
        var settled = requests;
        host.AdvanceFrames(3);
        Assert.Equal(settled, requests); // nothing changes: no requests
    }

    [Fact]
    public void ContentReplaced_OnAnIdleCanvas_IsDrawn()
    {
        using var host = new HeadlessCanvasHost(200, 200);
        host.Canvas.Content = new SkiaLabel("first");
        for (var i = 0; i < 10 && host.NeedsFrame; i++)
            host.RenderFrame(16);
        Assert.False(host.NeedsFrame);

        var requests = 0;
        host.Canvas.FrameRequested += (_, _) => requests++;
        var next = new SkiaLabel("second");
        host.Canvas.Content = next;
        Assert.Equal(1, requests);
        for (var i = 0; i < 10 && host.NeedsFrame; i++)
            host.RenderFrame(16);
        Assert.True(next.DrawingRect.Width > 0 && next.DrawingRect.Height > 0);

        host.Canvas.Content = null;
        Assert.True(host.NeedsFrame, "the removed content stays on screen");
    }

    [Fact]
    public void UpdateFromAnotherThread_WhileAFrameDraws_GetsTheNextFrame()
    {
        // A background bake (ImageDoubleBuffered) publishes its pixels and updates while the UI thread draws:
        // the frame being drawn may already have painted the placeholder, so the canvas must draw once more.
        using var host = new HeadlessCanvasHost(200, 200);
        SkiaShape box = null;
        var fromOtherThread = false;
        host.Canvas.Content = new SkiaLayer
        {
            Children =
            {
                new SkiaShape { WidthRequest = 50, HeightRequest = 50, BackgroundColor = Colors.Red }.Assign(out box),
                new SkiaControl().Fill().WhenPaint((me, ctx) =>
                {
                    if (!fromOtherThread)
                        return;
                    fromOtherThread = false;
                    var thread = new Thread(() => box.Update());
                    thread.Start();
                    thread.Join();
                }),
            }
        };
        for (var i = 0; i < 10 && host.NeedsFrame; i++)
            host.RenderFrame(16);
        Assert.False(host.NeedsFrame);

        var requests = 0;
        host.Canvas.FrameRequested += (_, _) => requests++;
        fromOtherThread = true;
        host.Canvas.Update();
        host.RenderFrame(16);

        Assert.True(host.NeedsFrame, "the update from the other thread was dropped");
        Assert.Equal(2, requests);
    }
}

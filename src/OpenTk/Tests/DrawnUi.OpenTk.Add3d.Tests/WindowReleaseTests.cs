using System.Reflection;
using System.Runtime.CompilerServices;
using DrawnUi.Draw;
using DrawnUi.OpenTk;
using DrawnUi.Views;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Xunit;

namespace DrawnUi.Add3d;

/// <summary>An app that closes its window and opens another in the same process. The windows stay hidden.</summary>
[Collection("Post GL")]
public class WindowReleaseTests
{
    const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    [Fact]
    public void Closed_window_is_released_and_a_copy_goes_to_the_open_one()
    {
        GLFWProvider.CheckForMainThread = false;
        var writer = typeof(DrawnUiWindow).GetField("_writeClipboard", Hidden)!;
        var (usualWriter, usualClipboard) = (writer.GetValue(null), Super.SetClipboardText);
        var copies = new List<(WeakReference Window, string Text)>();
        Super.SetClipboardText = null;
        writer.SetValue(null, (Action<DrawnUiWindow, string>)((window, text) => copies.Add((new WeakReference(window), text))));
        try
        {
            var first = OpenCopyClose("one");
            for (var i = 0; i < 10 && first.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.False(first.IsAlive, "the closed window is still held");

            var second = Open();
            Super.SetClipboardText!("two");
            Assert.Equal(["one", "two"], copies.Select(c => c.Text));
            Assert.Same(second, copies[1].Window.Target);
            Close(second);
        }
        finally
        {
            writer.SetValue(null, usualWriter);
            Super.SetClipboardText = usualClipboard;
            // DrawnUiWindow may ask GLFW for EGL (ANGLE), and that hint stays for the plain windows of the next tests
            GLFW.DefaultWindowHints();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference OpenCopyClose(string text)
    {
        var window = Open();
        Super.SetClipboardText!(text);
        Close(window);
        return new WeakReference(window);
    }

    /// <summary>What Run does before its loop, without the loop: the window is never shown.</summary>
    static DrawnUiWindow Open()
    {
        var window = new DrawnUiWindow(new GameWindowSettings(), new NativeWindowSettings
        {
            ClientSize = new(64, 64),
            StartFocused = false,
            API = ContextAPI.OpenGL,
            APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core,
        }, new Canvas());
        window.MakeCurrent();
        typeof(DrawnUiWindow).GetMethod("OnLoad", Hidden)!.Invoke(window, null);
        return window;
    }

    static void Close(DrawnUiWindow window)
    {
        typeof(DrawnUiWindow).GetMethod("OnUnload", Hidden)!.Invoke(window, null);
        window.Dispose();
    }
}

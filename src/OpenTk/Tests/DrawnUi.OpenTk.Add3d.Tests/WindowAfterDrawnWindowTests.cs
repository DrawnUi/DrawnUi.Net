using DrawnUi.Draw;
using DrawnUi.OpenTk;
using DrawnUi.Views;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using Xunit;

namespace DrawnUi.Add3d;

/// <summary>A drawn window leaves GLFW as it was: the app can open a desktop OpenGL window of its own after it.</summary>
[Collection("Post GL")]
public class WindowAfterDrawnWindowTests
{
    [Fact]
    public void AnOpenGlWindow_OpensAfterADrawnOne()
    {
        GLFWProvider.CheckForMainThread = false;

        using var drawn = new DrawnUiWindow(new GameWindowSettings(), new NativeWindowSettings
        {
            StartFocused = false,
            ClientSize = new Vector2i(120, 80),
        }, new Canvas());

        using var own = new NativeWindow(new NativeWindowSettings
        {
            StartVisible = false,
            StartFocused = false,
            ClientSize = new Vector2i(120, 80),
            API = ContextAPI.OpenGL,
            APIVersion = new Version(3, 3),
        });

        Assert.Equal(GpuBackend.Angle, DrawnUiWindow.ActualBackend); // the case that leaves the hint
        Assert.True(own.Exists);
    }
}

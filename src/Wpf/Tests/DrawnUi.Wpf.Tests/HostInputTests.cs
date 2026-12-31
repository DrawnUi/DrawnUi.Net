using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AppoMobi.Gestures;
using DrawnUi.Draw;
using DrawnUi.Wpf;
using Xunit;
using static DrawnUi.Wpf.Tests.UiThread;
using DrawnCanvas = DrawnUi.Views.Canvas;

namespace DrawnUi.Wpf.Tests;

/// <summary>Input of the WPF host. Events are raised inside the test's own window, never through the system.</summary>
public class HostInputTests
{
    class RecordingCanvas : DrawnCanvas
    {
        public readonly List<TouchActionResult> Seen = new();

        public int LongPressThread;

        public override void OnGestureEvent(TouchActionType type, TouchActionEventArgs args, TouchActionResult action)
        {
            if (action is TouchActionResult.Down or TouchActionResult.Up or TouchActionResult.Tapped)
                Seen.Add(action);
            if (action == TouchActionResult.LongPressing)
                LongPressThread = Environment.CurrentManagedThreadId;
            base.OnGestureEvent(type, args, action);
        }
    }

    static void Show(Action<DrawnUiElement, RecordingCanvas, Border> check, SkiaControl content = null) => OnUiThread(() =>
    {
        RecordingCanvas canvas = null;
        var host = new DrawnUiElement(() => canvas = new RecordingCanvas()) { Content = content ?? new SkiaLayer(), };
        var parent = new Border { Child = host, };
        var window = TestWindow(parent);
        window.Show();
        Pump();
        try
        {
            check(host, canvas, parent);
        }
        finally
        {
            window.Close();
            Pump();
        }
    });

    internal static Window TestWindow(UIElement content) => new()
    {
        Content = content,
        Width = 300,
        Height = 300,
        Left = -20000,
        Top = -20000,
        WindowStartupLocation = WindowStartupLocation.Manual,
        ShowActivated = false,
        ShowInTaskbar = false,
    };

    static void Press(DrawnUiElement host) => host.RaiseEvent(
        new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = Mouse.MouseDownEvent, });

    [Fact]
    public void A_press_whose_mouse_is_taken_away_ends_without_a_tap() => Show((host, canvas, _) =>
    {
        Press(host);
        host.ReleaseMouseCapture();
        host.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.LostMouseCaptureEvent, });
        Assert.Equal([TouchActionResult.Down, TouchActionResult.Up], canvas.Seen);

        Press(host);
        host.ReleaseMouseCapture();
        Assert.Equal(2, canvas.Seen.Count(x => x == TouchActionResult.Down));
    });

    [Fact]
    public void A_long_press_comes_on_the_UI_thread() => Show((host, canvas, _) =>
    {
        canvas.HandleDesktopPointerDown(20, 20, 300, 300);
        for (var i = 0; i < 10 && canvas.LongPressThread == 0; i++)
            Pump();
        canvas.HandleDesktopPointerUp(20, 20, 300, 300);
        Assert.Equal(Environment.CurrentManagedThreadId, canvas.LongPressThread);

        canvas.LongPressThread = 0;
        canvas.HandleTouchDown(7, 20, 20, 300, 300);
        for (var i = 0; i < 10 && canvas.LongPressThread == 0; i++)
            Pump();
        canvas.HandleTouchUp(7, 20, 20, 300, 300);
        Assert.Equal(Environment.CurrentManagedThreadId, canvas.LongPressThread);
    });

    [Fact]
    public void A_finger_that_rests_opens_the_context_menu()
    {
        ContextMenuSource? source = null;
        var content = new SkiaLayer().Fill().OnContextMenu((_, e) =>
        {
            source = e.Source;
            return true;
        });

        Show((_, canvas, _) =>
        {
            canvas.HandleTouchDown(7, 20, 20, 300, 300); // no pointer given, as DrawnUI.NET for iOS and Android call it
            for (var i = 0; i < 10 && source == null; i++)
                Pump();
            canvas.HandleTouchUp(7, 20, 20, 300, 300);
        }, content);

        Assert.Equal(ContextMenuSource.Touch, source);
    }

    class Finger(PresentationSource source) : TouchDevice(77)
    {
        public Point At = new(20, 20);

        public void Down()
        {
            SetActiveSource(source);
            Activate();
            ReportDown();
        }

        public void Move(double x)
        {
            At = new Point(x, 20);
            ReportMove();
        }

        public void Up()
        {
            ReportUp();
            Deactivate();
        }

        public override TouchPoint GetTouchPoint(IInputElement relativeTo) =>
            new(this, At, new System.Windows.Rect(At, new System.Windows.Size(1, 1)), TouchAction.Move);

        public override TouchPointCollection GetIntermediateTouchPoints(IInputElement relativeTo) => new();
    }

    [Theory]
    [InlineData(GesturesMode.Disabled, 3)]
    [InlineData(GesturesMode.Enabled, 0)]
    public void Touch_goes_on_to_the_parent_only_with_gestures_off(GesturesMode mode, int expected) => Show((host, _, parent) =>
    {
        var reached = 0;
        parent.TouchDown += (_, _) => reached++;
        parent.TouchMove += (_, _) => reached++;
        parent.TouchUp += (_, _) => reached++;
        host.Gestures = mode;

        var finger = new Finger(PresentationSource.FromVisual(host));
        finger.Down();
        finger.Move(60);
        finger.Up();
        Assert.Equal(expected, reached);
    });

    [DllImport("user32.dll")]
    static extern bool SetKeyboardState(byte[] keys);

    [DllImport("user32.dll")]
    static extern bool GetKeyboardState(byte[] keys);

    [DllImport("user32.dll")]
    static extern bool OpenClipboard(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool CloseClipboard();

    /// <summary>Sends a key with these modifiers down for this thread only.</summary>
    static bool SendKey(DrawnUiElement host, Key key, params int[] modifiers)
    {
        var before = new byte[256];
        GetKeyboardState(before);
        var keys = (byte[])before.Clone();
        foreach (var modifier in modifiers)
            keys[modifier] = 0x80;
        SetKeyboardState(keys);
        try
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(host), 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent, };
            host.RaiseEvent(args);
            return args.Handled;
        }
        finally
        {
            SetKeyboardState(before);
        }
    }

    const int VkControl = 0x11, VkLeftControl = 0xA2, VkAlt = 0x12, VkRightAlt = 0xA5;

    [Fact]
    public void AltGr_types_letters_and_Ctrl_runs_shortcuts()
    {
        var editor = new SkiaEditor { Text = "abc", WidthRequest = 200, HeightRequest = 40, };
        Show((host, canvas, _) =>
        {
            canvas.FocusedChild = editor;
            Pump();
            Assert.False(SendKey(host, Key.A, VkControl, VkLeftControl, VkAlt, VkRightAlt), "AltGr+A must type its letter");
            Assert.Equal(0, editor.SelectionLength);
            Assert.True(SendKey(host, Key.A, VkControl, VkLeftControl));
            Assert.Equal(3, editor.SelectionLength);
        }, editor);
    }

    [Fact]
    public void Paste_while_another_program_holds_the_clipboard_does_nothing()
    {
        var editor = new SkiaEditor { Text = "abc", WidthRequest = 200, HeightRequest = 40, };
        Show((host, canvas, _) =>
        {
            canvas.FocusedChild = editor;
            Pump();
            using var held = new ManualResetEventSlim();
            using var done = new ManualResetEventSlim();
            var other = new Thread(() =>
            {
                Assert.True(OpenClipboard(IntPtr.Zero));
                held.Set();
                done.Wait();
                CloseClipboard();
            });
            other.Start();
            held.Wait();
            try
            {
                SendKey(host, Key.V, VkControl, VkLeftControl);
                Assert.Equal("abc", editor.Text);
            }
            finally
            {
                done.Set();
                other.Join();
            }
        }, editor);
    }
}
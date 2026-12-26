using System.Runtime.ExceptionServices;
using System.Windows.Threading;

namespace DrawnUi.Wpf.Tests;

/// <summary>The UI thread the tests share, as in an app.</summary>
static class UiThread
{
    /// <summary>Runs the thread's messages for a moment.</summary>
    public static void Pump()
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300), };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    static readonly Dispatcher Ui = StartUi();

    /// <summary>One UI thread for every test, as in an app.</summary>
    static Dispatcher StartUi()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.Result;
    }

    public static void OnUiThread(Action test)
    {
        ExceptionDispatchInfo failed = null;
        Ui.Invoke(() =>
        {
            try
            {
                test();
            }
            catch (Exception e)
            {
                failed = ExceptionDispatchInfo.Capture(e);
            }
        });
        failed?.Throw();
    }
}

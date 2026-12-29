using DrawnUi.Draw;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Markup;

namespace DrawnUi.WinUI;

/// <summary>
/// Item template for WinUI XAML: names the class of the cell, which may have a .xaml file of its own.
/// <code>
/// &lt;draw:SkiaStack.ItemTemplate&gt;
///     &lt;drawn:CellTemplate Cell="local:PersonCell" /&gt;
/// &lt;/draw:SkiaStack.ItemTemplate&gt;
/// </code>
/// A cell with a .xaml file is made, bound and measured on the UI thread, between frames when it is prepared ahead,
/// because WinUI loads XAML there only. A cell written in C# uses background threads.
/// </summary>
public partial class CellTemplate : DataTemplate
{
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();

    /// <summary>Creates the template; set <see cref="Cell"/>.</summary>
    public CellTemplate()
    {
        CreateContent = () => Activator.CreateInstance(Cell ?? throw new InvalidOperationException("CellTemplate.Cell is not set"))!;
    }

    /// <summary>Class of the cell, a drawn control with a parameterless constructor.</summary>
    public Type? Cell { get; set; }

    // the XAML compiler gives this interface to every class with a .xaml file
    internal override bool NeedsUiThread => typeof(IComponentConnector).IsAssignableFrom(Cell);

    internal override Task Run(Action work, CancellationToken token)
    {
        if (!NeedsUiThread)
            return base.Run(work, token);

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        void Work()
        {
            if (token.IsCancellationRequested)
            {
                done.TrySetCanceled(token);
                return;
            }

            try
            {
                work();
                done.TrySetResult();
            }
            catch (Exception e)
            {
                done.TrySetException(e);
            }
        }

        if (!_dispatcher.TryEnqueue(DispatcherQueuePriority.Low, Work))
            done.TrySetCanceled(CancellationToken.None); // the window's thread is gone

        return done.Task;
    }
}

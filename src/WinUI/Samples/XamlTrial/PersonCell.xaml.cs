using DrawnUi.Controls;

namespace XamlTrial;

/// <summary>A list row whose look is in PersonCell.xaml.</summary>
public sealed partial class PersonCell : SkiaDynamicDrawnCell
{
    /// <summary>For every cell made: true when a pool thread made it.</summary>
    public static System.Collections.Concurrent.ConcurrentQueue<bool> Made { get; } = new();

    /// <summary>Loads the look.</summary>
    public PersonCell()
    {
        Made.Enqueue(Thread.CurrentThread.IsThreadPoolThread);
        try
        {
            InitializeComponent();
        }
        catch (Exception e)
        {
            TrialPage.Say($"CELL pool {Thread.CurrentThread.IsThreadPoolThread}: {e.GetType().Name} {e.Message}");
            throw;
        }
    }

    /// <summary>Items given to cells so far, with the thread kind.</summary>
    public static System.Collections.Concurrent.ConcurrentQueue<string> Bound { get; } = new();

    /// <inheritdoc/>
    protected override void SetContent(object ctx)
    {
        base.SetContent(ctx);
        Caption.Text = ctx as string;
        Bound.Enqueue($"{ctx} (pool {Thread.CurrentThread.IsThreadPoolThread})");
    }
}

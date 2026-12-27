using DrawnUi.Controls;

namespace XamlTrial;

/// <summary>A list row whose look is in PersonCell.xaml.</summary>
public sealed partial class PersonCell : SkiaDynamicDrawnCell
{
    /// <summary>Loads the look.</summary>
    public PersonCell()
    {
        InitializeComponent();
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

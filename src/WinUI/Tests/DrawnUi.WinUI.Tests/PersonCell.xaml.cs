using DrawnUi.Controls;

namespace WinUiTests;

/// <summary>A list row whose look is in PersonCell.xaml.</summary>
public sealed partial class PersonCell : SkiaDynamicDrawnCell
{
    /// <summary>For every cell made: true when a pool thread made it.</summary>
    public static System.Collections.Concurrent.ConcurrentQueue<bool> Made { get; } = new();

    /// <summary>Loads the look.</summary>
    public PersonCell()
    {
        Made.Enqueue(Thread.CurrentThread.IsThreadPoolThread);
        InitializeComponent();
    }

    /// <summary>Items given to cells so far.</summary>
    public static System.Collections.Concurrent.ConcurrentQueue<string> Bound { get; } = new();

    /// <inheritdoc/>
    protected override void SetContent(object ctx)
    {
        base.SetContent(ctx);
        Caption.Text = ctx as string;
        Bound.Enqueue(ctx as string);
    }
}

using DrawnUi;
using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Views;

namespace XamlTrial;

/// <summary>The same row as PersonCell, written in C#: it may be made on background threads.</summary>
public sealed class PlainCell : SkiaDynamicDrawnCell
{
    private SkiaLabel _caption;

    /// <summary>Builds the row.</summary>
    public PlainCell()
    {
        PersonCell.Made.Enqueue(Thread.CurrentThread.IsThreadPoolThread);
        HorizontalOptions = LayoutOptions.Fill;
        UseCache = SkiaCacheType.Image;
        Children =
        [
            new SkiaShape
            {
                BackgroundColor = Color.Parse("#2B3035"),
                CornerRadius = 8,
                Padding = new Thickness(12, 8),
                HorizontalOptions = LayoutOptions.Fill,
                Children =
                [
                    new SkiaLabel
                    {
                        TextColor = Colors.White,
                        FontSize = 16
                    }.Assign(out _caption)
                ]
            }
        ];
    }

    /// <inheritdoc/>
    protected override void SetContent(object ctx)
    {
        base.SetContent(ctx);
        _caption.Text = ctx as string;
        PersonCell.Bound.Enqueue($"{ctx} (pool {Thread.CurrentThread.IsThreadPoolThread})");
    }
}

using DrawnUi.Draw;
using Microsoft.UI.Xaml.Controls;

namespace XamlTrial;

/// <summary>One page whose drawn controls are written in WinUI XAML. Writes what it finds to trial.log beside the exe.</summary>
public sealed partial class TrialPage : UserControl
{
    /// <summary>What the page binds to.</summary>
    public TrialModel Model { get; } = new();

    /// <summary>Builds the page and starts the check.</summary>
    public TrialPage()
    {
        DataContext = Model;
        InitializeComponent();
        _ = Check();
    }

    /// <summary>Adds a line to trial.log.</summary>
    public static void Say(string line) => File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "trial.log"), line + Environment.NewLine);

    private void OnCardTapped(object sender, ControlTappedEventArgs e) => CardText.Text = "Card tapped";

    private void OnButtonTapped(object sender, ControlTappedEventArgs e) => Model.Title = "Changed by the button";

    private (float, float) PixelSize()
    {
        var scale = (float)XamlRoot.RasterizationScale;

        return ((float)Drawn.ActualWidth * scale, (float)Drawn.ActualHeight * scale);
    }

    private void Tap(SkiaControl control)
    {
        var rect = control.DrawingRect;
        var (w, h) = PixelSize();
        Drawn.Canvas.HandleDesktopPointerDown(rect.MidX, rect.MidY, w, h);
        Drawn.Canvas.HandleDesktopPointerUp(rect.MidX, rect.MidY, w, h);
    }

    private async Task Check()
    {
        try
        {
            await Task.Delay(2500);
            Say($"content {Drawn.Content?.GetType().Name}, card {Card.DrawingRect}, options {Card.HorizontalOptions.Alignment}, padding {Card.Padding.Left}/{Card.Padding.Top}, corner {Card.CornerRadius.TopLeft}, color {Card.BackgroundColor.ToHex()}, text color {CardText.TextColor.ToHex()}, switch {Switch.IsToggled}");
            Say($"bound '{Bound.Text}' size {Bound.FontSize}");
            Say($"grid {Cells.DrawingRect}, second cell {Second.DrawingRect}, photo loaded {Photo.LoadedSource != null}");
            Say($"rows {Rows.DrawingRect}, cells {string.Join(", ", PersonCell.Bound)}");
            Model.Title = "Changed in the model";
            await Task.Delay(300);
            Say($"bound after change '{Bound.Text}'");
            Tap(Card);
            await Task.Delay(300);
            Say($"card '{CardText.Text}'");
            Tap(Button);
            await Task.Delay(300);
            Say($"bound after button '{Bound.Text}'");
        }
        catch (Exception e)
        {
            Say("CHECK " + e);
        }
    }
}

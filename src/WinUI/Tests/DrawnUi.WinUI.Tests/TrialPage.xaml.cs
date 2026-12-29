using DrawnUi.Draw;
using DrawnUi.WinUI;
using Microsoft.UI.Xaml.Controls;

namespace WinUiTests;

/// <summary>One page whose drawn controls are written in WinUI XAML.</summary>
public sealed partial class TrialPage : UserControl
{
    /// <summary>What the page binds to.</summary>
    public TrialModel Model { get; } = new();

    /// <summary>Builds the page.</summary>
    public TrialPage()
    {
        DataContext = Model;
        InitializeComponent();
    }

    private void OnCardTapped(object sender, ControlTappedEventArgs e) => CardText.Text = "Card tapped";

    private void OnButtonTapped(object sender, ControlTappedEventArgs e) => Model.Title = "Changed by the button";

    internal async Task Check()
    {
        await Tests.Until(() => Photo.LoadedSource != null && Rows.DrawingRect.Height > 0, "the page is drawn");
        Tests.Equal("#2B3035", Card.BackgroundColor.ToHex()[^6..].Insert(0, "#"), "color from text");
        Tests.Equal(16.0, Card.Padding.Left, "padding from text");
        Tests.Equal(12.0, Card.CornerRadius.TopLeft, "corner radius from text");
        Tests.Equal(true, Switch.IsToggled, "switch");
        Tests.Equal("Bound at start", Bound.Text, "x:Bind text");
        Tests.Equal(28.0, Bound.FontSize, "x:Bind number");
        Tests.True(Second.DrawingRect.Left > Cells.DrawingRect.Left + Cells.DrawingRect.Width / 4, "attached grid column");
        Tests.Equal("One Two Three", string.Join(" ", PersonCell.Bound.Distinct()), "rows from CellTemplate");

        Model.Title = "Changed in the model";
        await Tests.Until(() => Bound.Text == "Changed in the model", "one-way x:Bind follows the model");
        Tests.Tap(Drawn, Card);
        await Tests.Until(() => CardText.Text == "Card tapped", "Tapped handler");
        Tests.Tap(Drawn, Logo);
        Tests.Tap(Drawn, Logo);
        await Task.Delay(100);
        Tests.Equal("Changed in the model", Bound.Text, "two taps of three run nothing");
        Tests.Tap(Drawn, Logo);
        await Tests.Until(() => Bound.Text == "Three taps on logo", "multi-tap command");
        Tests.Tap(Drawn, Button);
        await Tests.Until(() => Bound.Text == "Changed by the button", "button changes the model");
    }
}

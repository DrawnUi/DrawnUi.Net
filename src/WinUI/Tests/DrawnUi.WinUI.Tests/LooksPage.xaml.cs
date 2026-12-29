using DrawnUi;
using DrawnUi.Draw;
using Microsoft.UI.Xaml.Controls;

namespace WinUiTests;

/// <summary>Gradients, text spans, resources, and a control added from C#.</summary>
public sealed partial class LooksPage : UserControl
{
    private bool _tapped;

    /// <summary>Loads the page and adds one label in code.</summary>
    public LooksPage()
    {
        InitializeComponent();
        Root.AddSubView(new SkiaLabel("Added in C#")
        {
            FontSize = 20,
            TextColor = Colors.LightGreen
        });
    }

    private void OnAny(object sender, ControlTappedEventArgs e)
    {
        _tapped = true;
    }

    internal async Task Check()
    {
        await Tests.Until(() => Gradient.DrawingRect.Height > 0, "the page is drawn");
        Tests.Equal(1f, Gradient.FillGradient.EndXRatio, "float through the Single extension");
        Tests.Equal(2, Gradient.FillGradient.Colors.Count, "gradient colors");
        Tests.Equal("FFC107", ((SkiaLabel)Root.Children[0]).TextColor.ToHex()[^6..], "color from StaticResource");
        Tests.Equal(2, ((SkiaLabel)Root.Children[2]).Spans.Count, "text spans");
        await Tests.Until(() => Root.Children[^1].DrawingRect.Height > 0, "control added in C#");
        Tests.Tap(Drawn, Gradient);
        await Tests.Until(() => _tapped, "x:Bind to a method");
    }
}

using DrawnUi;
using DrawnUi.Draw;
using Microsoft.UI.Xaml.Controls;

namespace XamlTrial;

/// <summary>Gradients, text spans, resources, and a control added from C#.</summary>
public sealed partial class LooksPage : UserControl
{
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
        TrialPage.Say("bound method ran");
    }
}

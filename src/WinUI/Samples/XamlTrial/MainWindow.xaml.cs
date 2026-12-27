using Microsoft.UI.Xaml;

namespace XamlTrial;

/// <summary>The window around the trial page.</summary>
public sealed partial class MainWindow : Window
{
    /// <summary>Loads the page.</summary>
    public MainWindow()
    {
        InitializeComponent();
        if (Environment.GetEnvironmentVariable("LIST") is not null)
            Content = new ListPage();
        if (Environment.GetEnvironmentVariable("PAGE") == "looks")
            Content = new LooksPage();
    }
}

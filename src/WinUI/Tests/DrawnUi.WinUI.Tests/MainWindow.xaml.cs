using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WinUiTests;

/// <summary>The window the tests put their pages in.</summary>
public sealed partial class MainWindow : Window
{
    /// <summary>Loads the empty window.</summary>
    public MainWindow()
    {
        InitializeComponent();
    }

    internal Panel Host => Place;
}

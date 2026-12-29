using System.Windows;
using Departures;

namespace DeparturesWpf;

/// <summary>A normal WPF window: native controls on the left, the drawn screen on the right, one view model for both.</summary>
public partial class MainWindow : Window
{
    readonly Board _model = new();

    public MainWindow()
    {
        InitializeComponent();

        DataContext = _model;
        Drawn.Content = new BoardScreen();
    }

    void AddClicked(object sender, RoutedEventArgs e) => _model.AddNext();
}

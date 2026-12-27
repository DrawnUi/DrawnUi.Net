using System.ComponentModel;

namespace WinUiTests;

/// <summary>View model the trial page binds to.</summary>
public class TrialModel : INotifyPropertyChanged
{
    private string _title = "Bound at start";

    /// <summary>Raised when a property changes.</summary>
    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>Text of the bound label.</summary>
    public string Title
    {
        get => _title;
        set
        {
            _title = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
        }
    }

    /// <summary>A plain number for a one-time binding.</summary>
    public double Size => 28;

    /// <summary>A switch's state.</summary>
    public bool On { get; set; } = true;

    /// <summary>List items.</summary>
    public string[] Items { get; } = ["One", "Two", "Three"];
}

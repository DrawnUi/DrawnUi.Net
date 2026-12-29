using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using DrawnUi.Draw;
using DrawnUi.Xaml;

namespace Departures;

/// <summary>Resources of the drawn screens.</summary>
public partial class App : Application
{
    public App() => InitializeComponent();
}

/// <summary>The drawn screen, all of it in XAML.</summary>
public partial class BoardScreen : SkiaGrid
{
    public BoardScreen() => InitializeComponent();
}

/// <summary>One departure of the list: a button for the keyboard and for screen readers, named by what the row shows.</summary>
public class Row : SkiaShape
{
    public Row()
    {
        AccessibilityRole = DrawnUi.Models.Aria.RoleButton;
        this.ObserveBindingContext<Row, Departure>((me, departure, _) => me.AccessibilityLabel = departure.Spoken);
    }
}

public class Notifier : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;

    protected void Set<T>(ref T field, T value, params string[] also)
    {
        if (Equals(field, value))
            return;

        field = value;
        foreach (var name in also)
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>What the page and the drawn screen both show.</summary>
public class Board : Notifier
{
    string _station = "Praça da Figueira";

    int _followed;

    int _added;

    public Board()
    {
        Add("28", "Campo de Ourique", 1, 2);
        Add("12", "Martim Moniz", 2, 4);
        Add("15", "Algés", 3, 7);
        Add("25", "Praça do Comércio", 1, 11);
        Add("18", "Cemitério da Ajuda", 3, 16);
    }

    public string Station
    {
        get => _station;
        set => Set(ref _station, value, nameof(Station));
    }

    public int Followed
    {
        get => _followed;
        private set => Set(ref _followed, value, nameof(Followed));
    }

    public ObservableCollection<Departure> Items { get; } = [];

    public void AddNext() => Add("28", "Prazeres", 1 + _added % 3, 20 + 6 * _added++);

    void Add(string line, string direction, int platform, int minutes)
    {
        var item = new Departure
        {
            Line = line,
            Direction = direction,
            Platform = platform,
            Minutes = minutes,
        };
        item.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Departure.IsFollowed))
                Followed = Items.Count(x => x.IsFollowed);
        };
        Items.Add(item);
    }
}

public class Departure : Notifier
{
    bool _isLate;

    bool _isFollowed;

    public string Line { get; init; }

    public string Direction { get; init; }

    public int Platform { get; init; }

    public int Minutes { get; init; }

    public bool IsLate
    {
        get => _isLate;
        set => Set(ref _isLate, value, nameof(IsLate), nameof(Wait), nameof(Spoken));
    }

    public bool IsFollowed
    {
        get => _isFollowed;
        set => Set(ref _isFollowed, value, nameof(IsFollowed), nameof(Spoken));
    }

    public string Wait => IsLate ? $"{Minutes + 5} min, late" : $"{Minutes} min";

    /// <summary>What a screen reader says for the row.</summary>
    public string Spoken => $"Line {Line} to {Direction}, platform {Platform}, {Wait}{(IsFollowed ? ", followed" : "")}";

    public ICommand CommandFollow => field ??= new Command(() => IsFollowed = !IsFollowed);
}

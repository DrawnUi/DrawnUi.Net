using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using DrawnUi;
using DrawnUi.Draw;

namespace Sample;

public class Notifier : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public class Car : Notifier
{
    string _name;

    public string Name
    {
        get => _name;
        set => Set(ref _name, value);
    }
}

public class Model : Notifier
{
    public static double Gap => 7;

    int _speed = 100;
    bool _ready = true;
    double _level = 5;
    string[] _states = ["Normal"];
    Car _car;

    public int Speed
    {
        get => _speed;
        set => Set(ref _speed, value);
    }

    public bool Ready
    {
        get => _ready;
        set => Set(ref _ready, value);
    }

    public double Level
    {
        get => _level;
        set => Set(ref _level, value);
    }

    public string[] States
    {
        get => _states;
        set => Set(ref _states, value);
    }

    public Car Car
    {
        get => _car;
        set => Set(ref _car, value);
    }

    public int Taps { get; private set; }

    public System.Windows.Input.ICommand CommandTap => field ??= new System.Windows.Input.Command(() => Taps++);

    public List<Car> Items { get; } = [new Car { Name = "First" }];
}

public class StatesConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        string text => text.Length > 0,
        IEnumerable<string> states => (string)parameter == "Normal" || states.Contains((string)parameter),
        _ => false
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Raises a tap without a canvas under the control.</summary>
public class TapShape : SkiaShape
{
    public void Tap() => SendTapped(this, SkiaGesturesParameters.Empty, GestureEventProcessingInfo.Empty, false);
}

public partial class App : Application
{
    public App() => InitializeComponent();
}

public partial class Screen : SkiaGrid
{
    public Screen() => InitializeComponent();

    public SkiaLabel TitleLabel => Title;

    public SkiaLabel MirrorLabel => Mirror;

    public SkiaLabel NestedLabel => Nested;

    public SkiaLabel GreetingLabel => Greeting;

    public SkiaLabel SubmitLabel => Submit;

    public SkiaLabel AlwaysLabel => Always;

    public SkiaRichLabel RichLabel => Rich;

    public SkiaSlider LevelSlider => Slider;

    public SkiaLayout Cars => List;

    public TapShape TapShape => Button;
}

static class Program
{
    static int _failed;

    static void Check(string what, object actual, object expected)
    {
        var ok = Equals(actual, expected);
        if (!ok)
            _failed++;
        static object Show(object value) => value is Color color ? color.ToHexRgba() : value;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}: {Show(actual)}{(ok ? "" : $", expected {Show(expected)}")}");
    }

    static int Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var accent = Color.Parse("#FF8800");

        var app = new App();

        // WPF follows the theme chosen in Windows
        var themed = app.RequestedTheme == AppTheme.Dark ? Colors.White : Colors.Gray;
        var screen = new Screen();
        var model = new Model();
        screen.BindingContext = model;
        foreach (var child in screen.Views)
            child.BindingContext = model;

        var title = screen.TitleLabel;
        Check("static", screen.RowSpacing, 7.0);
        Check("padding", screen.Padding.Left, 8.0);
        Check("columns", screen.ColumnDefinitions.Count, 3);
        Check("grid column", Grid.GetColumn(title), 2);
        Check("string format", title.Text, "100 km/h");
        Check("resource", screen.GreetingLabel.Text, "Hello from resources");
        Check("on platform", screen.NestedLabel.TranslationX, 3.0);
        Check("reference", screen.MirrorLabel.Text, "100 km/h");
        Check("relative source", screen.MirrorLabel.IsVisible, true);

        model.Speed = 120;
        Check("update", title.Text, "120 km/h");
        Check("reference update", screen.MirrorLabel.Text, "120 km/h");

        Check("plain property on", title.IsVisible, true);
        model.Ready = false;
        Check("plain property off", title.IsVisible, false);
        title.IsVisible = true;
        model.Ready = false;
        Check("plain property after code wrote it", title.IsVisible, false);

        Check("enabled unless told otherwise", screen.AlwaysLabel.Text, "True");
        Check("disabled takes no input", screen.SubmitLabel.InputTransparent, true);
        Check("trigger on disabled", screen.SubmitLabel.Opacity, 0.4);
        model.Ready = true;
        Check("enabled takes input", screen.SubmitLabel.InputTransparent, false);
        Check("trigger off when enabled", screen.SubmitLabel.Opacity, 1.0);

        Check("style on a derived control", screen.RichLabel.TextColor, themed);

        Check("trigger style", title.TextColor, accent);
        Check("explicit value beats style", title.FontSize, 14.0);
        model.States = ["Disabled"];
        Check("later trigger wins", title.TextColor, themed);
        Check("second setter", title.Opacity, 0.5);
        model.States = ["Other"];
        Check("falls back to the first trigger", title.TextColor, accent);
        Check("value without triggers is back", title.Opacity, 1.0);

        Check("null in the path", screen.NestedLabel.Text ?? "", "");
        model.Car = new Car { Name = "Lada" };
        Check("path", screen.NestedLabel.Text, "Lada");
        model.Car.Name = "Volga";
        Check("path end", screen.NestedLabel.Text, "Volga");

        Check("to slider", screen.LevelSlider.End, 5.0);
        screen.LevelSlider.End = 9;
        Check("two-way by default", model.Level, 9.0);

        var cell = (SkiaLabel)screen.Cars.ItemTemplate.CreateContent();
        cell.BindingContext = model.Items[0];
        Check("template", cell.Text, "First");

        screen.TapShape.Tap();
        Thread.Sleep(200);
        Check("tap runs the command", model.Taps, 1);
        Check("a command makes a button", screen.TapShape.AccessibilityCanInteract, true);
        Check("no command, no button", screen.TitleLabel.AccessibilityCanInteract, false);

        Console.WriteLine(_failed == 0 ? "all passed" : $"{_failed} failed");
        return _failed;
    }
}

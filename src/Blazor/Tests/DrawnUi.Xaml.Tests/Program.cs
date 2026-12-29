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

    int _taps;

    public int Taps => _taps;

    public System.Windows.Input.ICommand CommandTap => field ??= new System.Windows.Input.Command(() => Interlocked.Increment(ref _taps)); // no UI thread without a window: two taps may count at once

    public string DoubleTaps { get; private set; } = "";

    public System.Windows.Input.ICommand CommandDoubleTap => field ??= new System.Windows.Input.Command(parameter => DoubleTaps += parameter);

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
    public void Tap()
    {
        var touch = new AppoMobi.Gestures.TouchActionEventArgs(1, AppoMobi.Gestures.TouchActionType.Released, new System.Drawing.PointF(20, 20), null, 1f)
        {
            Timestamp = DateTime.UtcNow
        };
        SendTapped(this, new SkiaGesturesParameters { Type = AppoMobi.Gestures.TouchActionResult.Tapped, Event = touch }, GestureEventProcessingInfo.Empty, false);
    }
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

public partial class Live : SkiaLayout
{
    public Live() => InitializeComponent();

    public SkiaLabel this[string name] => name switch
    {
        nameof(Theme) => Theme,
        nameof(Resource) => Resource,
        nameof(Styled) => Styled,
        nameof(StyledOwn) => StyledOwn,
        nameof(StyledChild) => StyledChild,
        nameof(States) => States,
        nameof(StatesTwin) => StatesTwin,
        nameof(Own) => Own,
        nameof(Ancestor) => Ancestor,
        nameof(Second) => Second,
        nameof(Context) => Context,
        nameof(Dim) => Dim,
        nameof(StyleLast) => StyleLast,
        nameof(Scoped) => Scoped,
        nameof(ScopedOwn) => ScopedOwn,
        nameof(ScopedNamed) => ScopedNamed,
        nameof(ScopedDerived) => ScopedDerived,
        nameof(Nearest) => Nearest,
        nameof(Inline) => Inline,
        nameof(DimChild) => DimChild,
        nameof(LocalLabel) => LocalLabel,
        _ => Triggered
    };

    public SkiaLayout Inner => Panel;

    public SkiaShape Shape => ScopedShape;

    public SkiaLayout[] Lists => [ScopedList, ScopedInline];

    public SkiaLayout WithResources => Local;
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

    static void LiveValues(App app)
    {
        var page = Color.Parse("#101010");
        app.UserAppTheme = AppTheme.Light;
        var live = new Live();
        var model = new Model();

        void Share(SkiaLayout layout)
        {
            layout.BindingContext = model;
            foreach (var child in layout.Views)
            {
                child.BindingContext = model;
                if (child is SkiaLayout inner)
                    Share(inner);
            }
        }

        Share(live);

        Check("theme", live["Theme"].TextColor, Colors.Red);
        Check("theme in a style", live["Styled"].TextColor, Colors.Red);
        Check("theme in a trigger", live["Triggered"].TextColor, Colors.Red);
        app.UserAppTheme = AppTheme.Dark;
        Check("theme live", live["Theme"].TextColor, Colors.Blue);
        Check("theme live in a style", live["Styled"].TextColor, Colors.Blue);
        Check("theme live in a trigger", live["Triggered"].TextColor, Colors.Blue);
        Check("own value beats the style's theme", live["StyledOwn"].TextColor, Colors.White);
        Check("derived style beats the base theme", live["StyledChild"].TextColor, Colors.Green);

        Check("dynamic resource", live["Resource"].TextColor, page);
        Check("dynamic resource on the root", live.BackgroundColor, page);
        Check("dynamic resource in a style", live["Styled"].BackgroundColor, page);
        app.Resources["Page"] = Colors.Pink;
        Check("dynamic resource live", live["Resource"].TextColor, Colors.Pink);
        Check("dynamic resource live in a style", live["Styled"].BackgroundColor, Colors.Pink);
        Check("dynamic resource live in a state", live["States"].TextColor, Colors.Pink);
        app.Resources.Remove("Page");
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            ["Page"] = Colors.Orange,
            ["Missing"] = "found",
        });
        Check("merged dictionary live", live["Resource"].TextColor, Colors.Orange);
        Check("resource that came later", live["Resource"].Text, "found");

        Check("binding in a style", live["Styled"].Text, "100");
        model.Speed = 7;
        Check("binding in a style live", live["Styled"].Text, "7");
        model.Speed = 8;
        Check("binding in a style again", live["Styled"].Text, "8");
        Check("own value beats the style's binding", live["StyledOwn"].Text, "own");
        Check("binding in a trigger live", live["Triggered"].Text, "8");
        Check("binding of a base style", live["StyledChild"].Text, "8");

        Check("state trigger over the own value", live["States"].TextColor, Colors.Orange);
        model.Speed = 7;
        model.Ready = false;
        Check("plain property from a style's binding", live["Styled"].IsVisible, false);
        Check("trigger left, own value back", live["Triggered"].TextColor, Colors.White);
        Check("trigger left, own text back", live["Triggered"].Text, "a");
        Check("compare state trigger", live["States"].TextColor, Colors.Yellow);
        model.Speed = 9;
        Check("no state, own value back", live["States"].TextColor, Colors.White);

        Check("normal state", live["States"].Opacity, 0.9);
        PlainProperties.SetIsEnabled(live["States"], false);
        Check("disabled state from a style", live["States"].Opacity, 0.3);
        Check("each control has its own state", live["StatesTwin"].Opacity, 0.9);
        PlainProperties.SetIsEnabled(live["States"], true);
        Check("normal state again", live["States"].Opacity, 0.9);

        Check("own normal state", live["Own"].FontSize, 20.0);
        Check("go to a state", VisualStateManager.GoToState(live["Own"], "Selected"), true);
        Check("state value", live["Own"].Opacity, 0.2);
        Check("binding in a state", live["Own"].Text, "9!");
        model.Speed = 10;
        Check("binding in a state live", live["Own"].Text, "10!");
        Check("unknown state", VisualStateManager.GoToState(live["Own"], "Nope"), false);
        VisualStateManager.GoToState(live["Own"], "Normal");
        Check("left the state", live["Own"].Opacity, 0.8);
        Check("left the state's binding", live["Own"].Text, "s");

        Check("ancestor", live["Ancestor"].Text, "panel");
        Check("second ancestor", live["Second"].Text, "root");
        Check("ancestor's context", live["Context"].Text, "10");
        model.Speed = 11;
        Check("ancestor's context live", live["Context"].Text, "11");
        var other = new SkiaLayout
        {
            Tag = "other",
        };
        live.RemoveSubView(live.Inner);
        other.AddSubView(live.Inner);
        Check("ancestor followed after a move", live["Second"].Text, "other");

        Check("static resource of a control", live["LocalLabel"].FontSize, 9.0);
        Check("dynamic resource of a control", live["LocalLabel"].TextColor, Color.Parse("#800080"));
        PlainProperties.GetResources(live.WithResources)["Page"] = Colors.Pink;
        Check("dynamic resource of a control live", live["LocalLabel"].TextColor, Colors.Pink);
        var moved = live["LocalLabel"];
        live.WithResources.RemoveSubView(moved);
        live.AddSubView(moved);
        Check("moved out, the app's resource", moved.TextColor, Colors.Orange);

        Check("style without a key in a control", live["Scoped"].FontSize, 31.0);
        Check("its dynamic resource", live["Scoped"].TextColor, Colors.Orange);
        Check("own value beats it", live["ScopedOwn"].FontSize, 12.0);
        Check("a named style replaces it", live["ScopedNamed"].FontSize == 31.0, false);
        Check("derived type left out", live["ScopedDerived"].FontSize == 31.0, false);
        Check("derived type asked for", live.Shape.Opacity, 0.7);
        Check("the nearest wins", live["Nearest"].FontSize, 41.0);
        Check("own value beats a style written after it", live["StyleLast"].FontSize, 12.0);
        Check("nothing leaks out", live["Theme"].FontSize == 31.0, false);
        foreach (var list in live.Lists)
            Check("in a template", ((SkiaLabel)list.ItemTemplate.CreateContent()).FontSize, 31.0);

        var dim = live["Dim"];
        var dimChild = live["DimChild"];
        Check("trigger in a style waits", dim.Opacity, 1.0);
        PlainProperties.SetIsEnabled(dim, false);
        PlainProperties.SetIsEnabled(dimChild, false);
        Check("trigger in a style", dim.Opacity, 0.4);
        Check("trigger of the base style", dimChild.Opacity, 0.4);
        model.Ready = true;
        Check("trigger of the derived style", dimChild.TextColor, Colors.Orange);
        model.Ready = false;
        Check("trigger of the derived style left", dimChild.TextColor, Colors.White);
        Check("trigger in a style written in place", live["Inline"].Opacity, 0.6);
        dim.Style = (Style)app.Resources["Themed"];
        Check("triggers leave with their style", dim.Opacity, 1.0);

        var label = live["Styled"];
        model.Ready = true;
        label.Style = (Style)app.Resources["ThemedChild"];
        app.UserAppTheme = AppTheme.Light;
        Check("the old style's theme stopped", label.TextColor, Colors.Green);
        label.Style = (Style)app.Resources["Themed"];
        Check("and is back with the style", label.TextColor, Colors.Red);
        label.TextColor = Colors.Black;
        app.UserAppTheme = AppTheme.Dark;
        Check("a value set in code stays", label.TextColor, Colors.Black);

        Check("closed screens are freed", Freed(), true);
        app.UserAppTheme = AppTheme.Unspecified;
    }

    static bool Freed()
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference Make() => new(new Live());

        var screen = Make();
        for (var i = 0; i < 5 && screen.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        return !screen.IsAlive;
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
        Check("one tap is no double tap", model.DoubleTaps, "");

        screen.TapShape.Tap();
        screen.TapShape.Tap();
        Thread.Sleep(200);
        Check("every tap runs the tap command", model.Taps, 3);
        Check("a double tap runs once, with its parameter", model.DoubleTaps, "two");
        Check("a command makes a button", screen.TapShape.AccessibilityCanInteract, true);
        Check("no command, no button", screen.TitleLabel.AccessibilityCanInteract, false);

        LiveValues(app);

        Console.WriteLine(_failed == 0 ? "all passed" : $"{_failed} failed");
        return _failed;
    }
}

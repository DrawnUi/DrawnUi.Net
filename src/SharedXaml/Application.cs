using DrawnUi.Controls;
using DrawnUi.Draw;

namespace DrawnUi.Xaml;

public enum AppTheme
{
    Unspecified,
    Light,
    Dark
}

public sealed class AppThemeChangedEventArgs(AppTheme requestedTheme) : EventArgs
{
    public AppTheme RequestedTheme { get; } = requestedTheme;
}

public interface IDispatcher
{
    bool Dispatch(Action action);

    bool DispatchDelayed(TimeSpan delay, Action action);
}

sealed class Dispatcher : IDispatcher
{
    public static Dispatcher Current { get; } = new();

    public bool Dispatch(Action action)
    {
        MainThread.BeginInvokeOnMainThread(action);
        return true;
    }

    public bool DispatchDelayed(TimeSpan delay, Action action)
    {
        _ = Run();
        return true;

        async Task Run()
        {
            await Task.Delay(delay);
            Dispatch(action);
        }
    }
}

public interface IActivationState;

/// <summary>The browser tab or the app's window: one window whose page is the drawn shell.</summary>
public class Window(Application app)
{
    public SkiaShell Page => app.MainPage;
}

/// <summary>What App.xaml derives from: resources, theme, the shell and the life of the app.</summary>
public class Application : BindableObject
{
    SkiaShell _mainPage;

    public Application()
    {
        Current = this;
        _resources.MakeAppWide();
        Windows = [new Window(this)];
    }

    public static Application Current { get; set; }

    ResourceDictionary _resources = new();

    public ResourceDictionary Resources
    {
        get => _resources;
        set
        {
            _resources = value;
            value?.MakeAppWide();
            DynamicResource.Changed(null);
        }
    }

    internal static Watchers ThemeFollowers { get; } = new();

    AppTheme _userAppTheme = AppTheme.Unspecified;

    /// <summary>The theme the app chose itself; Unspecified follows the host. Every AppThemeBinding follows it live.</summary>
    public AppTheme UserAppTheme
    {
        get => _userAppTheme;
        set
        {
            var old = RequestedTheme;
            _userAppTheme = value;
            OnPropertyChanged();
            ReportTheme(old);
        }
    }

    public AppTheme RequestedTheme => UserAppTheme == AppTheme.Unspecified ? HostTheme : UserAppTheme;

    /// <summary>Raised after the theme changed, with the new one.</summary>
    public event EventHandler<AppThemeChangedEventArgs> RequestedThemeChanged;

    void ReportTheme(AppTheme old)
    {
        if (RequestedTheme == old)
            return;

        OnPropertyChanged(nameof(RequestedTheme));
        ThemeFollowers.Notify();
        RequestedThemeChanged?.Invoke(this, new AppThemeChangedEventArgs(RequestedTheme));
    }

#if WINUI

    // read here, on the UI thread: a cell made on another thread asks for it too
    AppTheme HostTheme { get; } = Microsoft.UI.Xaml.Application.Current?.RequestedTheme == Microsoft.UI.Xaml.ApplicationTheme.Dark
        ? AppTheme.Dark
        : AppTheme.Light;

#elif WPF

    // WPF names no theme of its own: the app theme chosen in Windows, as the canvas reads it
    AppTheme HostTheme { get; set; } = ReadHostTheme();

    static AppTheme ReadHostTheme() => DrawnUi.Views.DrawnView.ReadWindowsSystemTheme() == DrawnUi.Views.SystemTheme.Dark
        ? AppTheme.Dark
        : AppTheme.Light;

    // raised by Windows on a thread of its own
    static void OnWindowsSettingsChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        var theme = ReadHostTheme();
        if (Current is not { } app || app.HostTheme == theme)
            return;

        app.Dispatcher.Dispatch(() =>
        {
            var old = app.RequestedTheme;
            app.HostTheme = theme;
            app.ReportTheme(old);
        });
    }

    static Application() => Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnWindowsSettingsChanged;

#else

    const AppTheme HostTheme = AppTheme.Light;

#endif

    public IReadOnlyList<Window> Windows { get; }

    public IDispatcher Dispatcher => DrawnUi.Xaml.Dispatcher.Current;

    /// <summary>The page hosting the canvas shows this shell.</summary>
    public SkiaShell MainPage
    {
        get => _mainPage;
        set
        {
            if (_mainPage == value)
                return;

            _mainPage = value;
            OnPropertyChanged();
            MainPageChanged?.Invoke(this, value);
        }
    }

    public event EventHandler<SkiaShell> MainPageChanged;

    protected virtual Window CreateWindow(IActivationState activationState) => Windows[0];

    protected virtual void OnStart()
    {
    }

    protected virtual void OnSleep()
    {
    }

    protected virtual void OnResume()
    {
    }

    /// <summary>Called by the host once the canvas is on the page, then when the tab is hidden and shown again.</summary>
    public void SendStart()
    {
        CreateWindow(null);
        OnStart();
    }

    public void SendSleep() => OnSleep();

    public void SendResume() => OnResume();
}

public static class WindowExtensions
{
    extension(DrawnUi.Views.DrawnView view)
    {
        public Window Window => Application.Current?.Windows[0];
    }
}

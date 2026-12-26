using DrawnUi.Controls;
using DrawnUi.Draw;

namespace DrawnUi.Xaml;

public enum AppTheme
{
    Unspecified,
    Light,
    Dark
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
        Windows = [new Window(this)];
    }

    public static Application Current { get; set; }

    public ResourceDictionary Resources { get; set; } = new();

    // ponytail: read once by each AppThemeBinding when it is applied; raise a change here when an app switches theme live
    public AppTheme UserAppTheme { get; set; } = AppTheme.Unspecified;

    public AppTheme RequestedTheme => UserAppTheme == AppTheme.Unspecified ? HostTheme : UserAppTheme;

#if WINUI

    // read here, on the UI thread: a cell made on another thread asks for it too
    AppTheme HostTheme { get; } = Microsoft.UI.Xaml.Application.Current?.RequestedTheme == Microsoft.UI.Xaml.ApplicationTheme.Dark
        ? AppTheme.Dark
        : AppTheme.Light;

#elif WPF

    // WPF names no theme of its own: the app theme chosen in Windows, as the canvas reads it
    AppTheme HostTheme { get; } = DrawnUi.Views.DrawnView.ReadWindowsSystemTheme() == DrawnUi.Views.SystemTheme.Dark
        ? AppTheme.Dark
        : AppTheme.Light;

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

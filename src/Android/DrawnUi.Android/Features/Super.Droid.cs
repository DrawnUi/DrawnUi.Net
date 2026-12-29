using Android.Content;
using Microsoft.Extensions.Logging;

namespace DrawnUi.Draw;

public partial class Super
{
    /// <summary>
    /// Opens <paramref name="link"/> in the browser, or in the app registered for its scheme. An empty link does nothing.
    /// </summary>
    public static void OpenLink(string link)
    {
        if (string.IsNullOrEmpty(link))
            return;

        try
        {
            var intent = new Intent(Intent.ActionView, Android.Net.Uri.Parse(link));
            intent.AddFlags(ActivityFlags.NewTask);
            Android.App.Application.Context.StartActivity(intent);
        }
        catch (ActivityNotFoundException)
        {
            Log($"No app opens this link: {link}", LogLevel.Error);
        }
    }

    internal static void StartKeyboardTracking(Android.App.Activity activity) => TrackKeyboard(activity);

    internal static void SetRefreshRate(float rate) => RefreshRate = rate;

    private static ThermalStateService? _thermalService;

    internal static void StartThermalTracking()
    {
        _thermalService = new ThermalStateService();
        OnThermalStateChanged(_thermalService.CurrentState);
        _thermalService.StateChanged += OnThermalStateChanged;
    }

    // OnNativeAppPaused / OnNativeAppResumed at the same moments as on the MAUI head
    internal static void StartAppStateTracking(Context context) =>
        (context.ApplicationContext as Android.App.Application)?.RegisterActivityLifecycleCallbacks(new AppState());

    private sealed class AppState : Java.Lang.Object, Android.App.Application.IActivityLifecycleCallbacks
    {
        public void OnActivityResumed(Android.App.Activity activity) => OnWentForeground();

        public void OnActivityPaused(Android.App.Activity activity) => OnWentBackground();

        public void OnActivityCreated(Android.App.Activity activity, Android.OS.Bundle? savedInstanceState)
        {
        }

        public void OnActivityStarted(Android.App.Activity activity)
        {
        }

        public void OnActivityStopped(Android.App.Activity activity)
        {
        }

        public void OnActivitySaveInstanceState(Android.App.Activity activity, Android.OS.Bundle outState)
        {
        }

        public void OnActivityDestroyed(Android.App.Activity activity)
        {
        }
    }
}

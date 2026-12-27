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
}

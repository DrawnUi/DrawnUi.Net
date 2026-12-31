global using System.Collections.Specialized;
global using System.ComponentModel;
global using System.Numerics;
global using System.Runtime.CompilerServices;
global using System.Runtime.InteropServices;
global using System.Text;
global using System.Windows.Input;
global using Microsoft.Maui.ApplicationModel;
global using AppoMobi.Gestures;
global using AppoMobi.Gestures;
global using Microsoft.Maui;
global using AppoMobi.Specials;
global using DrawnUi.Draw;
global using DrawnUi.Extensions;
global using DrawnUi.Infrastructure;
global using DrawnUi.Infrastructure.Models;
global using DrawnUi.Models;
global using DrawnUi.Views;
global using SkiaSharp.Views.Maui;
global using SkiaSharp.Views.Maui.Controls;
global using Microsoft.Maui.Controls;
global using Microsoft.Maui.Devices;
global using Microsoft.Maui.Graphics;
global using PointF = System.Drawing.PointF;

using Microsoft.Extensions.Logging;

[assembly: XmlnsDefinition("http://schemas.appomobi.com/drawnUi/2023/draw",
    "DrawnUi.Draw")]

[assembly: XmlnsDefinition("http://schemas.appomobi.com/drawnUi/2023/draw",
    "DrawnUi.Controls")]

[assembly: XmlnsDefinition("http://schemas.appomobi.com/drawnUi/2023/draw",
    "DrawnUi.Views")]


namespace DrawnUi.Draw
{
    public partial class Super
    {
        static Super()
        {
            HotReloadService.UpdateApplicationEvent += OnHotReload;
        }

        /// <summary>
        /// Raised once after every hot reload code update (under a debugger or dotnet watch), debounced by 1 s
        /// </summary>
        public static event Action<Type[]?>? HotReload;


        private static void OnHotReload(Type[] obj)
        {
            HotReload?.Invoke(obj);
        }

        public static Color ColorAccent { get; set; } = Colors.Red;

        public static Color ColorPrimary { get; set; } = Colors.Gray;

        public static IApplication App { get; set; }

        /// <summary>
        /// Display xaml page creation exception
        /// </summary>
        /// <param name="view"></param>
        /// <param name="e"></param>
        public static void DisplayException(VisualElement view, Exception e)
        {
            Trace.WriteLine(e);

            if (view == null)
                throw e;

            if (view is SkiaControl skia)
            {
                var scroll = new SkiaScroll()
                {
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill,
                    Content = new SkiaLabel
                    {
                        Margin = new Thickness(32),
                        TextColor = Colors.Red,
                        Text = $"{e}"
                    }
                };

                if (skia is ContentLayout content)
                {
                    content.Content = scroll;
                }
                else
                {
                    skia.AddSubView(scroll);
                }
            }
            else
            {

                var scroll = new ScrollView()
                {
                    Content = new Label
                    {
                        Margin = new Thickness(32),
                        TextColor = Colors.Red,
                        Text = $"{e}"
                    }
                };

                if (view is ContentPage page)
                {
                    page.Content = scroll;
                }
                else
                if (view is ContentView contentView)
                {
                    contentView.Content = scroll;
                }
                else
                if (view is Grid grid)
                {
                    grid.BackgroundColor = Colors.Red;
                }
                else
                if (view is StackLayout stack)
                {
                    stack.Children.Add(scroll);
                }
                else
                {
                    throw e;
                }
            }

        }

        /// <summary>
        /// Logs a message. By convention, string-only calls are Warning level.
        /// </summary>
        public static void Log(string message, LogLevel logLevel = LogLevel.Warning, [CallerMemberName] string caller = null)
        {
            if (DrawnExtensions.StartupSettings != null)
            {
                DrawnExtensions.StartupSettings.Logger?.Log(logLevel, message);
            }

    #if WINDOWS
            Trace.WriteLine(message);
    #else
            Console.WriteLine(message);
    #endif
        }

        /// <summary>
        /// Logs a message at the specified level.
        /// </summary>
        public static void Log(LogLevel level, string message, [CallerMemberName] string caller = null)
        {
            Log(message, level, caller);
        }


        public static IServiceProvider Services
        {
            get
            {
                var services = AppContext?.Services;
                if (services == null)
                {
                    services =
#if WINDOWS10_0_17763_0_OR_GREATER
            MauiWinUIApplication.Current.Services;
#elif ANDROID
            MauiApplication.Current.Services;
#elif IOS || MACCATALYST
            MauiUIApplicationDelegate.Current.Services;
#else
                        null;
#endif
                }
                return services;
            }
        }

        public static IMauiContext AppContext => Application.Current?.FindMauiContext();

#if WINDOWS

    // Win32 API constants and functions
    private const int GWL_STYLE = -16;
    private const int WS_THICKFRAME = 0x00040000;

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    public static void MakeWindowNonResizable(IntPtr hWnd)
    {
        // Get the current window style
        IntPtr style = GetWindowLongPtr(hWnd, GWL_STYLE);

        // Remove the resize border (thick frame) from the style
        style = new IntPtr(style.ToInt64() & ~WS_THICKFRAME);

        // Set the modified style
        SetWindowLongPtr(hWnd, GWL_STYLE, style);
    }

#endif

        /// <summary>
        /// For desktop platforms, will resize app window and eventually lock it from being resized.
        /// </summary>
        /// <param name="window"></param>
        /// <param name="width"></param>
        /// <param name="height"></param>
        /// <param name="isFixed"></param>
        public static void ResizeWindow(Window window, int width, int height, bool isFixed)
        {
            if (window == null)
                return;

            var disp = DeviceDisplay.Current.MainDisplayInfo;
            var screenWidth = disp.Width / disp.Density;
            var screenHeight = disp.Height / disp.Density;

#if MACCATALYST

            // MAUI reports the screen in the desktop's points, the window's size is in the app's own.
            screenWidth /= MacDesktopPoints;
            screenHeight /= MacDesktopPoints;

#endif

            // The asked size, but never larger than the screen: a window wider or taller than the screen opened with
            // its edges off it. The margins keep it clear of the menu bar and the dock / taskbar.
            // ponytail: margins instead of the screen's work area, which MAUI does not report; read the platform's
            // visible area if a head needs it exact.
            double w = width, h = height;
            if (screenWidth > 0 && screenHeight > 0)
            {
                w = Math.Min(w, screenWidth * 0.94);
                h = Math.Min(h, screenHeight * 0.86);
            }

#if MACCATALYST

            // MAUI ignores Width, Height, X and Y of a window on Mac Catalyst: the scene moves and sizes it.
            ResizeMacWindow(window, w, h, screenWidth, screenHeight, isFixed);

#else

            window.Width = w;
            window.Height = h;
            // centered on the screen with the size it gets now (the old size was used before)
            window.X = Math.Max(0, (screenWidth - w) / 2.0);
            window.Y = Math.Max(0, (screenHeight - h) / 2.0);

#endif

#if WINDOWS

        if (isFixed)
        {
            var platformWindow = window.Handler?.PlatformView as Microsoft.Maui.MauiWinUIWindow;
            var hWnd = platformWindow.WindowHandle;
            MakeWindowNonResizable(hWnd);
        }

#endif

        }


#if MACCATALYST

        /// <summary>One point of the app in points of the Mac's desktop: an app with the iPad look is drawn at 77 %.</summary>
        static double MacDesktopPoints =>
            UIKit.UIDevice.CurrentDevice.UserInterfaceIdiom == UIKit.UIUserInterfaceIdiom.Mac ? 1.0 : 0.77;

        static void ResizeMacWindow(Window window, double width, double height, double screenWidth, double screenHeight, bool isFixed)
        {
            var scene = (window.Handler?.PlatformView as UIKit.UIWindow)?.WindowScene;
            if (scene == null)
                return;

            if (scene.SizeRestrictions is { } limits)
            {
                var min = limits.MinimumSize;
                limits.MinimumSize = isFixed
                    ? new CoreGraphics.CGSize(width, height)
                    : new CoreGraphics.CGSize(Math.Min(min.Width, width), Math.Min(min.Height, height));
                if (isFixed)
                    limits.MaximumSize = new CoreGraphics.CGSize(width, height);
            }

            if (!OperatingSystem.IsMacCatalystVersionAtLeast(16))
                return;

            var points = MacDesktopPoints; // the frame is in the desktop's points
            var frame = new CoreGraphics.CGRect(
                Math.Max(0, (screenWidth - width) / 2.0) * points,
                Math.Max(0, (screenHeight - height) / 2.0) * points,
                width * points,
                height * points);
            scene.RequestGeometryUpdate(new UIKit.UIWindowSceneGeometryPreferencesMac(frame),
                error => Super.Log($"The window keeps its size: {error.LocalizedDescription}"));
        }

#endif

        #region SCREENSHOT




        #endregion

    }
}

using DrawnUi.Extensions;
using DrawnUi.Views;
using LightNavigation;

namespace Sandbox.Views
{
    /// <summary>
    /// A Sandbox page. LightNavigation tells it when it leaves the navigation stack for good (<see cref="OnRemoved"/>),
    /// not when another page only covers it: then it is disposed with everything it shows, its canvas included (GPU
    /// context, caches, surfaces). MAUI never disposes a page or its canvas by itself.
    /// </summary>
    public class BasePageCodeBehind : BasePageReloadable, INavigationAware
    {
        /// <summary>
        /// Android draws the page under the navigation bar (MAUI 10, also on Android 11): the page keeps that strip
        /// free, so nothing at the bottom is cut. Bottom chrome inside a page adds the inset on iOS only.
        /// </summary>
        protected override void OnAppearing()
        {
            base.OnAppearing();
#if ANDROID
            Super.InsetsChanged -= OnInsetsChanged;
            Super.InsetsChanged += OnInsetsChanged;
            ApplyBottomInset();
#endif
        }

        protected override void OnDisappearing()
        {
            base.OnDisappearing();
#if ANDROID
            Super.InsetsChanged -= OnInsetsChanged;
#endif
        }

#if ANDROID
        void OnInsetsChanged(object sender, EventArgs e) => MainThread.BeginInvokeOnMainThread(ApplyBottomInset);

        void ApplyBottomInset() => Padding = new Thickness(0, 0, 0, Super.Screen.BottomInset);
#endif

        public void OnRemoved()
        {
#if ANDROID
            Super.InsetsChanged -= OnInsetsChanged;
#endif
            Dispose();
            MainThread.BeginInvokeOnMainThread(() =>
            {
                BindingContext = null;
                Handler?.DisconnectHandler();
                Content?.DisposeControlAndChildren();
                Content = null;
            });
        }

        public void OnTopmost()
        {
        }

        public void OnCovered()
        {
        }

        public void OnPopping()
        {
        }

        public void OnPushing()
        {
        }
    }
}

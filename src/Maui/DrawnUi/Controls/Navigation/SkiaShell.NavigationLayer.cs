using System.Collections.ObjectModel;

namespace DrawnUi.Controls;

public partial class SkiaShell
{
    public class NavigationLayer<T> where T : SkiaControl
    {

        /// <summary>
        /// if isModel is true than will try to freeze background before showing. otherwise will be just an overlay like toast etc.
        /// </summary>
        /// <param name="shell"></param>
        /// <param name="isModal"></param>
        public NavigationLayer(SkiaShell shell, bool freezeLayout)
        {
            _shell = shell;
            _freezeLayout = freezeLayout;
        }

        public ObservableCollection<T> NavigationStack = new ObservableCollection<T>();

        protected readonly SkiaShell _shell;

        private readonly bool _freezeLayout;

        public virtual async Task Open(T control, bool animated)
        {
            if (_freezeLayout)
            {
                await _shell.FreezeRootLayout(control,
                    animated,
                    SkiaShell.PopupBackgroundColor, SkiaShell.PopupsBackgroundBlur);
            }
            try
            {
                if (control is IVisibilityAware aware)
                {
                    aware.OnAppearing();
                }

                _shell.ShellLayout.AddSubView(control);

                NavigationStack.Add(control);
            }
            catch (Exception e)
            {
                Trace.WriteLine(e);
            }

        }

        public virtual void OnOpened(T control)
        {
            if (control is IVisibilityAware aware)
            {
                aware.OnAppearing();
            }
        }

        public async Task Close(T control, bool animated)
        {
            try
            {
                if (control is IVisibilityAware aware)
                {
                    aware.OnDisappearing();
                }

                control.IsVisible = false; //instantly stop animators

                NavigationStack.Remove(control);

                control?.SetParent(null);

                // OnRemoved once, after the layout is given back and before the delayed dispose, whichever ends first
                var removed = 0;
                void SendRemoved()
                {
                    if (Interlocked.Exchange(ref removed, 1) == 0)
                        RemovedTarget(control).SendOnRemoved();
                }

                Tasks.StartDelayed(TimeSpan.FromMilliseconds(1500), () =>
                {
                    SendRemoved();
                    control?.DisposeObject();
                });

                if (_freezeLayout || _shell.FrozenLayers.ContainsKey(control))
                {
                    await _shell.UnfreezeRootLayout(control, animated);
                }

                SendRemoved();
            }
            catch (Exception e)
            {
                Super.Log(e);
            }
        }

        /// <summary>
        /// The view the app pushed: a popup's content, not the wrapper the shell made around it.
        /// </summary>
        static SkiaControl RemovedTarget(T control)
        {
            return control is PopupWrapper wrapper && wrapper.Content != null ? wrapper.Content : control;
        }

        public async Task Close(bool animated)
        {
            var topmost = NavigationStack.LastOrDefault();
            if (topmost != null)
            {
                await Close(topmost, animated);
            }
        }

        public async Task CloseAll()
        {
            try
            {
                foreach (var control in NavigationStack)
                {
                    control.IsVisible = false;
                    if (control is IVisibilityAware aware)
                    {
                        aware.OnDisappearing();
                    }
                }
                var closed = NavigationStack.ToList();
                NavigationStack.Clear();
                foreach (var control in closed)
                {
                    RemovedTarget(control).SendOnRemoved();
                }

                //App.Current.Layout.Update();
            }
            catch (Exception e)
            {
                Trace.WriteLine(e);
                //App.Current.ToastShortMessage(ResStrings.Error);
            }

        }


    }
}

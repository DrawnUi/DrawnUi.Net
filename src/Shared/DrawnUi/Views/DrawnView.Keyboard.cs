namespace DrawnUi.Views
{
    public partial class DrawnView
    {
        /// <summary>
        /// Points of this canvas, measured up from its bottom edge, that the on-screen keyboard covers (0 when none):
        /// where this canvas is on screen against <see cref="Super.KeyboardTop"/>.
        /// </summary>
        public double KeyboardCovered { get; private set; }

        /// <summary>Follows <see cref="Super.KeyboardChanged"/> while this canvas is shown (its head calls it).</summary>
        internal void WatchKeyboard(bool watch)
        {
            FocusedItemChanged -= OnFocusedItemChangedForKeyboard;
            if (!watch)
            {
                KeyboardViews.Remove(this);
                return;
            }
            _ = KeyboardHooked;
            KeyboardViews.AddOrUpdate(this, null);
            FocusedItemChanged += OnFocusedItemChangedForKeyboard;
        }

        // Canvases that follow the keyboard, held weakly: the static Super.KeyboardChanged must not keep a canvas alive
        // that was never disconnected (a dropped page, a headless host).
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DrawnView, object> KeyboardViews = new();

        private static readonly bool KeyboardHooked = HookKeyboard();

        private static bool HookKeyboard()
        {
            Super.KeyboardChanged += (sender, e) =>
            {
                foreach (var pair in KeyboardViews)
                    pair.Key.OnKeyboardChanged(sender, e);
            };
            return true;
        }

        void OnKeyboardChanged(object sender, EventArgs e) => MainThread.BeginInvokeOnMainThread(ApplyKeyboard);

        void OnFocusedItemChangedForKeyboard(object sender, FocusedItemChangedArgs e)
        {
            if (!double.IsNaN(Super.KeyboardTop))
                MainThread.BeginInvokeOnMainThread(ApplyKeyboard);
        }

        /// <summary>
        /// After a frame: a canvas that changed size with the keyboard up (a phone turned) moved its fields, while the
        /// keyboard told its new edge before or after that, so the focused field is placed again.
        /// </summary>
        void CheckKeyboardAfterResize(SKSize size)
        {
            if (size == _keyboardCanvas)
                return;
            _keyboardCanvas = size;
            if (!double.IsNaN(Super.KeyboardTop) && KeyboardViews.TryGetValue(this, out _))
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    ApplyKeyboard();
                    _keyboardScroll?.AdaptToKeyboard(); // also when the covered height stayed the same
                });
            }
        }

        SKSize _keyboardCanvas;

        /// <summary>
        /// Measures the covered part and, when the focused editor sits in a scroll with
        /// <see cref="SkiaScroll.AdaptToKeyboardAuto"/>, hands that scroll the field and the covered height.
        /// </summary>
        void ApplyKeyboard()
        {
            var top = Super.KeyboardTop;
            double covered = 0;
            double room = 0;
            if (!double.IsNaN(top))
            {
                var bottom = GetBottomOnScreen();
                if (!double.IsNaN(bottom))
                {
                    covered = Math.Max(0, bottom - top);
                    // The canvas ends right at the keyboard: the system shrank the window for it (Android's
                    // AdjustResize). Nothing is covered, but the field can be below the new edge: one point of room
                    // has the scroll bring it in with its gap.
                    room = Math.Abs(bottom - top) < 1 ? 1 : covered;
                }
            }
            KeyboardCovered = covered;

            SkiaScroll scroll = null;
            if (room > 0 && FocusedChild is SkiaEditor { IsFocused: true } editor)
            {
                scroll = FindKeyboardScroll(editor);
                if (scroll != null)
                {
                    scroll.AdaptToKeyboardFor = editor;
                    scroll.AdaptToKeyboardSize = room;
                }
            }

            // keyboard up, no focused field (between two fields): the adapted scroll keeps its room
            if (room > 0 && scroll == null)
                return;

            // the keyboard closed, or the field moved to another scroll: the scroll this canvas adapted lets go
            if (_keyboardScroll != null && _keyboardScroll != scroll)
            {
                _keyboardScroll.AdaptToKeyboardFor = null;
                _keyboardScroll.AdaptToKeyboardSize = 0;
            }
            _keyboardScroll = scroll;
        }

        SkiaScroll _keyboardScroll;

        static SkiaScroll FindKeyboardScroll(SkiaControl control)
        {
            var parent = control.Parent;
            while (parent is SkiaControl p)
            {
                if (p is SkiaScroll scroll && scroll.AdaptToKeyboardAuto)
                    return scroll;
                parent = p.Parent;
            }
            return null;
        }

        /// <summary>
        /// Bottom edge of this canvas on screen, in points, in the coordinates of <see cref="Super.KeyboardTop"/>; NaN when
        /// it is not on screen. A web canvas gives its page rect against the browser's visual viewport.
        /// </summary>
        protected virtual double GetBottomOnScreen()
        {
#if ANDROID
            if (Handler?.PlatformView is Android.Views.View view && view.Height > 0)
            {
                var loc = new int[2];
                view.GetLocationOnScreen(loc);
                var density = view.Resources?.DisplayMetrics?.Density ?? 1f;
                return (loc[1] + view.Height) / density;
            }
#elif IOS
            if (Handler?.PlatformView is UIKit.UIView view && view.Window != null)
            {
                var r = view.ConvertRectToView(view.Bounds, null);
                return (double)(r.Y + r.Height);
            }
#elif DRAWNUI_ANDROID
            if (NativeHost is { IsAttachedToWindow: true, Height: > 0 } host)
            {
                var loc = new int[2];
                host.GetLocationOnScreen(loc);
                var density = host.Resources?.DisplayMetrics?.Density ?? 1f;
                return (loc[1] + host.Height) / density;
            }
#elif DRAWNUI_IOS
            if (NativeHost is { Window: not null } host)
            {
                var r = host.ConvertRectToView(host.Bounds, null);
                return (double)(r.Y + r.Height);
            }
#endif
            return double.NaN;
        }
    }
}

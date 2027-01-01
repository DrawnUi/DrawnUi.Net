namespace DrawnUi.Views
{
    public partial class DrawnView
    {
        #region Popup windows

        private PopupLayer _popupLayer;
        private int _popupNextId;
        private bool _popupKeysHooked;

        /// <summary>
        /// Shows <paramref name="content"/> over everything, opening from <paramref name="anchor"/> the way native menus
        /// do: at a point (where a right click was), or below a rect or a control (a dropdown), flipped to the other
        /// side where it does not fit. It closes with a press outside it, Escape, <see cref="ClosePopupWindow"/>, and
        /// with the options. Same API as DrawnUI for Rust's <c>Cx::open_popup_window</c>.
        /// </summary>
        /// <param name="content">What the popup shows, a menu for example. Sized to what it measures to, unless
        /// <see cref="PopupWindowOptions.Size"/> is set.</param>
        /// <param name="anchor">Where it opens from, in canvas points, or a control.</param>
        /// <param name="options">How it behaves; null for the defaults.</param>
        public PopupId OpenPopupWindow(SkiaControl content, PopupAnchor anchor, PopupWindowOptions options = null)
        {
            ArgumentNullException.ThrowIfNull(content);
            options ??= new PopupWindowOptions();

            if (_popupLayer == null || _popupLayer.IsDisposed || !Views.Contains(_popupLayer))
            {
                _popupLayer = new PopupLayer(this);
                AddSubView(_popupLayer);
            }

            var popup = new PopupWindow(new PopupId(++_popupNextId), content, anchor, options) { FocusRequestSerial = FocusRequestSerial };

            // opened from the keyboard (Enter on a focused control, Alt+F): the popup takes the keyboard focus, as
            // native menus do, and gives it back to what opened it when it closes
            if (!options.Passive && (KeyboardFocusNode != null || KeyboardManager.IsDispatchingKeyDown))
            {
                // back to the control it opens from (a menu title, a button); opened at a point (a context menu): to
                // where the keyboard was, unless that is inside a popup closing now (Left / Right in a menu bar)
                popup.ReturnFocus = NodeOf(anchor.Control)
                                    ?? (KeyboardFocusNode is SkiaControl keyboard && !_popupLayer.Contains(keyboard) ? keyboard : null);
                AccessibilityManager.RequestFocusInside(content);
            }

            _popupLayer.Open(popup);
            HookPopupKeys(true);

            if (!options.Passive)
            {
                lock (_lockHover)
                    ResetTooltipLocked(); // a menu opening closes the tooltip
            }

            Update();
            return popup.Id;
        }

        // the control itself, or the one it is a part of (the frame of a picker), which the keyboard can go back to
        private static SkiaControl NodeOf(SkiaControl control)
        {
            var node = control;
            while (node != null && !node.IsAccessibilityElement)
                node = node.Parent as SkiaControl;
            return node ?? control;
        }

        /// <summary>Closes the popup window (nothing when it is closed already).</summary>
        public void ClosePopupWindow(PopupId id)
        {
            _popupLayer?.Close(id);
            AfterPopupsChanged();
        }

        /// <summary>Closes every popup window.</summary>
        public void ClosePopupWindows()
        {
            _popupLayer?.CloseAll(passiveToo: true);
            AfterPopupsChanged();
        }

        /// <summary>
        /// The app's window stopped being the active window: its popup windows and its tooltip close, as native menus
        /// do. The desktop heads call it from their window's deactivation.
        /// </summary>
        public void OnWindowDeactivated()
        {
            ClosePopupWindows();
            CloseTooltipOnInput();
            SetWindowActive(false);
        }

        /// <summary>
        /// The app's window is being moved or resized, or its title bar was pressed: the popup windows and the tooltip
        /// close, as desktop menus do. Shown in windows of their own, they would stay behind where they opened. The
        /// desktop heads call it from their window's messages.
        /// </summary>
        public void OnWindowMoved()
        {
            if (_popupLayer?.HasInteractive == true || _popupLayer?.IsVisible == true)
                ClosePopupWindows();
            CloseTooltipOnInput();
        }

        /// <summary>
        /// The app's window became the active window again (it has the keyboard). The desktop heads call it from their
        /// window's activation.
        /// </summary>
        public void OnWindowActivated() => SetWindowActive(true);

        /// <summary>
        /// The app's window has the keyboard: true unless the head reported it inactive (another app is in front). A
        /// focused <see cref="SkiaEditor"/> hides its caret while it is false, as native text fields do.
        /// </summary>
        public bool IsWindowActive { get; private set; } = true;

        /// <summary>Raised when <see cref="IsWindowActive"/> changes, with the new value.</summary>
        public event EventHandler<bool> WindowActiveChanged;

        /// <summary>
        /// Sets <see cref="IsWindowActive"/> alone, without closing popup windows: for heads whose window losing the
        /// keyboard is not a deactivation (the browser tab or window losing focus).
        /// </summary>
        public void SetWindowActive(bool active)
        {
            if (IsWindowActive == active)
                return;
            IsWindowActive = active;
            WindowActiveChanged?.Invoke(this, active);
        }

        /// <summary>
        /// Heads call it for every input before routing it: the wheel outside the popup windows closes them (what
        /// they opened from is about to move). Done here, before the gesture owner of a scroll can take the wheel.
        /// </summary>
        public void PreviewInputForPopups(SkiaGesturesParameters args)
        {
            if (args.Type != TouchActionResult.Wheel || _popupLayer == null || !_popupLayer.HasInteractive)
                return;

            var location = args.Event.Location;
            if (_popupLayer.InsideInteractive(new SKPoint(location.X, location.Y)))
                return;

            _popupLayer.CloseAll(passiveToo: false);
            AfterPopupsChanged();
        }

        /// <summary>
        /// A popup window closed: picked, a press outside it, Escape, the wheel, the app's window deactivated or
        /// <see cref="ClosePopupWindow"/>. A menu bar uses it to unselect its title.
        /// </summary>
        public event EventHandler<PopupId> PopupWindowClosed;

        internal void RaisePopupWindowClosed(PopupId id) => PopupWindowClosed?.Invoke(this, id);

        /// <summary>
        /// Set by heads that show popup windows in windows of their own (WPF, MAUI Windows and OpenTK on Windows): they
        /// can go past the edge of the app window. Null: popups are drawn inside the canvas.
        /// </summary>
        public IPopupWindowHost PopupWindowHost { get; set; }

        /// <summary>The popup window is still open.</summary>
        public bool IsPopupWindowOpen(PopupId id) => _popupLayer?.IsOpen(id) == true;

        /// <summary>True while a popup window that takes input is open.</summary>
        public bool HasPopupWindows => _popupLayer?.HasInteractive == true;

        /// <summary>The content of the top popup window that takes input, null when none is open.</summary>
        public SkiaControl TopPopupWindow => _popupLayer?.TopInteractive;

        internal void AfterPopupsChanged()
        {
            if (_popupLayer == null || !_popupLayer.HasAny)
                HookPopupKeys(false);
            Update();
        }

        void HookPopupKeys(bool on)
        {
            if (on == _popupKeysHooked)
                return;

            _popupKeysHooked = on;
            if (on)
                KeyboardManager.CanvasKeyDown += OnPopupKeyDown;
            else
                KeyboardManager.CanvasKeyDown -= OnPopupKeyDown;
        }

        void OnPopupKeyDown(InputKey key)
        {
            // Escape closes the top popup window (native menus), before the app's KeyDown, which reports it handled
            if (key == InputKey.Escape && _popupLayer?.CloseTop() == true)
            {
                KeyboardManager.MarkKeyHandled(key);
                AfterPopupsChanged();
            }
        }

        #endregion
    }

    /// <summary>
    /// A head that shows popup windows in windows of their own, so they can go past the edge of the app window. The
    /// canvas lays the popup out, draws it into a picture whenever it changes and hands it over; the head feeds the
    /// mouse over its window back into the canvas at the matching canvas point.
    /// </summary>
    public interface IPopupWindowHost
    {
        /// <summary>Where popups may go, in canvas pixels: the work area of the screen the app window is on.</summary>
        SKRect ScreenBounds();

        /// <summary>Shows or updates the popup's window with <paramref name="image"/> at <paramref name="canvasRect"/> (canvas pixels). The image belongs to the host.</summary>
        void ShowPopup(PopupId id, SKImage image, SKRect canvasRect);

        /// <summary>Closes the popup's window.</summary>
        void HidePopup(PopupId id);
    }

    /// <summary>A popup window opened with <see cref="DrawnView.OpenPopupWindow"/>.</summary>
    public readonly record struct PopupId(int Value);

    /// <summary>Where a popup window opens from (<see cref="DrawnView.OpenPopupWindow"/>), in canvas points.</summary>
    public readonly struct PopupAnchor
    {
        private PopupAnchor(SKRect rect, bool isPoint, SkiaControl control)
        {
            Rect = rect;
            IsPoint = isPoint;
            Control = control;
        }

        /// <summary>The point or the rect, in canvas points (empty for a control).</summary>
        public SKRect Rect { get; }

        /// <summary>A point: the popup's top-left corner is there; where the canvas ends it opens to the left of the point, or above it.</summary>
        public bool IsPoint { get; }

        /// <summary>A control: the popup opens below the rect the control was last drawn at, as for a rect.</summary>
        public SkiaControl Control { get; }

        /// <summary>A point (where a right click was), in canvas points.</summary>
        public static PopupAnchor AtPoint(SKPoint point) => new(new SKRect(point.X, point.Y, point.X, point.Y), true, null);

        /// <summary>A rect (the button a dropdown belongs to), in canvas points: the popup opens below it, left edges together; where the canvas ends, above it or right edges together.</summary>
        public static PopupAnchor AtRect(SKRect rect) => new(rect, false, null);

        /// <summary>A control: as a rect, with the rect it was last drawn at (moved, scaled, scrolled).</summary>
        public static PopupAnchor AtControl(SkiaControl control) => new(SKRect.Empty, false, control);

        public static implicit operator PopupAnchor(SKPoint point) => AtPoint(point);
        public static implicit operator PopupAnchor(SKRect rect) => AtRect(rect);
        public static implicit operator PopupAnchor(SkiaControl control) => AtControl(control);

        /// <summary>The anchor in canvas pixels.</summary>
        internal SKRect Pixels(float scale)
        {
            if (Control != null)
            {
                var rect = Control.GetAccessibilityPixelRect(); // on screen now: through caches and scroll offsets
                return rect.IsEmpty ? Control.HitBoxAuto : rect;
            }
            return new SKRect(Rect.Left * scale, Rect.Top * scale, Rect.Right * scale, Rect.Bottom * scale);
        }
    }

    /// <summary>
    /// How a popup window behaves (<see cref="DrawnView.OpenPopupWindow"/>). The defaults: sized to its content, closed
    /// by a press outside it, Escape, or the app. Same fields as DrawnUI for Rust's <c>PopupWindowOptions</c>.
    /// </summary>
    public class PopupWindowOptions
    {
        /// <summary>Its size in points; null: the size its content measures to. Never larger than the canvas.</summary>
        public SKSize? Size { get; set; }

        /// <summary>It also closes once the mouse has left it and the canvas for 300 ms.</summary>
        public bool CloseOnPointerLeave { get; set; }

        /// <summary>Drawn on the canvas, inside it, also where the head can give popups windows of their own.</summary>
        public bool OnCanvas { get; set; }

        /// <summary>A window of its own is drawn on the CPU (a layered window on Windows). For small popups.</summary>
        public bool Cpu { get; set; }

        /// <summary>
        /// Shows only, as a tooltip: takes no input, has no accessibility node, is not the popup Escape closes, and a
        /// press outside it is not kept from the controls below.
        /// </summary>
        public bool Passive { get; set; }

        /// <summary>
        /// Opens beside the anchor, as a submenu does: its left edge at the anchor's right edge, tops level. Without
        /// room there it goes to the other side, its right edge at the anchor's left edge. An anchor inside another
        /// popup window (a menu line, or a point in it) counts with that popup's edges, so the two never overlap. A
        /// left or right <c>Margin</c> of the content is the gap between them.
        /// </summary>
        public bool Beside { get; set; }
    }

    internal sealed class PopupWindow
    {
        public PopupWindow(PopupId id, SkiaControl root, PopupAnchor anchor, PopupWindowOptions options)
        {
            Id = id;
            Root = root;
            Anchor = anchor;
            Options = options;
        }

        public PopupId Id { get; }
        public SkiaControl Root { get; }

        /// <summary>Opened from the keyboard: the node that gets the keyboard focus back when it closes with the focus inside.</summary>
        public ISkiaAccessibilityNode ReturnFocus { get; set; }

        /// <summary>The canvas' focus request count when it opened: a request while it was open wins over <see cref="ReturnFocus"/>.</summary>
        public int FocusRequestSerial { get; set; }

        /// <summary>Where its own window last showed it, canvas pixels; empty when not shown in a window.</summary>
        public SKRect ShownAt { get; set; }

        /// <summary>Its box without the content's margin, where it was last placed, canvas pixels.</summary>
        public SKRect PlacedAt { get; set; }
        public PopupAnchor Anchor { get; }
        public PopupWindowOptions Options { get; }
    }

    /// <summary>
    /// The canvas' top layer holding its popup windows: draws them over everything, routes input to them first, and
    /// closes them on a press outside (that press goes nowhere, as with native menus).
    /// </summary>
    internal sealed class PopupLayer : SkiaLayer
    {
        private readonly DrawnView _canvas;
        private readonly List<PopupWindow> _popups = new();
        private bool _swallowPress;

        public PopupLayer(DrawnView canvas)
        {
            _canvas = canvas;
            ZIndex = int.MaxValue - 1;
            HorizontalOptions = LayoutOptions.Fill;
            VerticalOptions = LayoutOptions.Fill;
            IsVisible = false;
        }

        public bool HasAny => _popups.Count > 0;

        public bool HasInteractive => _popups.Any(p => !p.Options.Passive);

        public SkiaControl TopInteractive => _popups.LastOrDefault(p => !p.Options.Passive)?.Root;

        public bool IsOpen(PopupId id) => _popups.Any(p => p.Id == id);

        public void Open(PopupWindow popup)
        {
            var root = popup.Root;
            root.HorizontalOptions = LayoutOptions.Start;
            root.VerticalOptions = LayoutOptions.Start;
            if (popup.Options.Size is { } size)
            {
                root.WidthRequest = size.Width;
                root.HeightRequest = size.Height;
            }
            if (popup.Options.Passive)
            {
                root.InputTransparent = true;
                root.AccessibilityRole ??= Aria.RolePresentation;
            }

            root.Opacity = 0; // shown once placed, no flash at the corner
            _popups.Add(popup);
            AddSubView(root);
            IsVisible = true;
            UpdateKeyboardScope();
            Invalidate();
        }

        private void UpdateKeyboardScope() => _canvas.AccessibilityManager.KeyboardScope = TopInteractive;

        /// <summary>The control is inside one of the open popup windows.</summary>
        public bool Contains(SkiaControl control) => _popups.Any(p => IsInside(control, p.Root));

        public void Close(PopupId id)
        {
            var popup = _popups.FirstOrDefault(p => p.Id == id);
            if (popup != null)
                Remove(popup);
        }

        public bool CloseTop()
        {
            var top = _popups.LastOrDefault(p => !p.Options.Passive);
            if (top == null)
                return false;
            Remove(top);
            return true;
        }

        public void CloseAll(bool passiveToo)
        {
            foreach (var popup in _popups.ToList())
            {
                if (passiveToo || !popup.Options.Passive)
                    Remove(popup);
            }
        }

        private void Remove(PopupWindow popup)
        {
            // closed with the keyboard in it (Escape, Enter on a line) or by a key: the focus goes back to its opener
            var manager = _canvas.AccessibilityManager;
            var focus = _canvas.KeyboardFocusNode ?? manager.FocusedNode;
            var hadKeyboard = popup.ReturnFocus != null
                              && (KeyboardManager.IsDispatchingKeyDown
                                  || focus is SkiaControl focused && IsInside(focused, popup.Root));
            // the keyboard was on one of its lines and has nowhere to go back to: it goes to nothing, never on to a
            // control of the page (which would scroll the page to it)
            if (popup.ReturnFocus == null && focus is SkiaControl inside && IsInside(inside, popup.Root))
            {
                if (ReferenceEquals(_canvas.KeyboardFocusNode, focus))
                    _canvas.KeyboardFocusNode = null;
                manager.NotifyFocused(null);
            }

            _popups.Remove(popup);
            if (!popup.ShownAt.IsEmpty)
                _canvas.PopupWindowHost?.HidePopup(popup.Id);
            RemoveSubView(popup.Root);
            _canvas.DisposeObject(popup.Root);
            IsVisible = _popups.Count > 0 || _swallowPress;
            UpdateKeyboardScope();

            // its nodes leave screen readers and keyboard navigation in the next frame, not at the next timed rebuild
            manager.ForceRebuildOnNextFrame();
            // the app put the keyboard on a control outside the popup while it was open (a line focusing the field it
            // acts on, also one that had it already): the focus stays there, never back on the opener
            var asked = _canvas.FocusRequestSerial != popup.FocusRequestSerial ? _canvas.FocusRequested : null;
            if (asked is { IsDisposed: false } && ReferenceEquals(_canvas.FocusedChild, asked) && !IsInside(asked, popup.Root))
            {
                if (hadKeyboard && asked.AccessibilityRole != null)
                    manager.RequestFocusReturn(asked); // the screen reader follows the app's control
                else if (focus is SkiaControl onLine && IsInside(onLine, popup.Root))
                {
                    if (ReferenceEquals(_canvas.KeyboardFocusNode, focus))
                        _canvas.KeyboardFocusNode = null;
                    manager.NotifyFocused(null);
                }
            }
            else if (hadKeyboard)
                manager.RequestFocusReturn(popup.ReturnFocus);
            _canvas.Update();

            Invalidate();
            _canvas.RaisePopupWindowClosed(popup.Id);
        }

        private static bool IsInside(SkiaControl control, SkiaControl root)
        {
            IDrawnBase current = control;
            while (current is SkiaControl c)
            {
                if (ReferenceEquals(c, root))
                    return true;
                current = c.Parent;
            }
            return false;
        }

        bool InOwnWindow(PopupWindow popup) => _canvas.PopupWindowHost != null && !popup.Options.OnCanvas;

        protected override void Paint(DrawingContext ctx)
        {
            // place each popup from its anchor and its measured size, in the canvas' pixels: inside the canvas, or
            // inside the screen for a popup in a window of its own
            var canvasBounds = DrawingRect;
            var scale = ctx.Scale;
            var host = _canvas.PopupWindowHost;
            var screenBounds = host?.ScreenBounds() ?? SKRect.Empty;

            foreach (var popup in _popups.ToList())
            {
                var root = popup.Root;
                var size = root.MeasuredSize.Pixels;
                if (size.Width <= 0 || size.Height <= 0)
                    continue;

                var own = InOwnWindow(popup) && !screenBounds.IsEmpty;
                var anchor = popup.Anchor.Pixels(scale);
                var bounds = own ? screenBounds : canvasBounds;
                var rect = popup.Options.Beside
                    ? PlaceBeside(BesideEdges(popup, anchor), new SKSize(size.Width, size.Height), bounds)
                    : Place(anchor, popup.Anchor.IsPoint, new SKSize(size.Width, size.Height), bounds);
                var margin = root.GetMarginsInPixels(scale);
                popup.PlacedAt = new SKRect(
                    rect.Left + (float)margin.Left, rect.Top + (float)margin.Top,
                    rect.Right - (float)margin.Right, rect.Bottom - (float)margin.Bottom);
                var x = (rect.Left - canvasBounds.Left) / scale;
                var y = (rect.Top - canvasBounds.Top) / scale;
                var moved = Math.Abs(root.TranslationX - x) > 0.01 || Math.Abs(root.TranslationY - y) > 0.01;
                if (moved)
                {
                    root.TranslationX = x;
                    root.TranslationY = y;
                }
                if (root.Opacity < 1)
                {
                    root.Opacity = 1;
                    // shown now: its lines reach screen readers and Tab at this frame's end, not at the next timed rebuild
                    _canvas.AccessibilityManager.ForceRebuildOnNextFrame();
                }

                if (!own)
                {
                    root.Render(ctx.WithDestination(canvasBounds));
                    continue;
                }

                // its own window: the box at its place plus room for what its content draws outside it (a shadow); the
                // clear pixels of that room let the mouse through to the app window
                var room = root.AggregatedEffectsMarginPixels;
                var window = new SKRect(
                    (float)Math.Floor(rect.Left - room.Left), (float)Math.Floor(rect.Top - room.Top),
                    (float)Math.Ceiling(rect.Right + room.Right), (float)Math.Ceiling(rect.Bottom + room.Bottom));

                // a picture of it, drawn again only when it changed (a hover, a highlight) or moved
                if (!moved && !root.NeedUpdate && popup.ShownAt == window)
                {
                    // its window still shows the last picture: its lines stay where they are for the submenu that opens
                    // from one of them, and for screen readers (WasInLastFrame)
                    root.RenderedFrame = _canvas.FrameNumber;
                    continue;
                }

                var width = (int)Math.Ceiling(window.Width);
                var height = (int)Math.Ceiling(window.Height);
                using var surface = SKSurface.Create(new SKImageInfo(width, height));
                if (surface == null)
                    continue;

                surface.Canvas.Clear(SKColors.Transparent);
                surface.Canvas.Translate(-window.Left, -window.Top); // laid out in canvas pixels, drawn from the picture's corner
                var offscreen = ctx.CreateForRecordingImage(surface, new SKSize(width, height));
                root.Render(offscreen.WithDestination(canvasBounds));
                surface.Canvas.Flush();
                host.ShowPopup(popup.Id, surface.Snapshot(), window);
                popup.ShownAt = window;
            }
        }

        /// <summary>Over the canvas, or over a popup shown in a window of its own beyond the canvas.</summary>
        public override bool HitIsInside(float x, float y)
        {
            return base.HitIsInside(x, y) || InsideInteractive(new SKPoint(x, y));
        }

        /// <summary>
        /// Where a popup of <paramref name="size"/> goes for <paramref name="anchor"/> (both pixels) inside
        /// <paramref name="bounds"/>: at the anchor's corner, flipped to its other side where it does not fit, then kept
        /// inside. Same rule as DrawnUI for Rust's <c>place_popup</c>.
        /// </summary>
        internal static SKRect Place(SKRect anchor, bool point, SKSize size, SKRect bounds)
        {
            var w = Math.Max(0, Math.Min(size.Width, bounds.Width));
            var h = Math.Max(0, Math.Min(size.Height, bounds.Height));
            var left = anchor.Left;
            if (left + w > bounds.Right)
                left = point ? anchor.Left - w : anchor.Right - w;
            var top = anchor.Bottom;
            if (top + h > bounds.Bottom)
                top = anchor.Top - h;
            left = MathF.Round(Math.Clamp(left, bounds.Left, bounds.Right - w));
            top = MathF.Round(Math.Clamp(top, bounds.Top, bounds.Bottom - h));
            return new SKRect(left, top, left + MathF.Round(w), top + MathF.Round(h));
        }

        /// <summary>The anchor's height with the left and right edges of the popup window it is in, if any.</summary>
        private SKRect BesideEdges(PopupWindow popup, SKRect anchor)
        {
            for (var i = _popups.IndexOf(popup) - 1; i >= 0; i--)
            {
                var parent = _popups[i];
                if (parent.Options.Passive)
                    continue;

                var near = parent.PlacedAt;
                near.Inflate(2, 2); // a mark at the panel's corner belongs to it
                var inside = popup.Anchor.Control is { } control
                    ? IsInside(control, parent.Root)
                    : near.Contains(anchor.MidX, anchor.MidY);
                if (inside)
                    return new SKRect(parent.PlacedAt.Left, anchor.Top, parent.PlacedAt.Right, anchor.Bottom);
            }

            return anchor;
        }

        /// <summary>
        /// Where a popup with <see cref="PopupWindowOptions.Beside"/> goes: right of the anchor, left of it without room
        /// there, on the roomier side without room on either, then kept inside. Same rule as DrawnUI for Rust's
        /// <c>place_popup_beside</c>.
        /// </summary>
        internal static SKRect PlaceBeside(SKRect anchor, SKSize size, SKRect bounds)
        {
            var w = Math.Max(0, Math.Min(size.Width, bounds.Width));
            var h = Math.Max(0, Math.Min(size.Height, bounds.Height));
            var roomRight = bounds.Right - anchor.Right;
            var roomLeft = anchor.Left - bounds.Left;
            var right = w <= roomRight || (w > roomLeft && roomRight >= roomLeft);
            var left = MathF.Round(Math.Clamp(right ? anchor.Right : anchor.Left - w, bounds.Left, bounds.Right - w));
            var top = MathF.Round(Math.Clamp(anchor.Top, bounds.Top, bounds.Bottom - h));
            return new SKRect(left, top, left + MathF.Round(w), top + MathF.Round(h));
        }

        internal bool InsideInteractive(SKPoint point)
        {
            foreach (var popup in _popups)
            {
                if (!popup.Options.Passive && popup.Root.HitIsInside(point.X, point.Y))
                    return true;
            }

            return false;
        }

        public override ISkiaGestureListener ProcessGestures(SkiaGesturesParameters args, GestureEventProcessingInfo apply)
        {
            if (args.Type == TouchActionResult.Down)
                _swallowPress = false;

            // the rest of a press that closed the popups goes nowhere; a mouse move with no button down or the wheel
            // come after that press, and go where they are
            if (_swallowPress && args.Type is TouchActionResult.Pointer or TouchActionResult.Wheel)
            {
                _swallowPress = false;
                IsVisible = HasAny;
            }
            if (_swallowPress)
            {
                // the right click that closed a menu opens the next one where it was, as desktop menus do; a finger held
                // down only closes it
                return args.Type == TouchActionResult.ContextMenu && args.Event.Pointer?.DeviceType != PointerDeviceType.Touch
                    ? null
                    : this;
            }

            if (!HasInteractive)
            {
                IsVisible = HasAny;
                return null;
            }

            var location = args.Event.Location;
            if (InsideInteractive(new SKPoint(location.X, location.Y)))
            {
                // over a popup: its controls take it, and nothing below sees it
                base.ProcessGestures(args, apply);
                return this;
            }

            switch (args.Type)
            {
                case TouchActionResult.Down:
                    CloseAll(passiveToo: false);
                    _swallowPress = true;
                    IsVisible = true;
                    _canvas.AfterPopupsChanged();
                    return this;

                case TouchActionResult.ContextMenu:
                    // a right click elsewhere closes the menu; the request goes on, so a new menu can open there
                    CloseAll(passiveToo: false);
                    _canvas.AfterPopupsChanged();
                    return null;
            }

            return null;
        }
    }
}

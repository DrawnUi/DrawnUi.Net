using System.Globalization;
using CoreGraphics;
using DrawnUi.Draw;
using Foundation;
using UIKit;

namespace DrawnUi.Views
{
    /// <summary>
    /// VoiceOver (iOS, Mac Catalyst): the canvas view is an accessibility container holding one element per node of the
    /// accessibility snapshot (<see cref="SkiaAccessibilityManager"/>, the same one TalkBack and UI Automation get).
    /// Swipes walk the nodes in reading order, double tap activates (a tap at the node's center), swipe up / down adjusts
    /// a slider, three-finger swipes page the scroll around the node. On iOS the elements exist only while VoiceOver or
    /// Switch Control runs, so the canvas costs nothing otherwise.
    /// </summary>
    public partial class DrawnView
    {
        private static readonly NSString AccessibilityElementsKey = new("accessibilityElements");

        private UIView _a11yView;
        private Dictionary<int, DrawnUiAccessibilityElement> _a11yElements = new();
        private int[] _a11yOrder = []; // node ids as VoiceOver has them
        private bool _a11yLayoutChanged; // VoiceOver was not told yet
        private NSObject _a11yStatusObserver;
        private System.Threading.Timer _a11yRefresh;
        private volatile bool _a11yOn;

#if !DRAWNUI_IOS // there the hosting view wires itself: DrawnView.iOS.cs, AttachHost

        partial void OnCanvasViewChangedPlatform()
        {
            TryWireAccessibility();
        }

        private void TryWireAccessibility()
        {
            if (CanvasView is not Microsoft.Maui.Controls.View canvasView)
            {
                ReleaseAccessibility();
                return;
            }

            if (canvasView.Handler?.PlatformView is UIView view)
            {
                WireAccessibility(view);
                return;
            }

            // the canvas gets its handler later: wire it then
            void OnHandlerChanged(object sender, EventArgs e)
            {
                canvasView.HandlerChanged -= OnHandlerChanged;
                if (ReferenceEquals(CanvasView, canvasView) && canvasView.Handler?.PlatformView is UIView platformView)
                    WireAccessibility(platformView);
            }

            canvasView.HandlerChanged += OnHandlerChanged;
        }

#endif

        private void WireAccessibility(UIView view)
        {
            if (ReferenceEquals(view, _a11yView))
                return;

            ReleaseAccessibility();

            _a11yView = view;
            view.IsAccessibilityElement = false; // a container: VoiceOver reads its elements, not the view
            _a11yStatusObserver = UIView.Notifications.ObserveVoiceOverStatusDidChange((_, _) => OnA11yStatusChanged());

            AccessibilityManager.Changed += OnA11ySnapshotChanged;
            AccessibilityManager.RebuildSkipped += OnA11yRebuildSkipped;
            AccessibilityManager.LiveRegionUpdated += OnA11yLiveRegionUpdated;
            AccessibilityManager.ReaderRefocusRequested += OnA11yReaderRefocus;

            OnA11yStatusChanged();
        }

        private void ReleaseAccessibility()
        {
            AccessibilityManager.Changed -= OnA11ySnapshotChanged;
            AccessibilityManager.RebuildSkipped -= OnA11yRebuildSkipped;
            AccessibilityManager.LiveRegionUpdated -= OnA11yLiveRegionUpdated;
            AccessibilityManager.ReaderRefocusRequested -= OnA11yReaderRefocus;
            _a11yRefresh?.Dispose();
            _a11yRefresh = null;
            _a11yStatusObserver?.Dispose();
            _a11yStatusObserver = null;
            _a11yOn = false;

            var view = _a11yView;
            _a11yView = null;
            foreach (var element in _a11yElements.Values)
                element.Node = null;
            _a11yElements = new();
            _a11yOrder = [];
            _a11yLayoutChanged = false;
            // an empty array, never null: the binding's SetValueForKey throws ArgumentNullException for a null value,
            // which crashed every canvas teardown (GitHub #361)
            if (view != null && view.Handle != IntPtr.Zero)
                view.SetValueForKey(new NSArray(), AccessibilityElementsKey);
        }

        // UI thread. Mac Catalyst: always on (the Mac's VoiceOver, Full Keyboard Access and Voice Control read the elements too)
        private void OnA11yStatusChanged()
        {
            _a11yOn = OperatingSystem.IsMacCatalyst() || UIAccessibility.IsVoiceOverRunning || UIAccessibility.IsSwitchControlRunning;
            if (!_a11yOn)
                return;

            // nobody refreshed the snapshot while no reader ran: it may still be from the middle of a page transition
            AccessibilityManager.RefreshIfStale(RenderingScale);
            UpdateA11yElements();
        }

        /// <summary>
        /// UI thread: the elements follow the snapshot. An element keeps its node id across rebuilds, so VoiceOver keeps its
        /// place; an element whose node left gets no node and does nothing if VoiceOver still holds it.
        /// Returns false when the same elements stand in the same order and only their places or texts changed.
        /// </summary>
        private bool UpdateA11yElements()
        {
            var view = _a11yView;
            if (view == null)
                return false;

            // VoiceOver looks for something to say on an element without a name and scrolls its list on and on for it
            var snapshot = Array.FindAll(AccessibilityManager.Snapshot, n => !SkiaAccessibilityManager.IsSilentGroup(n));
            var next = new Dictionary<int, DrawnUiAccessibilityElement>(snapshot.Length);
            var list = new NSObject[snapshot.Length];
            var changed = snapshot.Length != _a11yOrder.Length;
            var order = new int[snapshot.Length];
            for (var i = 0; i < snapshot.Length; i++)
            {
                var node = snapshot[i];
                if (!_a11yElements.TryGetValue(node.Id, out var element))
                    element = new DrawnUiAccessibilityElement(view, AccessibilityManager);
                element.Update(node, view.Bounds);
                next[node.Id] = element;
                list[i] = element;
                order[i] = node.Id;
                changed = changed || _a11yOrder[i] != node.Id;
            }

            if (!changed)
                return false;

            foreach (var (id, element) in _a11yElements)
            {
                if (!next.ContainsKey(id))
                    element.Node = null;
            }

            _a11yElements = next;
            _a11yOrder = order;
            view.SetValueForKey(NSArray.FromNSObjects(list), AccessibilityElementsKey);
            return true;
        }

        // rendering thread: VoiceOver learns the new nodes on the UI thread
        private void OnA11ySnapshotChanged()
        {
            if (!_a11yOn)
                return;

            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (_a11yView == null)
                    return;
                _a11yLayoutChanged |= UpdateA11yElements();
                DrawnUiAccessibilityElement on = null;
                if (AccessibilityManager.ReaderNode is { } reader)
                    _a11yElements.TryGetValue(reader.AccessibilityId, out on);

                // iOS answers LayoutChanged up to a second later and sends VoiceOver to the first element if the one it is
                // on has no place on the screen then. So it is told only when elements came, left or moved in the order,
                // never after a mere scroll, and not while its element is still being scrolled in: the snapshot after
                // that scroll tells it.
                if (!_a11yLayoutChanged || on is { Node.Rect.IsEmpty: true })
                    return;

                _a11yLayoutChanged = false;
                UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, null);
            });
        }

        // VoiceOver's node left with its page: move VoiceOver to the first node that says something. Raised after Changed,
        // so the element exists by then. LayoutChanged, not ScreenChanged: that one is for a real screen swap.
        private void OnA11yReaderRefocus(AccessibilityNode next)
        {
            if (!_a11yOn)
                return;

            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (_a11yView != null && _a11yElements.TryGetValue(next.Id, out var element))
                    UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, element);
            });
        }

        // a page that just opened may draw no more frames: rebuild the skipped snapshot once the rate limit allows
        private void OnA11yRebuildSkipped(long remainingMs)
        {
            if (!_a11yOn)
                return;

            var due = Math.Max(1, remainingMs) + 16;
            if (_a11yRefresh == null)
                _a11yRefresh = new System.Threading.Timer(_ => AccessibilityManager.RefreshIfStale(RenderingScale), null, due, System.Threading.Timeout.Infinite);
            else
                _a11yRefresh.Change(due, System.Threading.Timeout.Infinite);
        }

        // a live region changed: VoiceOver says its new text at once
        private void OnA11yLiveRegionUpdated(ISkiaAccessibilityNode node)
        {
            if (!_a11yOn)
                return;

            MainThread.BeginInvokeOnMainThread(() =>
            {
                var text = node.AccessibilityLabel;
                var value = node.GetAccessibilityValue()?.Text;
                if (!string.IsNullOrEmpty(value))
                    text = string.IsNullOrEmpty(text) ? value : $"{text}, {value}";
                if (_a11yView != null && !string.IsNullOrEmpty(text))
                    UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, new NSString(text));
            });
        }
    }

    /// <summary>
    /// One snapshot node for VoiceOver. Label and value are read from the control when VoiceOver asks (the snapshot is
    /// rebuilt at most once a second), so a slider says its new value right after an adjust.
    /// </summary>
    internal sealed class DrawnUiAccessibilityElement : UIAccessibilityElement
    {
        // VoiceOver reads a toggle's "1" / "0" as on / off with it (iOS 17+); older systems get the button trait only
        private static readonly ulong ToggleTrait = OperatingSystem.IsIOSVersionAtLeast(17) || OperatingSystem.IsMacCatalystVersionAtLeast(17)
            ? UIAccessibilityTraits.ToggleButton.GetConstantValue() ?? 0
            : 0;

        private readonly SkiaAccessibilityManager _manager;

        public DrawnUiAccessibilityElement(UIView container, SkiaAccessibilityManager manager) : base(container)
        {
            _manager = manager;
            IsAccessibilityElement = true;
        }

        public AccessibilityNode Node;

        private ISkiaAccessibilityNode Source => Node?.Source;

        // VoiceOver has just moved here and the scroll that brings the element in is running: until then a snapshot has
        // it somewhere on the way, and the ring would be drawn there
        private long _placedUntil;
        private const int ScrollInMs = 600;

        // iOS draws the VoiceOver ring once, at the frame the element has on focus: give it the place the scroll will bring it to
        private void PlaceAfterScroll(SkiaControl control)
        {
            var parent = control.Parent;
            while (parent is SkiaControl p and not SkiaScroll)
                parent = p.Parent;
            var r = control.GetAccessibilityPixelRect();
            if (parent is not SkiaScroll scroll || r.IsEmpty)
                return;

            var (dx, dy) = scroll.RevealBy(r, margin: SkiaAccessibilityManager.ReachMargin);
            if (dx == 0 && dy == 0)
                return;

            var scale = scroll.RenderingScale;
            AccessibilityFrameInContainerSpace = new CGRect(r.Left / scale + dx, r.Top / scale + dy, r.Width / scale, r.Height / scale);
            _placedUntil = Environment.TickCount64 + ScrollInMs;
        }

        public void Update(AccessibilityNode node, CGRect canvas)
        {
            Node = node;
            var r = node.Rect; // units = points
            if (r.IsEmpty)
            {
                // scrolled out of view: VoiceOver steps over an element without a size, and scrolls toward its place. It
                // waits just outside the canvas, where no finger finds it, on the side the scroll brings it in from.
                var side = _manager.OffscreenSide(node.Source);
                AccessibilityFrameInContainerSpace = new CGRect(side.X * (canvas.Width + 8), side.Y * (canvas.Height + 8), canvas.Width, canvas.Height);
            }
            else if (Environment.TickCount64 >= _placedUntil)
            {
                AccessibilityFrameInContainerSpace = new CGRect(r.Left, r.Top, r.Width, r.Height);
            }
            AccessibilityHint = string.IsNullOrEmpty(node.Hint) ? null : node.Hint;
            AccessibilityTraits = Traits(node);
        }

        // none when a title text inside says it
        public override string AccessibilityLabel
        {
            get
            {
                var node = Node;
                if (node == null || node.NamedByChild)
                    return null;
                return node.Source?.AccessibilityLabel ?? node.Label;
            }
            set { }
        }

        // a toggle's state ("1" / "0" with the toggle trait), else "expanded" / "collapsed" for a control that opens
        // something (UIKit has no expanded trait), else a range control's spoken text or its number
        public override string AccessibilityValue
        {
            get
            {
                var node = Node;
                if (node == null)
                    return null;

                var typed = node.Source?.GetAccessibilityText() ?? node.Text; // a text field
                if (!string.IsNullOrEmpty(typed))
                    return typed;

                var pressed = node.Source?.AccessibilityIsPressed ?? node.IsPressed;
                if (pressed.HasValue)
                    return pressed.Value ? "1" : "0";

                var expanded = node.Source?.AccessibilityIsExpanded ?? node.IsExpanded;
                if (expanded.HasValue)
                    return expanded.Value ? "expanded" : "collapsed";

                if (node.Value is { } snapshotValue)
                {
                    var value = node.Source?.GetAccessibilityValue() ?? snapshotValue;
                    return string.IsNullOrEmpty(value.Text) ? value.Now.ToString("0.###", CultureInfo.CurrentCulture) : value.Text;
                }

                return null;
            }
            set { }
        }

        // double tap: the node's activation (a tap at its center), as UIA Invoke and TalkBack's click
        [Export("accessibilityActivate")]
        public bool Activate() => SkiaAccessibilityManager.Activate(Source);

        // swipe up / down on an adjustable node: one step, the arrow key's path
        public override void AccessibilityIncrement()
        {
            if (Adjustable)
                SkiaAccessibilityManager.Adjust(Source, true);
        }

        public override void AccessibilityDecrement()
        {
            if (Adjustable)
                SkiaAccessibilityManager.Adjust(Source, false);
        }

        private bool Adjustable => Node is { CanInteract: true, Value.Step: > 0 };

        // Three-finger swipes page the nearest scroll around the node that can move that way; NO when none can, so
        // VoiceOver says there is nothing more. The direction is where the scroll bar moves: Down shows what is below.
        public override bool AccessibilityScroll(UIAccessibilityScrollDirection direction)
        {
            var source = Source;
            return direction switch
            {
                UIAccessibilityScrollDirection.Down => SkiaAccessibilityManager.Page(source, true, true),
                UIAccessibilityScrollDirection.Up => SkiaAccessibilityManager.Page(source, true, false),
                UIAccessibilityScrollDirection.Left => SkiaAccessibilityManager.Page(source, false, true),
                UIAccessibilityScrollDirection.Right => SkiaAccessibilityManager.Page(source, false, false),
                UIAccessibilityScrollDirection.Next => SkiaAccessibilityManager.Page(source, true, true) || SkiaAccessibilityManager.Page(source, false, true),
                UIAccessibilityScrollDirection.Previous => SkiaAccessibilityManager.Page(source, true, false) || SkiaAccessibilityManager.Page(source, false, false),
                _ => false,
            };
        }

        // VoiceOver moved here: this is the reader's node, and a node off screen is scrolled into view, as UIKit scroll views do
        public override void AccessibilityElementDidBecomeFocused()
        {
            var source = Source;
            if (source == null)
                return;
            _manager.NotifyReaderFocused(source);
            if (source is SkiaControl control)
                PlaceAfterScroll(control);
            SkiaAccessibilityManager.ScrollIntoReach(source);
        }

        public override void AccessibilityElementDidLoseFocus()
        {
            var source = Source;
            if (source != null && ReferenceEquals(_manager.ReaderNode, source))
                _manager.NotifyReaderFocused(null);
        }

        private static ulong Traits(AccessibilityNode node)
        {
            var traits = node.Role switch
            {
                "button" or "menuitem" or "tab" or "option" or "checkbox" or "menuitemcheckbox" or "switch"
                    or "radio" or "menuitemradio" => UIAccessibilityTrait.Button,
                "link" => UIAccessibilityTrait.Link,
                "img" => UIAccessibilityTrait.Image,
                "text" => UIAccessibilityTrait.StaticText,
                "heading" => UIAccessibilityTrait.Header,
                "slider" or "spinbutton" => UIAccessibilityTrait.Adjustable,
                "searchbox" => UIAccessibilityTrait.SearchField,
                _ => UIAccessibilityTrait.None,
            };

            // a control role that takes no input reads as unavailable (drawnui-cross 6c rule 2)
            if (!node.CanInteract && DrawnUi.Models.Aria.IsInteractiveRole(node.Role))
                traits |= UIAccessibilityTrait.NotEnabled;
            if (node.Role == "progressbar" || !string.IsNullOrEmpty(node.Live))
                traits |= UIAccessibilityTrait.UpdatesFrequently;

            var result = (ulong)traits;
            if (node.IsPressed.HasValue)
                result |= ToggleTrait;
            return result;
        }
    }
}

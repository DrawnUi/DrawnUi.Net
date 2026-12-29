using System.Collections.Concurrent;
using DrawnUi.Draw;

namespace DrawnUi.Views
{
    public record AccessibilityNode(string? Label, string? Hint, string? Role, SKRect Rect, bool CanInteract, bool? IsPressed, string? Live = null)
    {
        internal ISkiaAccessibilityNode? Source { get; init; }

        /// <summary>Stable id of the source control (see <see cref="ISkiaAccessibilityNode.AccessibilityId"/>).</summary>
        public int Id { get; init; }

        /// <summary>The value of a range control (slider, progress bar), null for other nodes.</summary>
        public AccessibilityValue? Value { get; init; }

        /// <summary>The typed text of a text field, see <see cref="ISkiaAccessibilityNode.GetAccessibilityText"/>; null for other nodes and for a password.</summary>
        public string? Text { get; init; }

        /// <summary>A control that opens something (a menu title, a dropdown): open (true) or closed (false); null when it opens nothing.</summary>
        public bool? IsExpanded { get; init; }

        /// <summary>
        /// A title text inside says this node's name (a card and its title), so the node is not named again: a head reads
        /// no name for it, also not the live <see cref="ISkiaAccessibilityNode.AccessibilityLabel"/>.
        /// </summary>
        public bool NamedByChild { get; init; }

        internal static AccessibilityNode From(ISkiaAccessibilityNode node, SKRect px, float scale)
        {
            return new AccessibilityNode(
                node.AccessibilityLabel,
                node.AccessibilityHint,
                node.AccessibilityRole,
                new SKRect(px.Left / scale, px.Top / scale, px.Right / scale, px.Bottom / scale),
                node.AccessibilityCanInteract,
                node.AccessibilityIsPressed,
                node.AccessibilityLive)
            {
                Source = node,
                Id = node.AccessibilityId,
                Value = node.GetAccessibilityValue(),
                Text = node.GetAccessibilityText(),
                IsExpanded = node.AccessibilityIsExpanded
            };
        }
    }

    public class SkiaAccessibilityManager
    {
        private readonly ConcurrentDictionary<ISkiaAccessibilityNode, byte> _nodes = new();
        private readonly List<(ISkiaAccessibilityNode Node, SKRect Rect)> _sortBuffer = new();
        private volatile bool _dirty;
        private volatile bool _stale; // frames were drawn since the last rebuild, the rate limit skipped them
        private long _lastRebuildTick;

        /// <summary>
        /// Minimum milliseconds between snapshot rebuilds. Default 1000ms.
        /// </summary>
        public long MinUpdateIntervalMs { get; set; } = 1000;

        public AccessibilityNode[] Snapshot { get; private set; } = [];

        public event Action? Changed;

        /// <summary>
        /// The rate limit skipped a rebuild: frames moved or changed nodes and the snapshot is stale until the next
        /// frame end after the interval. Raised once per stale period, on the rendering thread, with the milliseconds
        /// left until a rebuild may run. A head whose canvas can go idle right after a change (a page that just opened)
        /// calls <see cref="RefreshIfStale"/> then, on its rendering thread, so assistive technology never keeps the
        /// previous page's nodes: no frame is drawn for it.
        /// </summary>
        public event Action<long>? RebuildSkipped;
        public event Action<ISkiaAccessibilityNode?>? FocusChanged;

        /// <summary>
        /// Fired immediately (bypassing snapshot rate-limit) when a live-region node's value changes.
        /// Platform layer uses this to raise the AT live-region announcement.
        /// </summary>
        public event Action<ISkiaAccessibilityNode>? LiveRegionUpdated;

        public ISkiaAccessibilityNode? FocusedNode { get; private set; }

        /// <summary>
        /// The node the screen reader's cursor is on, reported by the head (<see cref="NotifyReaderFocused"/>): TalkBack's
        /// accessibility focus, VoiceOver's focused element, UI Automation focus.
        /// </summary>
        public ISkiaAccessibilityNode? ReaderNode { get; private set; }

        /// <summary>
        /// Raised on the rendering thread after a rebuild dropped <see cref="ReaderNode"/> (its page closed, a popup gone),
        /// with the first node in reading order that says something (a name, or takes input). The head moves the screen
        /// reader there, so its cursor does not stay on an empty spot.
        /// </summary>
        public event Action<AccessibilityNode>? ReaderRefocusRequested;

        /// <summary>The head reports where the screen reader's cursor went; null when it left the canvas.</summary>
        public void NotifyReaderFocused(ISkiaAccessibilityNode? node) => ReaderNode = node;

        /// <summary>
        /// Enter / Space from keyboard navigation or a screen reader's Invoke: activates the node only while a tap
        /// could reach it (<see cref="ISkiaAccessibilityNode.AccessibilityCanInteract"/>), the rule every head applies.
        /// </summary>
        public static bool Activate(ISkiaAccessibilityNode? node)
        {
            if (node == null || !node.AccessibilityCanInteract)
                return false;

            // End, then Enter at once: the focus is on its way to another item of the list, the key is for that one
            if (node is SkiaControl { Superview: { } canvas }
                && ReferenceEquals(canvas.KeyboardFocusNode ?? canvas.AccessibilityManager.FocusedNode, node)
                && canvas.AccessibilityManager.ActivateOnArrival())
                return true;

            node.OnAccessibilityActivated();
            RefreshAfterAction(node);
            return true;
        }

        /// <summary>
        /// A screen reader's Increment / Decrement (VoiceOver swipe up / down, TalkBack, UI Automation): one step of a range
        /// control, the arrow key's path (<see cref="ISkiaAccessibilityNode.OnAccessibilityKey"/> ArrowUp / ArrowDown), only
        /// while a pan could reach it. Never moves focus in a group.
        /// </summary>
        public static bool Adjust(ISkiaAccessibilityNode? node, bool increment)
        {
            if (node?.GetAccessibilityValue() == null || !CanAdjust(node)
                || !node.OnAccessibilityKey(increment ? InputKey.ArrowUp : InputKey.ArrowDown))
                return false;

            RefreshAfterAction(node);
            return true;
        }

        /// <summary>A screen reader sets a range control's value (UI Automation RangeValue.SetValue), snapped to its step.</summary>
        public static bool SetValue(ISkiaAccessibilityNode? node, double value)
        {
            if (node?.GetAccessibilityValue() == null || !CanAdjust(node) || !node.OnAccessibilitySetValue(value))
                return false;

            RefreshAfterAction(node);
            return true;
        }

        /// <summary>
        /// A screen reader asks to see the node (UI Automation ScrollItem, TalkBack show on screen, VoiceOver): the scrolls
        /// above it bring it into view, as for keyboard focus, without moving any focus.
        /// </summary>
        public static void ScrollIntoView(ISkiaAccessibilityNode? node)
        {
            if (node is SkiaControl control)
                SkiaScroll.EnsureVisible(control);
        }

        /// <summary>The share of the viewport <see cref="ScrollIntoReach"/> keeps free before and after the node.</summary>
        internal const float ReachMargin = 0.3f;

        /// <summary>
        /// For a reader that steps from element to element and has only what is drawn (VoiceOver): the node is scrolled in with
        /// room around it, so the rows of a list before and after it are drawn, and are elements, before the reader steps on.
        /// </summary>
        public static void ScrollIntoReach(ISkiaAccessibilityNode? node)
        {
            if (node is SkiaControl control)
                SkiaScroll.EnsureVisible(control, 0.25f, 8f, ReachMargin);
        }

        /// <summary>
        /// A group (list, toolbar...) without a name of its own has nothing to say: a reader that stops on elements only
        /// goes straight to what it holds.
        /// </summary>
        public static bool IsSilentGroup(AccessibilityNode node) =>
            DrawnUi.Models.Aria.IsCompositeRole(node.Role)
            && (node.NamedByChild || string.IsNullOrEmpty(node.Source?.AccessibilityLabel ?? node.Label));

        /// <summary>
        /// A screen reader pages from the node: the nearest scroll above it that can move that way (<see cref="SkiaScroll.AccessibilityPage"/>).
        /// False when none can, so the reader says there is nothing more; <paramref name="probe"/> only answers that.
        /// </summary>
        public static bool Page(ISkiaAccessibilityNode? node, bool vertical, bool forward, bool probe = false)
        {
            for (var parent = (node as SkiaControl)?.Parent; parent is SkiaControl control; parent = control.Parent)
            {
                if (control is SkiaScroll scroll && scroll.AccessibilityPage(vertical, forward, probe)
                    || control is DrawnUi.Controls.SkiaCarousel carousel && carousel.AccessibilityPage(vertical, forward, probe))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// The same for a reader that pages forward or back without a direction (TalkBack): the nearest scroll or carousel
        /// above the node that can move, whichever way it goes.
        /// </summary>
        public static bool PageNearest(ISkiaAccessibilityNode? node, bool forward, bool probe = false)
        {
            for (var parent = (node as SkiaControl)?.Parent; parent is SkiaControl control; parent = control.Parent)
            {
                if (control is SkiaScroll scroll
                    && (scroll.AccessibilityPage(true, forward, probe) || scroll.AccessibilityPage(false, forward, probe))
                    || control is DrawnUi.Controls.SkiaCarousel carousel && carousel.AccessibilityPage(carousel.IsVertical, forward, probe))
                    return true;
            }

            return false;
        }

        private static bool CanAdjust(ISkiaAccessibilityNode node) =>
            node is not SkiaControl control || control.CanReceiveGesture(AppoMobi.Gestures.TouchActionResult.Panning);

        /// <summary>
        /// After a screen reader's action the snapshot is rebuilt on the next frame, not after <see cref="MinUpdateIntervalMs"/>:
        /// a reader reads the new value or state back at once, and a stale one made VoiceOver fall back to jumps.
        /// </summary>
        private static void RefreshAfterAction(ISkiaAccessibilityNode node)
        {
            if (node is SkiaControl { Superview: { } view } control)
            {
                view.AccessibilityManager.ForceRebuildOnNextFrame();
                control.Update();
            }
        }

        /// <summary>
        /// Arrow keys, Home / End, PageUp / PageDown for the node in keyboard focus. The control gets them first, only
        /// while a pan could reach it (<see cref="SkiaControl.CanReceiveGesture"/>): a slider steps its value. Keys the
        /// control does not use move keyboard focus between the items of the group around it (<see cref="MoveInGroup"/>).
        /// </summary>
        public static bool Key(ISkiaAccessibilityNode? node, InputKey key)
        {
            if (node == null)
                return false;

            if ((node is not SkiaControl control || control.CanReceiveGesture(AppoMobi.Gestures.TouchActionResult.Panning))
                && node.OnAccessibilityKey(key))
            {
                if (node.GetAccessibilityValue() != null)
                    RefreshAfterAction(node); // a reader reads the new value back at once
                return true;
            }

            return node is SkiaControl focused
                   && (focused.Superview?.AccessibilityManager.MoveInGroup(focused, key) == true || TurnCarousel(focused, key));
        }

        /// <summary>
        /// Arrow keys that neither the control in focus nor its group use turn the carousel around it; focus then goes to the
        /// first control of the slide that comes (<see cref="NextStopAfter"/>).
        /// </summary>
        private static bool TurnCarousel(SkiaControl focused, InputKey key)
        {
            for (var p = focused.Parent as SkiaControl; p != null; p = p.Parent as SkiaControl)
            {
                if (p is DrawnUi.Controls.SkiaCarousel carousel && carousel.OnAccessibilityKey(key))
                    return true;
            }
            return false;
        }

        #region Arrow-key groups

        /// <summary>
        /// Keyboard focus moved by the manager itself (arrow keys in a group): heads that keep their own focus element
        /// (Blazor's overlay) move it there. MAUI Windows and WPF follow <see cref="FocusChanged"/>, raised too.
        /// </summary>
        public event Action<ISkiaAccessibilityNode>? KeyboardFocusRequested;

        private sealed class GroupFocusRequest
        {
            public SkiaControl Group = null!;
            public SkiaScroll? Scroll;
            public int Index;
            public int Step;
            public long Deadline;
            public bool ScrollIssued;
            /// <summary>Focus the item's last interactive node, not its first (Shift+Tab into it).</summary>
            public bool Last;
            /// <summary>Enter or Space came before the item was reached: it is activated once it has the focus.</summary>
            public bool Activate;
        }

        private GroupFocusRequest? _groupRequest;

        /// <summary>The keyboard focus is on its way to an item: that item is activated when it gets there. False when none is.</summary>
        private bool ActivateOnArrival()
        {
            lock (_groupRequestLock)
            {
                if (_groupRequest == null)
                    return false;
                _groupRequest.Activate = true;
                return true;
            }
        }

        private sealed class RevealRequest
        {
            public SkiaControl Control = null!;
            public int Direction;
            public bool Jumped;
            public float Margin;
            public long Deadline;
        }

        private RevealRequest? _reveal;

        /// <summary>
        /// Brings a control that a scroll on screen holds outside its viewport into view (it is not drawn, so it has no
        /// rect to scroll to): the scroll jumps to the item of its content that holds it, then steps toward it until it
        /// is drawn, then <see cref="SkiaScroll.EnsureVisible"/> places it. Keyboard focus moving to such a control
        /// (Tab) and a screen reader's scroll-into-view come here. One at a time: a newer one replaces it.
        /// </summary>
        public void Reveal(SkiaControl control) => Reveal(control, 0);

        internal void Reveal(SkiaControl control, float margin)
        {
            var scroll = NearestDrawnScroll(control);
            if (scroll == null)
                return;

            Volatile.Write(ref _reveal, new RevealRequest
            {
                Control = control,
                Direction = DirectionTo(control, scroll),
                Margin = margin,
                Deadline = DrawnUi.Draw.MonotonicTime.Ms + 3000,
            });
            control.Superview?.Update();
        }

        /// <summary>Before (-1) or after (1) what the scroll shows now, in its content's order.</summary>
        private int DirectionTo(SkiaControl control, SkiaScroll scroll)
        {
            var path = TreePath(control, scroll);
            foreach (var n in Snapshot)
            {
                if (n.Source is SkiaControl drawn && !n.Rect.IsEmpty && ReferenceEquals(NearestDrawnScroll(drawn), scroll))
                    return ComparePaths(path, TreePath(drawn, scroll)) < 0 ? -1 : 1;
            }

            return 1;
        }

        /// <summary>
        /// Where a node without a rect waits: the side of the canvas its scroll brings it in from, -1 / 1 along the
        /// scroll's axis and 0 along the other. For readers that go by an element's place (VoiceOver).
        /// </summary>
        internal (int X, int Y) OffscreenSide(ISkiaAccessibilityNode node)
        {
            if (node is not SkiaControl control || NearestDrawnScroll(control) is not { } scroll)
                return (0, 1);

            var direction = DirectionTo(control, scroll);
            return scroll.Orientation == ScrollOrientation.Horizontal ? (direction, 0) : (0, direction);
        }

        private static SkiaScroll? NearestDrawnScroll(SkiaControl control)
        {
            for (var p = control.Parent as SkiaControl; p != null; p = p.Parent as SkiaControl)
            {
                if (p is SkiaScroll scroll && !scroll.GetAccessibilityPixelRect().IsEmpty)
                    return scroll;
            }
            return null;
        }

        /// <summary>Frame end: one step of <see cref="Reveal"/>.</summary>
        private void ProcessReveal()
        {
            var request = Volatile.Read(ref _reveal); // every frame: nothing to do in the common case
            if (request == null)
                return;

            var control = request.Control;
            if (control.IsDisposed || DrawnUi.Draw.MonotonicTime.Ms > request.Deadline)
            {
                Interlocked.CompareExchange(ref _reveal, null, request);
                return;
            }

            if (!control.GetAccessibilityPixelRect().IsEmpty)
            {
                Interlocked.CompareExchange(ref _reveal, null, request);
                SkiaScroll.EnsureVisible(control, 0.25f, 8f, request.Margin); // drawn now: the usual placement, padding included
                return;
            }

            var scroll = NearestDrawnScroll(control);
            if (scroll == null)
            {
                Interlocked.CompareExchange(ref _reveal, null, request);
                return;
            }

            var vertical = scroll.Orientation != ScrollOrientation.Horizontal;
            if (!request.Jumped)
            {
                request.Jumped = true;
                // the item of the scroll's content that holds the control: ScrollToIndex knows where every item is
                SkiaControl? item = control;
                while (item != null && !ReferenceEquals(item.Parent, scroll.Content))
                    item = item.Parent as SkiaControl;
                if (item != null && scroll.Content is SkiaLayout { IsTemplated: false } content && !item.WasInLastFrame())
                {
                    var index = content.Views.IndexOf(item);
                    if (index >= 0)
                    {
                        scroll.ScrollToIndex(index, false,
                            request.Direction > 0 ? RelativePositionType.End : RelativePositionType.Start);
                        scroll.Update();
                        return;
                    }
                }
            }

            // the item is on screen but the control inside it is not (a tall card): most of a viewport toward it
            var offset = scroll.InternalViewportOffset.Units;
            var viewport = scroll.Viewport.Units;
            var step = (float)(vertical ? viewport.Height : viewport.Width) * 0.8f * request.Direction;
            if (vertical)
                scroll.ScrollTo(offset.X, offset.Y - step, 0, true);
            else
                scroll.ScrollTo(offset.X - step, offset.Y, 0, true);
            scroll.Update();
        }
        private readonly object _groupRequestLock = new();

        /// <summary>
        /// While set, keyboard navigation stays inside this control: Tab and Shift+Tab stop only on its nodes. Set by the
        /// canvas to the top popup window that takes input (a menu, a dropdown), null when none is open.
        /// </summary>
        public SkiaControl? KeyboardScope { get; internal set; }

        /// <summary>Controls with <see cref="SkiaControl.AccessibilityModal"/> set, on every canvas. Empty: no modal work at all.</summary>
        /// Held weakly: a page dropped without Dispose must not stay alive through its flagged dialog.
        internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SkiaControl, object> Modals = new();

        /// <summary>Set when a control is flagged modal; cleared by a walk of <see cref="Modals"/> that finds none.</summary>
        internal static volatile bool ModalsMaybe;

        /// <summary>
        /// The modal overlay that accessibility is limited to (<see cref="SkiaControl.AccessibilityModal"/>): the topmost
        /// flagged control that is visible and was drawn in the last frame. Null when none.
        /// </summary>
        public SkiaControl? ActiveModal { get; private set; }

        /// <summary>
        /// The one dialog readers meet for <see cref="ActiveModal"/>: the modal itself when it is named, else the first
        /// named dialog / alertdialog inside it (a popup host around an app's dialog), else the modal. The heads' overlay
        /// takes its role and name.
        /// </summary>
        public SkiaControl? ActiveModalNode { get; private set; }

        /// <summary>See <see cref="ActiveModalNode"/>; the outermost named dialog inside a nameless modal.</summary>
        private SkiaControl? FindModalNode(SkiaControl? modal)
        {
            if (modal == null || !string.IsNullOrEmpty(modal.AccessibilityLabel))
                return modal;

            SkiaControl? best = null;
            var bestDepth = int.MaxValue;
            foreach (var node in _nodes.Keys)
            {
                if (node is not SkiaControl control || ReferenceEquals(control, modal) || string.IsNullOrEmpty(control.AccessibilityLabel)
                    || (control.AccessibilityRole != DrawnUi.Models.Aria.RoleDialog && control.AccessibilityRole != "alertdialog")
                    || !control.IsVisible || control.Opacity <= 0 || control.IsDisposed || !IsDescendantOrSelf(control, modal)
                    || IsHiddenByAncestor(control))
                    continue;
                var depth = PathFromRoot(control).Count;
                if (depth < bestDepth)
                {
                    best = control;
                    bestDepth = depth;
                }
            }
            return best ?? modal;
        }

        // where the keyboard was when each modal became active, to go back there when it goes
        private readonly Dictionary<SkiaControl, ISkiaAccessibilityNode> _modalReturns = new();

        /// <summary>Frame end, only while some control is flagged modal or one was active: follows the top modal.</summary>
        private void UpdateActiveModal()
        {
            SkiaControl? next = null;
            var any = false;
            foreach (var pair in Modals)
            {
                var modal = pair.Key;
                any = true;
                if (modal.IsDisposed || !modal.IsVisible || modal.Opacity <= 0 || IsHiddenByAncestor(modal)
                    || !ReferenceEquals(modal.Superview?.AccessibilityManager, this) || !modal.WasInLastFrame()
                    || InClosedDrawer(modal, modal.GetAccessibilityPixelRect())) // a sheet always flagged modal counts once it slides in
                    continue;
                if (next == null || IsDrawnAbove(modal, next))
                    next = modal;
            }

            if (!any)
                ModalsMaybe = false;

            var previous = ActiveModal;
            if (ReferenceEquals(previous, next))
                return;

            ActiveModal = next;
            ForceRebuildOnNextFrame(); // readers and Tab switch to the new scope in this frame

            var canvas = (next ?? previous)?.Superview;
            if (canvas == null)
                return;

            var keyboard = canvas.KeyboardFocusNode;
            // a return to an opener still on its way (a dialog just closed) means the keyboard is in use too
            var inUse = keyboard ?? Volatile.Read(ref _focusReturn);
            if (next != null && inUse != null && !IsDescendantOrSelf(inUse, next))
            {
                // the keyboard is in use: into the modal, and back here when it goes. A dialog handing over to another
                // (How to play, then Paused) passes on where the keyboard came from: the closing one's way back, in the
                // same frame or still on its way.
                var cameFrom = inUse;
                if (previous != null && IsDescendantOrSelf(inUse, previous) && _modalReturns.TryGetValue(previous, out var previousBack))
                    cameFrom = previousBack;
                else if (Volatile.Read(ref _focusReturn) is { } returning)
                    cameFrom = returning;
                _modalReturns[next] = cameFrom;
                RequestFocusInside(next);
            }

            if (previous != null && _modalReturns.Remove(previous, out var back)
                && (keyboard == null || IsDescendantOrSelf(keyboard, previous)) // unless it went elsewhere meanwhile
                && (next == null || IsDescendantOrSelf(back, next)))
            {
                RequestFocusReturn(back);
            }
        }

        /// <summary>Drawing order: <paramref name="a"/> draws over <paramref name="b"/> (ZIndex, then tree order; a nested control over its ancestor).</summary>
        private static bool IsDrawnAbove(SkiaControl a, SkiaControl b)
        {
            var pathA = PathFromRoot(a);
            var pathB = PathFromRoot(b);
            var i = 0;
            while (i < pathA.Count && i < pathB.Count && ReferenceEquals(pathA[i], pathB[i]))
                i++;

            if (i == pathA.Count)
                return false; // a contains b
            if (i == pathB.Count)
                return true; // b contains a

            var sa = pathA[i];
            var sb = pathB[i];
            if (sa.ZIndex != sb.ZIndex)
                return sa.ZIndex > sb.ZIndex;
            return sa.Parent is SkiaControl parent && parent.Views.IndexOf(sa) > parent.Views.IndexOf(sb);
        }

        private static List<SkiaControl> PathFromRoot(SkiaControl control)
        {
            var path = new List<SkiaControl>();
            IDrawnBase? current = control;
            while (current is SkiaControl c)
            {
                path.Add(c);
                current = c.Parent;
            }
            path.Reverse();
            return path;
        }

        /// <summary>
        /// Whether a screen reader is running. Decides what happens when the focused control leaves the screen: with a
        /// reader, its cursor moves to the first node that says something; without one, the focus goes to nothing, as in
        /// browsers, so an app's own keys work again. Windows reads the system flag that screen readers set
        /// (Narrator, NVDA, JAWS); elsewhere it is assumed true. An app or a head can replace it.
        /// </summary>
        public Func<bool> IsScreenReaderRunning { get; set; } = DefaultIsScreenReaderRunning;

        private static bool DefaultIsScreenReaderRunning()
        {
            if (!OperatingSystem.IsWindows())
                return true;
            try
            {
                var running = false;
                return SystemParametersInfoW(0x0046 /* SPI_GETSCREENREADER */, 0, ref running, 0) ? running : true;
            }
            catch
            {
                return true;
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SystemParametersInfoW(uint action, uint param, ref bool value, uint winIni);

        /// <summary>
        /// The node is outside what keyboard navigation may reach now: a modal overlay is shown and the node is neither
        /// in it nor in a popup window. A head treats such a focus as no focus, so Tab or an arrow starts in the modal.
        /// </summary>
        public bool IsOutsideModal(ISkiaAccessibilityNode? node) =>
            node is SkiaControl control && ActiveModal is { } modal
            && !IsDescendantOrSelf(control, modal) && !IsInPopupWindow(control);

        /// <summary>Inside a popup window (a menu, a dropdown), which stays readable over a modal it was opened from.</summary>
        private static bool IsInPopupWindow(SkiaControl control)
        {
            IDrawnBase? current = control;
            while (current is SkiaControl c)
            {
                if (c is PopupLayer)
                    return true;
                current = c.Parent;
            }
            return false;
        }

        private SkiaControl? _focusInside;
        private long _focusInsideDeadline;
        private ISkiaAccessibilityNode? _focusReturn;
        private long _focusReturnDeadline;
        private ISkiaAccessibilityNode? _focusReturnFrom; // the keyboard focus when the return was asked: moving it cancels

        /// <summary>A popup window opened from the keyboard: its first node takes the keyboard focus once it is drawn.</summary>
        internal void RequestFocusInside(SkiaControl root)
        {
            _focusReturn = null;
            _focusInsideDeadline = DrawnUi.Draw.MonotonicTime.Ms + 1000;
            Volatile.Write(ref _focusInside, root);
        }

        /// <summary>A popup window that had the keyboard closed: the keyboard focus goes back to what opened it, at the frame end.</summary>
        internal void RequestFocusReturn(ISkiaAccessibilityNode node)
        {
            // the reader's node is going away with the popup: a rebuild before the return lands must not send the
            // reader (and the heads' focus with it) to the first node of the page
            ReaderNode = node;
            if (Volatile.Read(ref _focusInside) == null // a menu opening next (Left / Right in a menu bar) wins
                && !_appFocusRequested) // and so does the app's own SetAccessibilityFocus in this frame
            {
                // the control may take input only a moment later (an app that shows it again after the close): wait for it
                _focusReturnDeadline = DrawnUi.Draw.MonotonicTime.Ms + 1000;
                _focusReturnFrom = (node as SkiaControl)?.Superview?.KeyboardFocusNode;
                Volatile.Write(ref _focusReturn, node);
            }
        }

        private SkiaControl? _accessibilityFocusTarget;

        // the next stop that takes the keyboard focus when the control holding it went away
        private SkiaControl? _keyboardHandOff;

        // the last snapshot that held the focused node: where it stood in page order once it left
        private AccessibilityNode[] _focusOrder = Array.Empty<AccessibilityNode>();

        /// <summary>
        /// For heads whose page focus sits on an element of the node (Blazor's overlay): the node with the keyboard focus
        /// left the page (a pin turned to the back of a globe, a row removed) and its element lost the focus. The next
        /// stop in page order takes the keyboard focus at the next frame end, so it never drops to the page itself.
        /// </summary>
        public void HandOffKeyboardFocus(ISkiaAccessibilityNode gone)
        {
            if (StopAfterGone(gone) is SkiaControl next)
            {
                Volatile.Write(ref _keyboardHandOff, next);
                next.Superview?.Update();
            }
        }

        /// <summary>
        /// The stop that takes the focus of <paramref name="gone"/> when it is no longer a stop in the current snapshot (it
        /// left, or it is listed but takes no input: a pin turned to the back of a globe): the next stop after where it
        /// stood, else the last one before. Null while it is still a stop, or when there is none.
        /// </summary>
        public ISkiaAccessibilityNode? StopAfterGone(ISkiaAccessibilityNode gone)
        {
            if (IsScrolledAway(_rowFocus) && IsDescendantOrSelf(gone, _rowFocus!.Cell))
                return null; // a list item scrolled off the screen: nothing takes its focus over
            if (_rowFocus is { } row && IsDescendantOrSelf(gone, row.Cell) && WaitsForReplacement(row))
                return null; // the row with its new data takes it
            var listed = Array.Find(Snapshot, n => ReferenceEquals(n.Source, gone));
            if (listed is { CanInteract: true } && IsTabStop(gone))
                return null;
            var order = listed != null ? Snapshot : _focusOrder;
            return NextStopAfter(order, gone, Snapshot);
        }

        /// <summary>Frame end: the keyboard focus (and its ring) goes to the stop chosen when its control went away.</summary>
        private void ProcessKeyboardHandOff(float scale)
        {
            var next = Interlocked.Exchange(ref _keyboardHandOff, null);
            if (next == null || next.IsDisposed || !IsInSnapshot(next))
                return;
            // something else is moving the focus already: an arrow-key jump in a list scrolling its item in, a control
            // being scrolled into view, a closing popup giving it back to its opener, the app's own request
            if (Volatile.Read(ref _groupRequest) != null || Volatile.Read(ref _reveal) != null
                || Volatile.Read(ref _accessibilityFocusTarget) != null || Volatile.Read(ref _focusReturn) != null)
                return;
            if (next.Superview?.KeyboardFocusNode is { } current && IsInSnapshot(current))
                return;
            next.OnAccessibilityFocused(true);
            FocusFromKeyboard(next, scale);
        }
        private long _accessibilityFocusDeadline;
        private bool _appFocusRing; // the ring showed when the app asked: the control holding it may be gone by the frame end
        private bool _appFocusRequested; // until the frame end: the app said where the focus goes, a popup's return gives way

        /// <summary>
        /// Moves the keyboard and screen-reader focus to <paramref name="control"/> at the end of the next frame, for app
        /// code such as a custom menu that moves its highlight and tells screen readers where it is. A control not drawn
        /// yet gets it once it is, within 3 seconds. The focus ring keeps its state: it shows only if the keyboard is in use.
        /// It wins over the library's own move in the same frame: a popup window closed with the keyboard in it gives the
        /// focus back to its opener unless the app asked for another place. Null cancels a move still waiting.
        /// </summary>
        public void RequestAccessibilityFocus(SkiaControl control)
        {
            _appFocusRequested = true;
            _appFocusRing = control?.Superview?.KeyboardFocusNode != null;
            Volatile.Write(ref _focusReturn, null);
            _accessibilityFocusDeadline = DrawnUi.Draw.MonotonicTime.Ms + 3000;
            Volatile.Write(ref _accessibilityFocusTarget, control);
            control?.Superview?.Update();
        }

        private void ProcessPendingFocus(float scale)
        {
            _appFocusRequested = false;
            var wanted = Volatile.Read(ref _accessibilityFocusTarget);
            if (wanted != null)
            {
                if (wanted.IsDisposed || DrawnUi.Draw.MonotonicTime.Ms > _accessibilityFocusDeadline)
                {
                    _accessibilityFocusTarget = null;
                }
                else
                {
                    Rebuild(scale);
                    if (IsInSnapshot(wanted))
                    {
                        _accessibilityFocusTarget = null;
                        var canvas = wanted.Superview;
                        var ring = _appFocusRing || canvas?.KeyboardFocusNode != null;
                        // no neighbour takes over from a control that went away: the app said where the focus goes
                        Volatile.Write(ref _keyboardHandOff, null);
                        FocusFromKeyboard(wanted, scale);
                        if (!ring && canvas != null)
                            canvas.KeyboardFocusNode = null; // the reader moved, the ring stays hidden
                    }
                    else
                    {
                        wanted.Superview?.Update(); // not drawn yet: look again next frame
                    }
                }
            }

            var inside = Volatile.Read(ref _focusInside);
            if (inside != null)
            {
                if (inside.IsDisposed || DrawnUi.Draw.MonotonicTime.Ms > _focusInsideDeadline)
                {
                    _focusInside = null;
                }
                else
                {
                    Rebuild(scale);
                    foreach (var n in Snapshot)
                    {
                        if (n.Source is SkiaControl { AccessibilityCanInteract: true } source && IsDescendantOrSelf(source, inside))
                        {
                            _focusInside = null;
                            // a list to choose from opens on what is chosen
                            var chosen = n.Role != DrawnUi.Models.Aria.RoleOption ? null : Array.Find(Snapshot, o =>
                                o.Role == n.Role && o.IsPressed == true && o.Source is SkiaControl { AccessibilityCanInteract: true } option
                                && IsDescendantOrSelf(option, inside))?.Source;
                            FocusFromKeyboard(chosen ?? source, scale);
                            break;
                        }
                    }
                }
            }

            var back = Volatile.Read(ref _focusReturn);
            if (back != null)
            {
                var canvas = (back as SkiaControl)?.Superview;
                var moved = canvas?.KeyboardFocusNode is { } now && !ReferenceEquals(now, _focusReturnFrom)
                                                                && !ReferenceEquals(now, back);
                if (back is not SkiaControl { IsDisposed: false } control || moved
                    || DrawnUi.Draw.MonotonicTime.Ms > _focusReturnDeadline)
                {
                    Interlocked.CompareExchange(ref _focusReturn, null, back); // gone, the keyboard went elsewhere, or too late
                }
                else
                {
                    Rebuild(scale); // the closed popup's nodes leave before the focus moves
                    if (control.AccessibilityCanInteract && IsInSnapshot(control))
                    {
                        Interlocked.CompareExchange(ref _focusReturn, null, back);
                        FocusFromKeyboard(back, scale);
                    }
                    else
                    {
                        canvas?.Update(); // not back on screen yet: look again next frame
                    }
                }
            }
        }

        // the ScrollToIndex order keyboard navigation issued last: dropped once the item has focus, or the scroll
        // keeps homing to it (re-issues on stall) and pulls the list back while focus already moved on
        private SkiaScroll? _orderScroll;
        private int _orderIndex = -1;

        // last focused node of each group: where Tab enters the group
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<SkiaControl, ISkiaAccessibilityNode> _groupFocus = new();

        private enum GroupAxis { Vertical, Horizontal, Both }

        /// <summary>
        /// The arrow-key group around <paramref name="control"/>: its nearest ancestor with a composite role
        /// (<see cref="DrawnUi.Models.Aria.IsCompositeRole"/>, e.g. <c>Aria.RoleList</c> on a SkiaStack), and the item of that
        /// group holding the control (one of its children, a cell of a templated layout).
        /// </summary>
        public static bool TryFindGroup(SkiaControl control, out SkiaControl group, out SkiaControl item)
        {
            var child = control;
            var parent = control.Parent as SkiaControl;
            while (parent != null)
            {
                if (DrawnUi.Models.Aria.IsCompositeRole(parent.AccessibilityRole))
                {
                    group = parent;
                    item = child;
                    return true;
                }

                child = parent;
                parent = parent.Parent as SkiaControl;
            }

            group = null!;
            item = null!;
            return false;
        }

        /// <summary>Remembers where keyboard focus is inside its group, so the next Tab into the group lands there.</summary>
        internal void NoteFocus(ISkiaAccessibilityNode? node)
        {
            _rowFocus = RowOf(node as SkiaControl);
            if (node != null)
                _rowLost = null; // the focus is somewhere again
            if (node is SkiaControl control && TryFindGroup(control, out var group, out _))
                _groupFocus.AddOrUpdate(group, node);
        }

        #region Focus inside a recycled row

        // The focus belongs to the item of a templated list, not to the row that shows it (drawnui-cross: same in Rust and
        // React). Scrolled away, the row goes to another item: the focus leaves it, no neighbour takes it, nothing scrolls,
        // and the arrow keys go on from the item.
        private sealed class RowFocus
        {
            public SkiaLayout List = null!;
            public SkiaControl Cell = null!;
            public object? Item;
            public int Index;
            public int Count; // items in the list when Index was right
            public long ReplacedDeadline; // its item was replaced: until when the focus waits for the row showing the new one
        }

        private RowFocus? _rowFocus; // the row that holds the focus
        private RowFocus? _rowLost; // the row that held it until it went to another item

        /// <summary>
        /// The node that had the focus sits in a list row that went to another item: heads with a focus element of their
        /// own (the browser's, the MAUI Windows peer) take it off that node.
        /// </summary>
        internal event Action<ISkiaAccessibilityNode>? RowFocusLost;

        private static RowFocus? RowOf(SkiaControl? control)
        {
            for (var child = control; child?.Parent is SkiaControl parent; child = parent)
            {
                if (parent is SkiaLayout { IsTemplated: true } list)
                    return new RowFocus { List = list, Cell = child, Item = child.BindingContext, Index = IndexOf(list, child), Count = ItemCount(list) };
            }

            return null;
        }

        /// <summary>Where the row's item is in its list now, -1 when it was removed.</summary>
        private static int IndexInSource(RowFocus row)
        {
            var source = row.List.ItemsWindow?.Source ?? row.List.EffectiveItemsSource;
            if (source == null)
                return -1;
            try
            {
                return row.Index >= 0 && row.Index < source.Count && Equals(source[row.Index], row.Item)
                    ? row.Index
                    : source.IndexOf(row.Item);
            }
            catch (ArgumentOutOfRangeException) // the app is changing the list on its own thread
            {
                return -1;
            }
        }

        /// <summary>After the rows were drawn, before the focus ring is: the focus leaves a row that shows another item now.</summary>
        internal void CheckFocusedRow(float scale)
        {
            var row = _rowFocus;
            if (row == null)
                return;

            if (Equals(row.Cell.BindingContext, row.Item))
            {
                if (row.Cell.WasInLastFrame())
                {
                    var at = IndexOf(row.List, row.Cell);
                    if (Equals(ItemInSource(row.List, at), row.Item))
                    {
                        row.Index = at;
                        row.Count = ItemCount(row.List);
                    }

                    return;
                }

                // a row waiting unused with its old item: RebuildLocked decides once it left the snapshot
                if (IndexInSource(row) < 0)
                    FocusReplacement(row, scale);
                return;
            }

            var index = IndexInSource(row);
            if (index < 0)
            {
                if (FocusReplacement(row, scale) || WaitsForReplacement(row))
                    return;

                _rowFocus = RowOf(row.Cell) ?? row; // the item was removed: the focus stays at its place in the list
                return;
            }

            row.Index = index;
            // the rows were dealt again with the item still on screen (one added above it): the focus follows it
            var moved = ItemAt(row.List, index);
            if (moved != null && !ReferenceEquals(moved, row.Cell) && Equals(moved.BindingContext, row.Item)
                && moved.WasInLastFrame() && FindTarget(moved) is { } node)
            {
                var ring = row.List.Superview?.KeyboardFocusNode != null;
                FocusFromKeyboard(node, scale);
                if (!ring && row.List.Superview is { } canvas)
                    canvas.KeyboardFocusNode = null;
                return;
            }

            LoseRow(row);
        }

        private static object? ItemInSource(SkiaLayout list, int index)
        {
            var source = list.ItemsWindow?.Source ?? list.EffectiveItemsSource;
            try
            {
                return source != null && index >= 0 && index < source.Count ? source[index] : null;
            }
            catch (ArgumentOutOfRangeException) // the app is changing the list on its own thread
            {
                return null;
            }
        }

        /// <summary>
        /// The focused item was replaced by another one at its place (fresh data for the same row) and another row shows
        /// it: the focus goes to the same control there. False when the item was removed instead, or no row shows it yet.
        /// </summary>
        private bool FocusReplacement(RowFocus row, float scale)
        {
            if (ItemCount(row.List) != row.Count
                || ItemAt(row.List, row.Index) is not { } next || ReferenceEquals(next, row.Cell) || !next.WasInLastFrame()
                || !Equals(next.BindingContext, ItemInSource(row.List, row.Index)))
                return false;

            var canvas = row.List.Superview;
            var focused = canvas?.KeyboardFocusNode ?? FocusedNode;
            if (focused == null || !IsDescendantOrSelf(focused, row.Cell)
                || (SamePlace((SkiaControl)focused, row.Cell, next) ?? FindTarget(next)) is not { } node)
                return false;

            var ring = canvas?.KeyboardFocusNode != null;
            FocusFromKeyboard(node, scale);
            if (!ring && canvas != null)
                canvas.KeyboardFocusNode = null;
            return true;
        }

        /// <summary>
        /// The focused item was replaced by another one at its place and no row shows that one yet (a list measured in the
        /// background): the focus waits for it, a second at most, instead of going to a neighbour.
        /// </summary>
        private static bool WaitsForReplacement(RowFocus? row)
        {
            if (row == null || IndexInSource(row) >= 0 || ItemCount(row.List) != row.Count || !row.List.WasInLastFrame()
                || ReferenceEquals(ItemAt(row.List, row.Index), row.Cell))
                return false;

            var now = DrawnUi.Draw.MonotonicTime.Ms;
            if (row.ReplacedDeadline == 0)
                row.ReplacedDeadline = now + 1000;
            if (now > row.ReplacedDeadline)
                return false;

            row.List.Update();
            return true;
        }

        /// <summary>The control of <paramref name="to"/> at the place <paramref name="control"/> has in <paramref name="from"/>, null when it cannot take the focus.</summary>
        private static ISkiaAccessibilityNode? SamePlace(SkiaControl control, SkiaControl from, SkiaControl to)
        {
            var found = SamePlaceView(control, from, to);
            return found is { IsAccessibilityElement: true, AccessibilityCanInteract: true } ? found : null;
        }

        private static SkiaControl? SamePlaceView(SkiaControl control, SkiaControl from, SkiaControl to)
        {
            if (ReferenceEquals(control, from))
                return to;
            if (control.Parent is not SkiaControl parent || SamePlaceView(parent, from, to) is not { } same)
                return null;
            var place = parent.Views.IndexOf(control);
            return place >= 0 && place < same.Views.Count ? same.Views[place] : null;
        }

        /// <summary>The focused row was scrolled off the screen: its item is still in the list, and the list is still shown.</summary>
        private static bool IsScrolledAway(RowFocus? row) =>
            row is { Cell: { IsVisible: true, Opacity: > 0 } } && !row.Cell.WasInLastFrame() && row.List.WasInLastFrame()
            && IndexInSource(row) >= 0;

        private void LoseRow(RowFocus row)
        {
            _rowFocus = null;
            _rowLost = row;
            _groupFocus.Remove(row.List); // Tab into the list lands on a row that is on screen

            var canvas = row.List.Superview;
            var ring = canvas?.KeyboardFocusNode;
            var focused = FocusedNode;
            var node = focused ?? ring;
            if (ring != null && IsDescendantOrSelf(ring, row.Cell))
                canvas!.KeyboardFocusNode = null;
            if (ReaderNode is { } reader && IsDescendantOrSelf(reader, row.Cell))
                ReaderNode = null; // the reader is not sent to the top of the page either
            if (focused != null && IsDescendantOrSelf(focused, row.Cell))
            {
                FocusedNode = null;
                focused.OnAccessibilityFocused(false); // a text field lets go of the caret
                FocusChanged?.Invoke(null);
            }

            if (node != null)
                RowFocusLost?.Invoke(node);
        }

        /// <summary>
        /// Arrow keys, Home / End, PageUp / PageDown while nothing has the focus because its list item was scrolled away: they
        /// go on from that item, which its list scrolls in. Enter and Space while the focus is on its way to an item activate
        /// that one. False when there is no such item: the key is not ours.
        /// </summary>
        public bool MoveFromLostRow(InputKey key)
        {
            if (key is InputKey.Enter or InputKey.Space)
                return ActivateOnArrival();

            var row = _rowLost;
            if (row == null || row.List.IsDisposed || !DrawnUi.Models.Aria.IsCompositeRole(row.List.AccessibilityRole)
                || !row.List.WasInLastFrame() || IsOutsideModal(row.List))
                return false;

            var index = IndexInSource(row);
            return MoveFrom(row.List, row.Cell, index >= 0 ? index : Math.Min(row.Index, ItemCount(row.List) - 1), key);
        }

        /// <summary>
        /// For the heads: where Tab starts among <paramref name="stops"/> while nothing has the focus. Before the first stop
        /// (Shift+Tab: after the last), or at the rows on screen of the list whose focused item was scrolled away. With
        /// <paramref name="from"/>, a node in focus that is no stop any more (a button that disabled itself), from its place
        /// in the page.
        /// </summary>
        public int TabStart(IEnumerable<ISkiaAccessibilityNode?> stops, bool forward, ISkiaAccessibilityNode? from = null)
        {
            var list = stops.ToList();
            if (from != null)
            {
                var order = IsInSnapshot(from) ? Snapshot : _focusOrder;
                int Place(ISkiaAccessibilityNode? node) => Array.FindIndex(order, n => ReferenceEquals(n.Source, node));

                var place = Place(from);
                if (place >= 0)
                {
                    var before = list.FindLastIndex(stop => Place(stop) is var at && at >= 0 && at < place);
                    return forward ? before : before + 1;
                }
            }

            if (_rowLost is { } row)
            {
                bool Inside(ISkiaAccessibilityNode? node) => node != null && IsDescendantOrSelf(node, row.List);

                var at = forward ? list.FindIndex(Inside) : list.FindLastIndex(Inside);
                if (at >= 0)
                    return forward ? at - 1 : at + 1;
            }

            return forward ? -1 : list.Count;
        }

        #endregion

        /// <summary>
        /// Whether Tab / Shift+Tab stop on this node. A group of items (<see cref="TryFindGroup"/>) is one Tab stop,
        /// like a native list: its current item, the one keyboard focus last had there (else the group's first usable
        /// node), plus the controls inside that same item, then Tab leaves the group. The arrow keys move between items.
        /// Every node outside a group is a stop.
        /// </summary>
        public bool IsTabStop(ISkiaAccessibilityNode? node)
        {
            // an open popup window keeps the keyboard: Tab never leaves it, as with native menus
            if (KeyboardScope is { } scope && (node == null || !IsDescendantOrSelf(node, scope)))
                return false;

            if (node is not SkiaControl control || !TryFindGroup(control, out var group, out var item))
                return true;

            SkiaControl? stopItem = null;
            if (_groupFocus.TryGetValue(group, out var remembered) && remembered is SkiaControl current
                && !current.IsDisposed && current.AccessibilityCanInteract && IsInSnapshot(current)
                && TryFindGroup(current, out var currentGroup, out var currentItem) && ReferenceEquals(currentGroup, group))
            {
                stopItem = currentItem;
            }
            else
            {
                foreach (var n in Snapshot)
                {
                    if (n.Source is SkiaControl s && s.AccessibilityCanInteract
                        && TryFindGroup(s, out var g, out var i) && ReferenceEquals(g, group))
                    {
                        stopItem = i;
                        break;
                    }
                }
            }

            return stopItem == null || ReferenceEquals(item, stopItem);
        }

        /// <summary>
        /// The Tab stop after <paramref name="from"/> in reading order (<see cref="IsTabStop"/>, interactive nodes only),
        /// or the one before it for Shift+Tab. Null past either end: keyboard focus leaves the drawn nodes and the next
        /// Tab starts over. From a node that is no stop it goes on from its place in the page. The order the MAUI Windows
        /// and WPF accessibility peers walk, for heads that have no such layer (MAUI Mac Catalyst).
        /// </summary>
        public ISkiaAccessibilityNode? NextTabStop(ISkiaAccessibilityNode? from, bool forward)
        {
            var stops = new List<ISkiaAccessibilityNode>();
            foreach (var n in Snapshot)
            {
                if (n.Source is { AccessibilityCanInteract: true } source && IsTabStop(source))
                    stops.Add(source);
            }

            var current = from == null ? -1 : stops.IndexOf(from);
            if (current < 0)
                current = TabStart(stops, forward, from);
            var next = forward ? current + 1 : current - 1;
            if ((KeyboardScope != null || ActiveModal != null) && stops.Count > 0)
                next = (next + stops.Count) % stops.Count; // inside an open popup Tab goes round, it never leaves
            return next >= 0 && next < stops.Count ? stops[next] : null;
        }

        /// <summary>
        /// Tab along a templated list whose cells are made on demand (recycled, a large ItemsSource), as WinUI's ListView:
        /// the next item in Tab order is the next item of the list, also when its cell does not exist yet. When Tab from
        /// an item would skip the items after it (or Tab from outside would skip the first, Shift+Tab the last), the list
        /// is scrolled so that item is made and it gets the focus at a later frame end. True when that was started. Not
        /// for a list with a composite role: it is one Tab stop walked with the arrows (<see cref="MoveInGroup"/>).
        /// </summary>
        public bool TabThroughList(ISkiaAccessibilityNode? from, ISkiaAccessibilityNode? next, bool forward)
        {
            var fromList = ListOf(from as SkiaControl, out var fromItem);
            var nextList = ListOf(next as SkiaControl, out var nextItem);
            SkiaLayout list;
            int target;
            if (fromList != null)
            {
                var index = IndexOf(fromList, fromItem!);
                target = index + (forward ? 1 : -1);
                if (target < 0 || target >= ItemCount(fromList))
                    return false; // leaving the list past its end: the usual next stop
                if (ReferenceEquals(nextList, fromList)
                    && (ReferenceEquals(nextItem, fromItem) || IndexOf(fromList, nextItem!) == target))
                    return false; // the next stop is in this item or the next one: nothing skipped
                list = fromList;
            }
            else if (nextList != null)
            {
                if (ReferenceEquals(_rowLost?.List, nextList))
                    return false; // its focused item was scrolled away: the row on screen, not the list's first item
                target = forward ? 0 : ItemCount(nextList) - 1;
                if (target < 0 || IndexOf(nextList, nextItem!) == target)
                    return false;
                list = nextList;
            }
            else
                return false;

            lock (_groupRequestLock)
            {
                _groupRequest = new GroupFocusRequest
                {
                    Group = list,
                    Scroll = FindScroll(list),
                    Index = target,
                    Step = forward ? 1 : -1,
                    Last = !forward,
                    Deadline = DrawnUi.Draw.MonotonicTime.Ms + 3000,
                };
            }

            list.Superview?.Update();
            return true;
        }

        /// <summary>The templated list (not an arrow-key group) whose cell holds <paramref name="control"/>, and that cell.</summary>
        private static SkiaLayout? ListOf(SkiaControl? control, out SkiaControl? cell)
        {
            cell = null;
            if (control == null || TryFindGroup(control, out _, out _))
                return null;
            for (var child = control; child?.Parent is SkiaControl parent; child = parent)
            {
                if (parent is SkiaLayout { IsTemplated: true } list and not DrawnUi.Controls.SkiaCarousel) // Tab leaves a carousel after its current slide
                {
                    cell = child;
                    return list;
                }
            }
            return null;
        }

        /// <summary>Whether <paramref name="node"/> is in the current <see cref="Snapshot"/>.</summary>
        internal bool IsInSnapshot(ISkiaAccessibilityNode node)
        {
            foreach (var n in Snapshot)
            {
                if (ReferenceEquals(n.Source, node))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Moves keyboard focus between the items of the group around <paramref name="focused"/> (<see cref="TryFindGroup"/>),
        /// by item index like a native list: Down / Up in a Column, Right / Left in a Row, all four in a Wrap, a Grid or a
        /// Split layout (Up / Down by one row), Home / End to the first / last item, PageDown / PageUp by one viewport of the
        /// scroll around it. No wrap at the ends. The target is the item itself when it is an interactive node, else its
        /// first interactive node; items the pointer cannot use are skipped. An item not realized yet (recycled cells, large
        /// windowed ItemsSource) is scrolled in with ScrollToIndex when the group is the scroll's content, and focused once drawn.
        /// Returns true when the key belongs to the group.
        /// </summary>
        public bool MoveInGroup(SkiaControl focused, InputKey key)
        {
            if (!TryFindGroup(focused, out var group, out var item))
                return false;

            return MoveFrom(group, item, IndexOf(group, item), key);
        }

        /// <param name="group">The arrow-key group.</param>
        /// <param name="item">One of its items, for the size of a row.</param>
        /// <param name="current">The index the key goes on from.</param>
        /// <param name="key">The key.</param>
        private bool MoveFrom(SkiaControl group, SkiaControl item, int current, InputKey key)
        {
            var scroll = FindScroll(group);
            var axis = AxisOf(group);
            var count = ItemCount(group);

            lock (_groupRequestLock)
            {
                if (_groupRequest != null && ReferenceEquals(_groupRequest.Group, group))
                    current = _groupRequest.Index;
            }
            if (current < 0 || count < 1)
                return false;

            var row = axis == GroupAxis.Both ? RowLength(group, item) : 1;
            var vertical = axis != GroupAxis.Horizontal;

            int target, step;
            if (group is SkiaLayout { Type: LayoutType.Masonry } masonry
                && MasonryTarget(masonry, current, key, scroll) is var masonryTarget and >= 0)
            {
                target = masonryTarget;
                step = key is InputKey.ArrowDown or InputKey.ArrowRight or InputKey.PageDown ? 1 : -1;
            }
            else
            switch (key)
            {
                case InputKey.ArrowDown when axis == GroupAxis.Vertical:
                case InputKey.ArrowRight when axis != GroupAxis.Vertical:
                    target = current + 1;
                    step = 1;
                    break;
                case InputKey.ArrowUp when axis == GroupAxis.Vertical:
                case InputKey.ArrowLeft when axis != GroupAxis.Vertical:
                    target = current - 1;
                    step = -1;
                    break;
                case InputKey.ArrowDown when axis == GroupAxis.Both:
                    target = Math.Min(count - 1, current + row);
                    step = 1;
                    break;
                case InputKey.ArrowUp when axis == GroupAxis.Both:
                    target = Math.Max(0, current - row);
                    step = -1;
                    break;
                case InputKey.Home:
                    target = 0;
                    step = 1;
                    break;
                case InputKey.End:
                    target = count - 1;
                    step = -1;
                    break;
                case InputKey.PageDown when scroll != null:
                    target = Math.Min(count - 1, current + PageSize(scroll, item, vertical) * row);
                    step = 1;
                    break;
                case InputKey.PageUp when scroll != null:
                    target = Math.Max(0, current - PageSize(scroll, item, vertical) * row);
                    step = -1;
                    break;
                default:
                    return false;
            }

            // KeyboardWrap on the group: the arrows go round, the last item to the first and back
            if (group.KeyboardWrap && key is InputKey.ArrowDown or InputKey.ArrowUp or InputKey.ArrowLeft or InputKey.ArrowRight
                && (target < 0 || target >= count))
                target = target < 0 ? count - 1 : 0;

            if (target < 0 || target >= count || target == current)
                return true; // at the end of the group nothing happens, the key still belongs to it

            lock (_groupRequestLock)
            {
                _groupRequest = new GroupFocusRequest
                {
                    Group = group,
                    Scroll = scroll,
                    Index = target,
                    Step = step,
                    Deadline = DrawnUi.Draw.MonotonicTime.Ms + 3000,
                };
            }

            // resolved at the end of the next frame, on the rendering side, together with the snapshot
            group.Superview?.Update();
            return true;
        }

        /// <summary>
        /// Target of an arrow or page key in a Masonry group, from the placed items: its columns have uneven heights, so
        /// the item Split places later is rarely under the focused one. Up / Down go to the previous / next item of the
        /// same column, Left / Right to the item of the neighbour column nearest in height, PageUp / PageDown one viewport
        /// along the column. <paramref name="current"/> when there is no item that way, -1 for other keys or no placement.
        /// </summary>
        private static int MasonryTarget(SkiaLayout masonry, int current, InputKey key, SkiaScroll? scroll)
        {
            if (key is not (InputKey.ArrowDown or InputKey.ArrowUp or InputKey.ArrowLeft or InputKey.ArrowRight
                or InputKey.PageDown or InputKey.PageUp))
                return -1;

            var cells = masonry.GetStackStructure()?.GetChildren().Where(c => c != null && c.ControlIndex >= 0).ToList();
            var focused = cells?.FirstOrDefault(c => c.ControlIndex == current);
            if (focused == null)
                return -1;

            var rect = focused.Destination;
            var column = cells.Where(c => c.Column == focused.Column).OrderBy(c => c.Destination.Top).ToList();
            ControlInStack? found = key switch
            {
                InputKey.ArrowDown => column.FirstOrDefault(c => c.Destination.Top > rect.Top),
                InputKey.ArrowUp => column.LastOrDefault(c => c.Destination.Top < rect.Top),
                InputKey.ArrowRight or InputKey.ArrowLeft => cells
                    .Where(c => c.Column == focused.Column + (key == InputKey.ArrowRight ? 1 : -1))
                    .MinBy(c => Math.Abs(c.Destination.MidY - rect.MidY)),
                InputKey.PageDown when scroll != null => column.LastOrDefault(c => c.Destination.Top > rect.Top
                    && c.Destination.Top <= rect.Top + scroll.Viewport.Pixels.Height) ?? column.FirstOrDefault(c => c.Destination.Top > rect.Top),
                InputKey.PageUp when scroll != null => column.FirstOrDefault(c => c.Destination.Top < rect.Top
                    && c.Destination.Top >= rect.Top - scroll.Viewport.Pixels.Height) ?? column.LastOrDefault(c => c.Destination.Top < rect.Top),
                _ => null,
            };

            if (found == null && key is InputKey.PageDown or InputKey.PageUp && scroll == null)
                return -1;

            return found?.ControlIndex ?? current;
        }

        private static SkiaScroll? FindScroll(SkiaControl group)
        {
            var parent = group.Parent as SkiaControl;
            while (parent != null && parent is not SkiaScroll)
                parent = parent.Parent as SkiaControl;
            return parent as SkiaScroll;
        }

        private static GroupAxis AxisOf(SkiaControl group) => group switch
        {
            SkiaLayout { Type: LayoutType.Column, Split: <= 1 } => GroupAxis.Vertical,
            SkiaLayout { Type: LayoutType.Row } => GroupAxis.Horizontal,
            SkiaLayout { Type: LayoutType.Absolute } => GroupAxis.Vertical,
            SkiaLayout => GroupAxis.Both,
            _ => GroupAxis.Vertical,
        };

        /// <summary>
        /// Items per row of a 2D group: Split when set, else the drawn items sharing the first drawn row. Not the row of
        /// <paramref name="item"/>: a short last row (12 tiles, 10 per row) made Up from 12 land on 10 instead of 2.
        /// </summary>
        private static int RowLength(SkiaControl group, SkiaControl item)
        {
            if (group is SkiaLayout { Split: > 1 } split)
                return split.Split;

            var top = SKRect.Empty;
            foreach (var child in group.Views)
            {
                top = child.GetAccessibilityPixelRect();
                if (!top.IsEmpty)
                    break;
            }

            if (top.IsEmpty)
                return 1;

            var count = 0;
            foreach (var child in group.Views)
            {
                var r = child.GetAccessibilityPixelRect();
                if (!r.IsEmpty && Math.Abs(r.MidY - top.MidY) < top.Height / 2)
                    count++;
            }

            return Math.Max(1, count);
        }

        // Item indices are global: a templated layout with a built-in source window (large ItemsSource) realizes a window
        // of it, its cells carry window-local indices, and ScrollToIndex takes global ones and rebases the window.

        private static int ItemCount(SkiaControl group) =>
            group is SkiaLayout { IsTemplated: true } list
                ? list.ItemsWindow?.Source?.Count ?? list.EffectiveItemsSource?.Count ?? 0
                : group.Views.Count;

        private static int IndexOf(SkiaControl group, SkiaControl item) =>
            group is SkiaLayout { IsTemplated: true } list
                ? item.ContextIndex + (list.ItemsWindow?.WindowStart ?? 0)
                : group.Views.IndexOf(item);

        private static SkiaControl? ItemAt(SkiaControl group, int index)
        {
            if (group is SkiaLayout { IsTemplated: true } list)
            {
                var local = index - (list.ItemsWindow?.WindowStart ?? 0);
                return local >= 0 ? list.ChildrenFactory?.GetCellInUseOrNull(local) : null;
            }

            return index >= 0 && index < group.Views.Count ? group.Views[index] : null;
        }

        private static int PageSize(SkiaScroll scroll, SkiaControl item, bool vertical)
        {
            var viewport = vertical ? scroll.Viewport.Units.Height : scroll.Viewport.Units.Width;
            var size = vertical ? item.MeasuredSize.Units.Height : item.MeasuredSize.Units.Width;
            return size > 0 ? Math.Max(1, (int)(viewport / size)) : 1;
        }

        /// <summary>The item itself when it is an interactive node, else its first interactive node in tree order.</summary>
        private static ISkiaAccessibilityNode? FindTarget(SkiaControl item)
        {
            if (item.IsAccessibilityElement && item.AccessibilityCanInteract)
                return item;

            foreach (var child in item.Views)
            {
                var found = FindTarget(child);
                if (found != null)
                    return found;
            }

            return null;
        }

        /// <summary>The item's last interactive node in tree order (its deepest last one), else the item itself when it is one.</summary>
        private static ISkiaAccessibilityNode? FindLastTarget(SkiaControl item)
        {
            for (var i = item.Views.Count - 1; i >= 0; i--)
            {
                var found = FindLastTarget(item.Views[i]);
                if (found != null)
                    return found;
            }

            return item.IsAccessibilityElement && item.AccessibilityCanInteract ? item : null;
        }

        private void ScrollToItem(GroupFocusRequest request)
        {
            // ScrollToIndex speaks item indices of the scroll's own content (global ones for a windowed source)
            if (request.Scroll != null && ReferenceEquals(request.Scroll.Content, request.Group))
            {
                request.Scroll.ScrollToIndex(request.Index, true,
                    request.Step > 0 ? RelativePositionType.End : RelativePositionType.Start);
                _orderScroll = request.Scroll;
                _orderIndex = request.Scroll.PendingScrollToIndex;
            }
        }

        /// <summary>Frame end: focus the requested item once it is drawn, skipping items that cannot take input.</summary>
        private void ProcessGroupFocus(float scale)
        {
            var request = Volatile.Read(ref _groupRequest); // every frame: no lock for the common empty case
            if (request == null)
                return;

            SkiaControl? CellAt(int index)
            {
                var item = ItemAt(request.Group, index);
                // a recycled cell still mapped to this slot while the list scrolls, but bound to another item
                return item != null && IndexOf(request.Group, item) == index ? item : null;
            }

            // a hidden item (IsVisible false, transparent) is never drawn: skip it at once like one that takes no input,
            // instead of waiting for it to be drawn
            static bool Hidden(SkiaControl item) => !item.IsVisible || item.Opacity <= 0;

            var cell = CellAt(request.Index);
            while (cell != null && (Hidden(cell) || cell.WasInLastFrame()))
            {
                var node = Hidden(cell) ? null : request.Last ? FindLastTarget(cell) : FindTarget(cell);
                if (node != null)
                {
                    ClearGroupRequest(request);
                    FocusFromKeyboard(node, scale);
                    if (request.Activate)
                        MainThread.BeginInvokeOnMainThread(() => Activate(node)); // app code runs where a key press runs it
                    return;
                }

                // this item cannot take input: go on to the next one in the same direction
                request.Index += request.Step;
                if (request.Index < 0 || request.Index >= ItemCount(request.Group))
                {
                    ClearGroupRequest(request);
                    return;
                }

                request.Deadline = DrawnUi.Draw.MonotonicTime.Ms + 3000;
                request.ScrollIssued = false;
                cell = CellAt(request.Index);
            }

            if (DrawnUi.Draw.MonotonicTime.Ms > request.Deadline || request.Group.IsDisposed)
            {
                ClearGroupRequest(request);
                return;
            }

            if (!request.ScrollIssued)
            {
                request.ScrollIssued = true;
                if (ItemAt(request.Group, request.Index) is not { } next || !next.WasInLastFrame())
                    ScrollToItem(request);
            }

            request.Group.Superview?.Update(); // keep frames coming until the item is drawn
        }

        private void ClearGroupRequest(GroupFocusRequest request)
        {
            lock (_groupRequestLock)
            {
                if (ReferenceEquals(_groupRequest, request))
                    _groupRequest = null;
            }
        }

        /// <summary>
        /// Starts keyboard navigation as the first Tab or Shift+Tab does: the keyboard focus goes to the first Tab
        /// stop, or the last when <paramref name="forward"/> is false, and the heads follow (the web overlay moves the
        /// browser focus there). Used by heads whose keys arrive through KeyboardManager, for
        /// <see cref="DrawnView.ArrowsStartKeyboardNavigation"/>. False when there is no Tab stop.
        /// </summary>
        public bool FocusFirstTabStop(bool forward, float scale)
        {
            RefreshIfStale(scale);
            if (NextTabStop(null, forward) is not { } first)
                return false;
            FocusFromKeyboard(first, scale);
            return true;
        }

        private void FocusFromKeyboard(ISkiaAccessibilityNode node, float scale)
        {
            // the item is here: our scroll order is done, EnsureVisible below positions it
            if (_orderScroll != null)
            {
                _orderScroll.CancelScrollToIndex(_orderIndex);
                _orderScroll = null;
                _orderIndex = -1;
            }

            // the heads look the node up in the snapshot: make sure it is there now, not within the rebuild interval
            Rebuild(scale);

            if (node is SkiaControl control)
            {
                SkiaScroll.EnsureVisible(control);
                if (control.Superview is { } canvas)
                    canvas.KeyboardFocusNode = node;
            }

            NoteFocus(node);
            FocusedNode = node;
            FocusChanged?.Invoke(node);
            KeyboardFocusRequested?.Invoke(node);
        }

        #endregion

        public void NotifyFocused(ISkiaAccessibilityNode? node)
        {
            if (ReferenceEquals(FocusedNode, node)) return;
            NoteFocus(node);
            FocusedNode = node;
            if (node != null && IsInSnapshot(node))
                _focusOrder = Snapshot;
            FocusChanged?.Invoke(node);
        }

        public void Register(ISkiaAccessibilityNode node)
        {
            _nodes.TryAdd(node, 0);
            _dirty = true;
        }

        public void NotifyUpdated(ISkiaAccessibilityNode node)
        {
            if (!_nodes.ContainsKey(node)) return;
            if (!_dirty) _dirty = true;
            // Live regions bypass the snapshot rate-limit: announce the value now and rebuild the snapshot (web overlays,
            // what a reader reads when it walks there) on the next frame.
            if (!string.IsNullOrEmpty(node.AccessibilityLive))
            {
                ForceRebuildOnNextFrame();
                LiveRegionUpdated?.Invoke(node);
            }
        }

        public void ForceRebuildOnNextFrame()
        {
            _lastRebuildTick = 0;
            _dirty = true;
        }

        public void Unregister(ISkiaAccessibilityNode node)
        {
            if (_nodes.TryRemove(node, out _))
            {
                node.OnAccessibilityUnregistered();
                _dirty = true;
            }
        }

        public void UnregisterSubtree(ISkiaAccessibilityNode root) => TakeSubtree(root);

        /// <summary>Unregisters the nodes of a subtree and returns them, null when it had none.</summary>
        internal List<ISkiaAccessibilityNode>? TakeSubtree(ISkiaAccessibilityNode root)
        {
            List<ISkiaAccessibilityNode>? taken = null;
            foreach (var key in _nodes.Keys)
            {
                if (IsDescendantOrSelf(key, root) && _nodes.TryRemove(key, out _))
                {
                    key.OnAccessibilityUnregistered();
                    (taken ??= new()).Add(key);
                }
            }
            if (taken != null) _dirty = true;
            return taken;
        }

        // the thread drawing a frame now, 0 between frames; how many frames started
        private int _frameThread;
        private int _framesStarted;

        /// <summary>
        /// A frame starts drawing. Until it ends, a control it has not reached yet looks like one that left the screen
        /// (<see cref="SkiaControl.WasInLastFrame"/>), so no other thread may publish a snapshot meanwhile.
        /// </summary>
        internal void OnFrameStart()
        {
            Interlocked.Increment(ref _framesStarted);
            Volatile.Write(ref _frameThread, Environment.CurrentManagedThreadId);
        }

        /// <summary>
        /// Called from DrawnView.OnFinalizeRendering. Rebuilds snapshot at most once per MinUpdateIntervalMs,
        /// also when no node changed: drawn frames can move nodes (scrolling, animations), and the snapshot
        /// rects follow them. Silent when nothing differs, free when no node is registered.
        /// </summary>
        internal void OnFrameEnd(float scale)
        {
            Volatile.Write(ref _frameThread, 0);
            if (ModalsMaybe || ActiveModal != null)
                UpdateActiveModal();
            ProcessPendingFocus(scale);
            ProcessKeyboardHandOff(scale);
            ProcessGroupFocus(scale);
            ProcessReveal();

            if (!_dirty && _nodes.IsEmpty) return;

            var now = DrawnUi.Draw.MonotonicTime.Ms;
            if (now - _lastRebuildTick < MinUpdateIntervalMs)
            {
                if (!_stale)
                {
                    _stale = true;
                    RebuildSkipped?.Invoke(MinUpdateIntervalMs - (now - _lastRebuildTick));
                }
                return;
            }

            Rebuild(scale);
        }

        /// <summary>
        /// Rebuilds the snapshot now when frames were drawn since the last rebuild (the <see cref="MinUpdateIntervalMs"/>
        /// rate limit skipped them), so keyboard navigation never walks the nodes of a page that just left the screen
        /// while the canvas sits idle. Free when the snapshot is current, draws no frame. Call it on the thread that
        /// renders the canvas, or on any thread when rebuilds are rare (it is serialized; MAUI Windows renders on a worker).
        /// True when the snapshot changed.
        /// </summary>
        public bool RefreshIfStale(float scale)
        {
            if (!_stale)
                return false;

            // another thread is in the middle of a frame: that frame's end rebuilds
            var drawing = Volatile.Read(ref _frameThread);
            if (drawing != 0 && drawing != Environment.CurrentManagedThreadId)
            {
                _lastRebuildTick = 0;
                return false;
            }

            var before = Snapshot;
            Rebuild(scale);
            return !ReferenceEquals(before, Snapshot);
        }

        // a head may rebuild a stale snapshot off its rendering thread (MAUI Windows renders on a worker): one at a time
        private readonly object _rebuildLock = new();

        private void Rebuild(float scale)
        {
            lock (_rebuildLock)
                RebuildLocked(scale);
        }

        private void RebuildLocked(float scale)
        {
            var before = Snapshot;
            var frames = Volatile.Read(ref _framesStarted);
            _dirty = false;
            _stale = false;
            _lastRebuildTick = DrawnUi.Draw.MonotonicTime.Ms;

            _sortBuffer.Clear();
            var modal = ActiveModal;
            var modalNode = FindModalNode(modal);
            ActiveModalNode = modalNode;
            foreach (var node in _nodes.Keys)
            {
                // a nameless modal around a named dialog: readers meet the named one only (drawnui-cross 6bs)
                if (modal != null && !ReferenceEquals(modalNode, modal) && ReferenceEquals(node, modal))
                    continue;
                // not drawn (hidden or transparent): not heard, as in DrawnUI for Rust and DrawnUi.React
                if (node is not SkiaControl control || !control.IsVisible || control.Opacity <= 0 || control.IsDisposed)
                    continue;
                // a modal overlay is shown: only its own nodes, and those of popup windows opened over it
                if (modal != null && !IsDescendantOrSelf(control, modal) && !IsInPopupWindow(control))
                    continue;
                // not drawn: an ancestor is hidden (e.g. the root page kept mounted under a pushed page)
                if (IsHiddenByAncestor(control))
                    continue;
                var px = node.GetAccessibilityPixelRect();
                // not drawn because it is scrolled out of a drawn scroll's viewport: still on the page, listed with no
                // rect (Tab reaches it and the scroll brings it into view, as browsers do)
                if ((px.Width <= 0 || px.Height <= 0) && !ScrolledOut(control))
                    continue;
                // in the part of a drawer that is slid away: not heard until the drawer opens (its header stays)
                if (InClosedDrawer(control, px))
                    continue;
                // on another slide than the current one (a neighbour peeking in at the side): reached by turning the carousel
                if (InOtherSlide(control))
                    continue;
                _sortBuffer.Add((node, px));
            }

            OrderLocked();

            var snapshot = BuildSaidOnce(scale);

            // a frame started on another thread meanwhile: half of these nodes may be missing, that frame's end rebuilds
            if (frames != Volatile.Read(ref _framesStarted))
            {
                _lastRebuildTick = 0;
                _dirty = true;
                _stale = true;
                return;
            }

            // same nodes, same metadata, same rects: keep the old array and stay silent, so platform layers
            // do not raise StructureChanged (and AT does not re-traverse the tree) once per interval for nothing
            if (Same(snapshot, Snapshot))
                return;

            Snapshot = snapshot;
            // the last order that still held the focused node: where it stood if it leaves (rebuilds follow each other
            // while things move, so the snapshot just before may already be without it)
            if (FocusedNode is { } held && Array.FindIndex(snapshot, n => ReferenceEquals(n.Source, held)) >= 0)
                _focusOrder = snapshot;
            else if (FocusedNode != null && IsScrolledAway(_rowFocus))
                LoseRow(_rowFocus!); // before the heads drop its element: with a screen reader or without
            Changed?.Invoke();

            if (FocusedNode is { } waiting && Array.FindIndex(snapshot, n => ReferenceEquals(n.Source, waiting)) < 0
                && WaitsForReplacement(_rowFocus))
            {
                _dirty = true; // looked at again once the row is there, or the wait is over
                return;
            }

            if (!IsScreenReaderRunning())
            {
                // no screen reader to strand: a focus whose control left goes to nothing, as in browsers, so the keys
                // belong to the app again (a game screen) until the next Tab or arrow starts navigation
                ReaderNode = null;
                var focused = FocusedNode;
                if (focused != null && Array.FindIndex(snapshot, n => ReferenceEquals(n.Source, focused)) < 0)
                {
                    var keyboard = ReferenceEquals((focused as SkiaControl)?.Superview?.KeyboardFocusNode, focused);
                    FocusedNode = null;
                    FocusChanged?.Invoke(null);

                    // the keyboard was on it (a pin turned to the back of a globe, a row removed): the next stop in page
                    // order takes the focus at the next frame end, so it never drops to nothing (the page body on the web)
                    if (keyboard && NextStopAfter(before, focused, snapshot) is SkiaControl next)
                    {
                        Volatile.Write(ref _keyboardHandOff, next);
                        next.Superview?.Update();
                    }
                }
                return;
            }

            var reader = ReaderNode;
            if (reader != null && Array.FindIndex(snapshot, n => ReferenceEquals(n.Source, reader)) < 0)
            {
                var next = Array.Find(snapshot, n => InSameCarousel(n.Source, reader) && (n.CanInteract || !string.IsNullOrEmpty(n.Label)))
                           ?? Array.Find(snapshot, n => n.CanInteract || !string.IsNullOrEmpty(n.Label));
                ReaderNode = next?.Source;
                if (next != null)
                    ReaderRefocusRequested?.Invoke(next);
            }
        }

        /// <summary>
        /// The Tab stop that followed <paramref name="gone"/> in the <paramref name="before"/> order and is still in
        /// <paramref name="now"/>; when none follows, the last one before it.
        /// </summary>
        private ISkiaAccessibilityNode? NextStopAfter(AccessibilityNode[] before, ISkiaAccessibilityNode gone, AccessibilityNode[] now)
        {
            bool Usable(ISkiaAccessibilityNode? node) =>
                node is { AccessibilityCanInteract: true } && IsTabStop(node)
                && Array.FindIndex(now, n => ReferenceEquals(n.Source, node)) >= 0;

            // its carousel turned: the first control of the slide that came
            if (Array.Find(now, n => InSameCarousel(n.Source, gone) && Usable(n.Source))?.Source is { } onSlide)
                return onSlide;

            var at = Array.FindIndex(before, n => ReferenceEquals(n.Source, gone));
            if (at < 0)
                return null;

            for (var i = at + 1; i < before.Length; i++)
            {
                if (Usable(before[i].Source))
                    return before[i].Source;
            }
            for (var i = at - 1; i >= 0; i--)
            {
                if (Usable(before[i].Source))
                    return before[i].Source;
            }
            return null;
        }

        /// <summary>
        /// Every name is said once (drawnui-cross 6c rule 1, as DrawnUI for Rust and React). A text or heading whose nearest
        /// node above is a control with the same name is left out: the control says it (a button and its caption). A node
        /// that takes no input and holds such a text keeps its place without a name of its own: the text says it (a card and
        /// its title). Selectable text always stays itself.
        /// </summary>
        private AccessibilityNode[] BuildSaidOnce(float scale)
        {
            var count = _sortBuffer.Count;
            _parentBuffer.Clear();
            for (int i = 0; i < count; i++)
                _parentBuffer[_sortBuffer[i].Node] = null;
            for (int i = 0; i < count; i++)
            {
                var node = _sortBuffer[i].Node;
                IDrawnBase? up = (node as SkiaControl)?.Parent;
                while (up is SkiaControl p && !_parentBuffer.ContainsKey(p))
                    up = p.Parent;
                _parentBuffer[node] = up as ISkiaAccessibilityNode;
            }

            var list = new List<AccessibilityNode>(count);
            for (int i = 0; i < count; i++)
            {
                var node = _sortBuffer[i].Node;
                var parent = _parentBuffer[node];
                if (parent != null && parent.AccessibilityCanInteract && SaysName(node, parent))
                    continue;
                // the texts inside a button, a radio, a tab... are its look: its name says them (a control nested in it
                // stays reachable)
                if (InsidePresentational(node))
                    continue;

                var built = AccessibilityNode.From(node, _sortBuffer[i].Rect, scale);
                // a dialog keeps its name even when its title says it too (aria-labelledby): readers announce the
                // dialog by name on entry, then read the title in its place
                if (!built.CanInteract && !string.IsNullOrEmpty(built.Label)
                    && built.Role != DrawnUi.Models.Aria.RoleDialog && built.Role != "alertdialog")
                {
                    foreach (var pair in _parentBuffer)
                    {
                        if (ReferenceEquals(pair.Value, node) && SaysName(pair.Key, node))
                        {
                            built = built with { Label = null, NamedByChild = true };
                            break;
                        }
                    }
                }

                list.Add(built);
            }

            return list.ToArray();
        }

        private readonly Dictionary<ISkiaAccessibilityNode, ISkiaAccessibilityNode?> _parentBuffer = new();

        /// <summary>
        /// A node that takes no input, inside a node whose children are presentational (see
        /// <see cref="DrawnUi.Models.Aria.ChildrenArePresentational"/>). Selectable text always stays itself.
        /// </summary>
        private bool InsidePresentational(ISkiaAccessibilityNode node)
        {
            if (DrawnUi.Models.Aria.IsInteractiveRole(node.AccessibilityRole) || node is SkiaLabel { AccessibilityTextSelectable: true })
                return false;
            for (var up = _parentBuffer[node]; up != null; up = _parentBuffer.TryGetValue(up, out var next) ? next : null)
            {
                if (DrawnUi.Models.Aria.ChildrenArePresentational(up.AccessibilityRole))
                    return true;
            }
            return false;
        }

        /// <summary>A plain (not selectable) text or heading with the same name as <paramref name="owner"/>.</summary>
        private static bool SaysName(ISkiaAccessibilityNode text, ISkiaAccessibilityNode owner) =>
            (text.AccessibilityRole == DrawnUi.Models.Aria.RoleText || text.AccessibilityRole == DrawnUi.Models.Aria.RoleHeading)
            && text is not SkiaLabel { AccessibilityTextSelectable: true }
            && !string.IsNullOrEmpty(owner.AccessibilityLabel)
            && text.AccessibilityLabel == owner.AccessibilityLabel;

        private static bool Same(AccessibilityNode[] a, AccessibilityNode[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                var x = a[i];
                var y = b[i];
                if (!ReferenceEquals(x.Source, y.Source)
                    || x.Label != y.Label || x.Hint != y.Hint || x.Role != y.Role
                    || x.CanInteract != y.CanInteract || x.IsPressed != y.IsPressed || x.IsExpanded != y.IsExpanded || x.Live != y.Live || x.Value != y.Value || x.Text != y.Text
                    || x.NamedByChild != y.NamedByChild
                    || Math.Abs(x.Rect.Left - y.Rect.Left) > 0.5f || Math.Abs(x.Rect.Top - y.Rect.Top) > 0.5f
                    || Math.Abs(x.Rect.Right - y.Rect.Right) > 0.5f || Math.Abs(x.Rect.Bottom - y.Rect.Bottom) > 0.5f)
                    return false;
            }
            return true;
        }

        private static bool IsHiddenByAncestor(SkiaControl control)
        {
            var current = control.Parent;
            while (current is SkiaControl p)
            {
                if (!p.IsVisible || p.Opacity <= 0)
                    return true;
                current = p.Parent;
            }
            return false;
        }

        /// <summary>
        /// Page order (drawnui-cross, as DrawnUi.React and DrawnUi.Rust): the nodes of a scroll take the scroll's place
        /// among the others and are ordered inside it, so content scrolled above or below the viewport never lands
        /// before a fixed header or after a footer. Outside scrolls: by top, a row (tops or middles within half the smaller
        /// height) read left to right, a container before what it holds. Inside a scroll: tree order, the order of its content, which also holds for the nodes
        /// scrolled out of view that have no rect (the Tab order of browsers is the document order too).
        /// </summary>
        private void OrderLocked()
        {
            _groups.Clear();
            _topBuffer.Clear();
            foreach (var entry in _sortBuffer)
            {
                var scroll = OutermostDrawnScroll(entry.Node as SkiaControl);
                if (scroll == null)
                {
                    _topBuffer.Add((entry.Node, entry.Rect, null));
                    continue;
                }

                if (!_groups.TryGetValue(scroll, out var members))
                {
                    _groups[scroll] = members = new List<(ISkiaAccessibilityNode Node, SKRect Rect)>();
                    _topBuffer.Add((scroll, scroll.GetAccessibilityPixelRect(), scroll));
                }
                members.Add(entry);
            }

            _topBuffer.Sort(TopComparer);

            // reading order: nodes whose tops or middles are within half the smaller height form one row, read left to
            // right, so a row of vertically centered controls of different heights keeps its visual order. A container
            // is no measure for what it holds
            var rowStart = 0;
            for (int i = 1; i <= _topBuffer.Count; i++)
            {
                if (i < _topBuffer.Count)
                {
                    if (JoinsRow(rowStart, i))
                        continue;
                }

                if (i - rowStart > 1)
                    _topBuffer.Sort(rowStart, i - rowStart, TopLeftComparer);
                rowStart = i;
            }

            _sortBuffer.Clear();
            foreach (var top in _topBuffer)
            {
                if (top.Scroll == null)
                {
                    _sortBuffer.Add((top.Node, top.Rect));
                    continue;
                }

                var members = _groups[top.Scroll];
                if (members.Count > 1)
                {
                    var paths = new Dictionary<ISkiaAccessibilityNode, int[]>(members.Count);
                    foreach (var m in members)
                        paths[m.Node] = TreePath(m.Node as SkiaControl, top.Scroll);
                    members.Sort((a, b) => ComparePaths(paths[a.Node], paths[b.Node]));
                }
                _sortBuffer.AddRange(members);
            }
        }

        private readonly Dictionary<SkiaScroll, List<(ISkiaAccessibilityNode Node, SKRect Rect)>> _groups = new();
        private readonly List<(ISkiaAccessibilityNode Node, SKRect Rect, SkiaScroll? Scroll)> _topBuffer = new();

        // one row with every node already in it: beside the middle of a tall picture, a text is not in its title's row
        private bool JoinsRow(int rowStart, int index)
        {
            var next = _topBuffer[index];
            for (var i = rowStart; i < index; i++)
            {
                var member = _topBuffer[i];
                if (IsDescendantOrSelf(next.Node, member.Node))
                    continue;

                var half = Math.Min(member.Rect.Height, next.Rect.Height) / 2;
                if (next.Rect.Top - member.Rect.Top >= half && Math.Abs(next.Rect.MidY - member.Rect.MidY) >= half)
                    return false;
            }
            return true;
        }

        private static readonly Comparison<(ISkiaAccessibilityNode Node, SKRect Rect, SkiaScroll? Scroll)> TopComparer = (a, b) =>
        {
            var cmp = a.Rect.Top.CompareTo(b.Rect.Top);
            if (cmp == 0)
                cmp = a.Rect.Left.CompareTo(b.Rect.Left);
            return cmp != 0 ? cmp : Depth(a.Node).CompareTo(Depth(b.Node)); // a container before what it holds
        };

        private static readonly IComparer<(ISkiaAccessibilityNode Node, SKRect Rect, SkiaScroll? Scroll)> TopLeftComparer =
            Comparer<(ISkiaAccessibilityNode Node, SKRect Rect, SkiaScroll? Scroll)>.Create((a, b) =>
            {
                var cmp = a.Rect.Left.CompareTo(b.Rect.Left);
                if (cmp == 0)
                    cmp = a.Rect.Top.CompareTo(b.Rect.Top);
                return cmp != 0 ? cmp : Depth(a.Node).CompareTo(Depth(b.Node));
            });

        private static int Depth(ISkiaAccessibilityNode node)
        {
            var depth = 0;
            for (var p = (node as SkiaControl)?.Parent as SkiaControl; p != null; p = p.Parent as SkiaControl)
                depth++;
            return depth;
        }

        /// <summary>The outermost scroll around <paramref name="control"/> that is on screen, null when none is.</summary>
        private static SkiaScroll? OutermostDrawnScroll(SkiaControl? control)
        {
            SkiaScroll? found = null;
            for (var p = control?.Parent as SkiaControl; p != null; p = p.Parent as SkiaControl)
            {
                if (p is SkiaScroll scroll && !scroll.GetAccessibilityPixelRect().IsEmpty)
                    found = scroll;
            }
            return found;
        }

        /// <summary>
        /// A control a <see cref="DrawnUi.Controls.SkiaDrawer"/> has slid out of the place it takes when open. The drawer moves as a whole,
        /// so its open place is its own rect without its translation; a control scrolled out inside it counts by its scroll.
        /// </summary>
        private static bool InClosedDrawer(SkiaControl control, SKRect rect)
        {
            for (var p = control; p != null; p = p.Parent as SkiaControl)
            {
                if (rect.Width <= 0 || rect.Height <= 0)
                    rect = p is SkiaScroll ? p.GetAccessibilityPixelRect() : rect;

                if (p is not DrawnUi.Controls.SkiaDrawer drawer || drawer.TranslationX == 0 && drawer.TranslationY == 0)
                    continue;

                var open = drawer.GetAccessibilityPixelRect();
                open.Offset((float)(-drawer.TranslationX * drawer.RenderingScale), (float)(-drawer.TranslationY * drawer.RenderingScale));
                if (Math.Min(rect.Right, open.Right) - Math.Max(rect.Left, open.Left) <= 1
                    || Math.Min(rect.Bottom, open.Bottom) - Math.Max(rect.Top, open.Top) <= 1)
                    return true;
            }
            return false;
        }

        /// <summary>On a slide of a <see cref="DrawnUi.Controls.SkiaCarousel"/> that is not its current one.</summary>
        private static bool InOtherSlide(SkiaControl control)
        {
            for (var slide = control; slide?.Parent is SkiaControl parent; slide = parent)
            {
                if (parent is DrawnUi.Controls.SkiaCarousel carousel && !carousel.IsCurrentSlide(slide))
                    return true;
            }
            return false;
        }

        /// <summary><paramref name="node"/> is inside the carousel nearest to <paramref name="other"/>.</summary>
        private static bool InSameCarousel(ISkiaAccessibilityNode? node, ISkiaAccessibilityNode other)
        {
            for (var p = (other as SkiaControl)?.Parent as SkiaControl; p != null; p = p.Parent as SkiaControl)
            {
                if (p is DrawnUi.Controls.SkiaCarousel)
                    return node != null && !ReferenceEquals(node, p) && IsDescendantOrSelf(node, p);
            }
            return false;
        }

        /// <summary>
        /// A control not drawn only because a scroll on screen holds it outside its viewport: it has a size, and no
        /// templated layout lies between it and that scroll (a recycled cell out of view belongs to no item).
        /// </summary>
        private static bool ScrolledOut(SkiaControl control)
        {
            if (control.MeasuredSize.Pixels.Width <= 0 || control.MeasuredSize.Pixels.Height <= 0)
                return false;
            for (var p = control.Parent as SkiaControl; p != null; p = p.Parent as SkiaControl)
            {
                if (p is SkiaLayout { IsTemplated: true })
                    return false;
                if (p is SkiaScroll scroll && !scroll.GetAccessibilityPixelRect().IsEmpty)
                    return true;
            }
            return false;
        }

        /// <summary>Child indices from <paramref name="root"/> down to <paramref name="control"/>; a recycled cell counts by its item.</summary>
        private static int[] TreePath(SkiaControl? control, SkiaControl root)
        {
            var path = new List<int>();
            for (var c = control; c != null && !ReferenceEquals(c, root); c = c.Parent as SkiaControl)
            {
                var parent = c.Parent as SkiaControl;
                if (parent == null)
                    break;
                path.Add(parent is SkiaLayout { IsTemplated: true } ? c.ContextIndex : parent.Views.IndexOf(c));
            }
            path.Reverse();
            return path.ToArray();
        }

        private static int ComparePaths(int[] a, int[] b)
        {
            for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
            {
                var cmp = a[i].CompareTo(b[i]);
                if (cmp != 0)
                    return cmp;
            }
            return a.Length.CompareTo(b.Length); // a container before what it holds
        }

        private static readonly Comparison<(ISkiaAccessibilityNode Node, SKRect Rect)> RectComparer = (a, b) =>
        {
            var ra = a.Rect;
            var rb = b.Rect;
            var cmp = ra.Top.CompareTo(rb.Top);
            return cmp != 0 ? cmp : ra.Left.CompareTo(rb.Left);
        };

        private static readonly IComparer<(ISkiaAccessibilityNode Node, SKRect Rect)> LeftComparer =
            Comparer<(ISkiaAccessibilityNode Node, SKRect Rect)>.Create((a, b) => a.Rect.Left.CompareTo(b.Rect.Left));

        private static bool IsDescendantOrSelf(ISkiaAccessibilityNode candidate, ISkiaAccessibilityNode ancestor)
        {
            if (candidate is not SkiaControl || ancestor is not SkiaControl ancestorControl)
                return ReferenceEquals(candidate, ancestor);

            IDrawnBase? current = candidate as SkiaControl;
            while (current is SkiaControl c)
            {
                if (ReferenceEquals(c, ancestorControl)) return true;
                current = c.Parent;
            }
            return false;
        }
    }
}

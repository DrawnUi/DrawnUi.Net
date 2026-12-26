using System.Runtime.CompilerServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platform;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Rect = Windows.Foundation.Rect;
using Visibility = Microsoft.UI.Xaml.Visibility;
using WinRT.Interop;

namespace DrawnUi.Views
{
    public partial class DrawnView
    {
        // bridgeHwnd is stored so OnCanvasViewChangedPlatform can retry wiring
        // after CanvasView's handler connects (which happens after OnHandlerChanged).
        private nint _bridgeHwnd;

        private void SetupWindowsAccessibility()
        {
            if (Handler?.MauiContext == null) return;
            try
            {
                var window     = Handler.MauiContext.GetPlatformWindow();
                var parentHwnd = (nint)WindowNative.GetWindowHandle(window);
                _bridgeHwnd    = parentHwnd != 0 ? FindDesktopChildSiteBridge(parentHwnd) : 0;
                if (_bridgeHwnd == 0) _bridgeHwnd = parentHwnd;

                // AutomationPeer approach: elements appear as children of the SwapChainPanel
                // peer (the 'custom' node) in the native WinUI3 UIA tree — correct position.
                // CanvasView may not have its handler yet at OnHandlerChanged time, so defer.
                TryWireA11yHost();
            }
            catch { }

        }

        // Called from OnCanvasViewChangedPlatform when CanvasView is assigned/replaced.
        partial void OnCanvasViewChangedPlatform()
        {
            WireHoverLeave();
            if (_bridgeHwnd == 0) return; // SetupWindowsAccessibility not called yet
            TryWireA11yHost();
        }

        private FrameworkElement? _hoverLeaveElement;

        /// <summary>
        /// The mouse leaving the canvas ends hover and pointer-over at once. The gestures layer reports an exit only while
        /// a button is pressed, so the canvas listens to its own platform view.
        /// </summary>
        private void WireHoverLeave()
        {
            var canvasView = CanvasView as View;
            if (canvasView == null)
                return;

            if (canvasView.Handler?.PlatformView is FrameworkElement element)
            {
                AttachHoverLeave(element);
                return;
            }

            void OnCvHandlerChanged(object? s, EventArgs e)
            {
                canvasView.HandlerChanged -= OnCvHandlerChanged;
                if (canvasView.Handler?.PlatformView is FrameworkElement el)
                    AttachHoverLeave(el);
            }
            canvasView.HandlerChanged += OnCvHandlerChanged;
        }

        private void AttachHoverLeave(FrameworkElement element)
        {
            if (ReferenceEquals(_hoverLeaveElement, element))
                return;
            if (_hoverLeaveElement != null)
                _hoverLeaveElement.PointerExited -= OnPlatformPointerExited;
            _hoverLeaveElement = element;
            element.PointerExited += OnPlatformPointerExited;
            AttachTooltipHost(element);
        }

        /// <summary>
        /// Tooltips open in a layered popup window of their own, so they can go past the edge of the app window.
        /// </summary>
        private Microsoft.UI.Xaml.Window _activationWindow;

        // The very objects the handlers were added to. Asking the window for them again after a GC can give new
        // wrappers that do not know the handlers: nothing would be removed and the window would keep the canvas.
        private Microsoft.UI.Windowing.AppWindow _activationAppWindow;
        private Microsoft.UI.Input.InputNonClientPointerSource _nonClientSource;

        private void DetachWindowEvents()
        {
            if (_activationWindow == null)
                return;

            _activationWindow.Activated -= OnPlatformWindowActivated;
            _activationWindow = null;

            if (_activationAppWindow != null)
                _activationAppWindow.Changed -= OnPlatformWindowChanged;
            _activationAppWindow = null;

            if (_nonClientSource != null)
                _nonClientSource.EnteringMoveSize -= OnNonClientEnteringMoveSize;
            _nonClientSource = null;
        }

        // the window moved or was resized: menus and the tooltip in windows of their own close, as desktop menus do
        private void OnPlatformWindowChanged(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowChangedEventArgs e)
        {
            if (e.DidPositionChange || e.DidSizeChange)
                OnWindowMoved();
        }

        // a press on the title bar or a window edge, also without a move: menus and the tooltip close, as desktop menus do
        private void AttachNonClientPointer(Microsoft.UI.Windowing.AppWindow window)
        {
            try
            {
                _nonClientSource = Microsoft.UI.Input.InputNonClientPointerSource.GetForWindowId(window.Id);
                _nonClientSource.EnteringMoveSize += OnNonClientEnteringMoveSize;
            }
            catch (Exception e)
            {
                Super.Log(e);
            }
        }

        private void OnNonClientEnteringMoveSize(Microsoft.UI.Input.InputNonClientPointerSource sender, Microsoft.UI.Input.EnteringMoveSizeEventArgs e)
        {
            OnWindowMoved();
        }

        private void OnPlatformWindowActivated(object sender, Microsoft.UI.Xaml.WindowActivatedEventArgs e)
        {
            if (e.WindowActivationState == Microsoft.UI.Xaml.WindowActivationState.Deactivated)
                OnWindowDeactivated();
            else
                OnWindowActivated();
        }

        private void AttachTooltipHost(FrameworkElement element)
        {
            (TooltipHost as IDisposable)?.Dispose();

            nint TopWindow()
            {
                var window = Handler?.MauiContext?.GetPlatformWindow();
                return window != null ? (nint)WindowNative.GetWindowHandle(window) : 0;
            }

            // popups and the tooltip close when the app's window stops being the active one
            if (Handler?.MauiContext?.GetPlatformWindow() is { } platformWindow && !ReferenceEquals(platformWindow, _activationWindow))
            {
                DetachWindowEvents();
                _activationWindow = platformWindow;
                _activationAppWindow = platformWindow.AppWindow;
                platformWindow.Activated += OnPlatformWindowActivated;
                _activationAppWindow.Changed += OnPlatformWindowChanged;
                AttachNonClientPointer(_activationAppWindow);
            }

            (double X, double Y) CanvasOrigin()
            {
                var hwnd = _bridgeHwnd != 0 ? _bridgeHwnd : TopWindow();
                var origin = hwnd != 0 ? MauiWindowsUiaProvider.GetClientScreenOrigin(hwnd) : (x: 0.0, y: 0.0);
                if (element.XamlRoot is { } root)
                {
                    var pt = element.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
                    return (origin.x + pt.X * root.RasterizationScale, origin.y + pt.Y * root.RasterizationScale);
                }
                return (origin.x, origin.y);
            }

            TooltipHost = new Win32TooltipHost(() => TopWindow(), CanvasOrigin, action => MainThread.BeginInvokeOnMainThread(action));

            // menus and dropdowns in windows of their own, the mouse over them coming back into the canvas
            (PopupWindowHost as IDisposable)?.Dispose();
            PopupWindowHost = new Win32PopupHost(() => TopWindow(), CanvasOrigin, action => MainThread.BeginInvokeOnMainThread(action),
                OnPopupWindowPointer);
        }

        private SKPoint _popupDownAt;

        /// <summary>The mouse over a popup's own window, in canvas pixels: sent on as the canvas' own mouse input.</summary>
        private void OnPopupWindowPointer(PopupPointerKind kind, SKPoint at, float wheel)
        {
            if (this is not Canvas canvas)
                return;

            AppoMobi.Gestures.TouchActionEventArgs Args(AppoMobi.Gestures.TouchActionType type)
            {
                return new AppoMobi.Gestures.TouchActionEventArgs(1, type, new System.Drawing.PointF(at.X, at.Y), null, (float)RenderingScale)
                {
                    NumberOfTouches = 1,
                    IsInsideView = true,
                    StartingLocation = new System.Drawing.PointF(_popupDownAt.X, _popupDownAt.Y),
                };
            }

            switch (kind)
            {
                case PopupPointerKind.Move:
                    canvas.OnGestureEvent(AppoMobi.Gestures.TouchActionType.Pointer, Args(AppoMobi.Gestures.TouchActionType.Pointer), AppoMobi.Gestures.TouchActionResult.Pointer);
                    break;
                case PopupPointerKind.Down:
                    _popupDownAt = at;
                    canvas.OnGestureEvent(AppoMobi.Gestures.TouchActionType.Pressed, Args(AppoMobi.Gestures.TouchActionType.Pressed), AppoMobi.Gestures.TouchActionResult.Down);
                    break;
                case PopupPointerKind.Up:
                    canvas.OnGestureEvent(AppoMobi.Gestures.TouchActionType.Released, Args(AppoMobi.Gestures.TouchActionType.Released), AppoMobi.Gestures.TouchActionResult.Up);
                    if (SKPoint.Distance(at, _popupDownAt) < 8 * RenderingScale)
                        canvas.OnGestureEvent(AppoMobi.Gestures.TouchActionType.Released, Args(AppoMobi.Gestures.TouchActionType.Released), AppoMobi.Gestures.TouchActionResult.Tapped);
                    break;
                case PopupPointerKind.Wheel:
                    var wheelArgs = Args(AppoMobi.Gestures.TouchActionType.Wheel);
                    wheelArgs.Wheel = new AppoMobi.Gestures.WheelEventArgs { Delta = wheel / 400f, Scale = 1f, Center = new System.Drawing.PointF(at.X, at.Y) };
                    canvas.OnGestureEvent(AppoMobi.Gestures.TouchActionType.Wheel, wheelArgs, AppoMobi.Gestures.TouchActionResult.Wheel);
                    break;
            }
        }

        private void OnPlatformPointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch)
                return;

            // with the gestures, before the next frame
            PostponeExecutionBeforeDraw(() =>
            {
                ClearHover();
                ClearPointerOver();
            }, LongKeyGenerator.Next());
            Update();
        }

        private void TryWireA11yHost()
        {
            var canvasView = CanvasView as View;
            if (canvasView == null)
                return;

            if (canvasView.Handler?.PlatformView is DrawnUi.Draw.IDrawnUiA11yHost host)
            {
                WireA11yHost(host, canvasView.Handler.PlatformView as Microsoft.UI.Xaml.FrameworkElement);
                return;
            }

            // Handler not connected yet — subscribe once and retry
            void OnCvHandlerChanged(object? s, EventArgs e)
            {
                canvasView.HandlerChanged -= OnCvHandlerChanged;
                if (canvasView.Handler?.PlatformView is DrawnUi.Draw.IDrawnUiA11yHost h)
                    WireA11yHost(h, canvasView.Handler.PlatformView as Microsoft.UI.Xaml.FrameworkElement);
            }
            canvasView.HandlerChanged += OnCvHandlerChanged;
        }

        private void WireA11yHost(DrawnUi.Draw.IDrawnUiA11yHost host, Microsoft.UI.Xaml.FrameworkElement? canvasElem)
        {
            Func<(double x, double y)> getOrigin = () =>
            {
                var bo = _bridgeHwnd != 0
                    ? MauiWindowsUiaProvider.GetClientScreenOrigin(_bridgeHwnd)
                    : (x: 0.0, y: 0.0);
                try
                {
                    if (canvasElem?.XamlRoot is { } xr)
                    {
                        var pt = canvasElem.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
                        return (bo.x + pt.X * xr.RasterizationScale, bo.y + pt.Y * xr.RasterizationScale);
                    }
                }
                catch { }
                return bo;
            };

            _a11yHost = host;
            host.A11yManager   = AccessibilityManager;
            host.A11yGetOrigin = getOrigin;
            host.A11yGetScale  = () => (float)RenderingScale;
            AccessibilityManager.Changed          += OnA11ySnapshotChanged;
            AccessibilityManager.RebuildSkipped   -= OnA11yRebuildSkipped;
            AccessibilityManager.RebuildSkipped   += OnA11yRebuildSkipped;
            AccessibilityManager.FocusChanged     += OnA11yFocusChanged;
            AccessibilityManager.RowFocusLost     += OnA11yRowFocusLost;
            AccessibilityManager.ReaderRefocusRequested -= OnA11yReaderRefocus;
            AccessibilityManager.ReaderRefocusRequested += OnA11yReaderRefocus;
            AccessibilityManager.LiveRegionUpdated += OnA11yLiveRegionUpdated;

            // Eagerly create the automation peer so A11yPeer is set before any AT client
            // traverses the tree. Without this, focus events raised before the first
            // UIA traversal are lost (A11yPeer would be null).
            if (canvasElem != null && host.A11yPeer == null)
            {
                var created = Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer
                    .CreatePeerForElement(canvasElem) as DrawnUi.Draw.DrawnUiAutomationPeer;
                if (created != null)
                    host.A11yPeer = created;
            }

            // Subscribe keyboard and focus handlers on the canvas element (SwapChainPanel).
            if (canvasElem != null)
            {
                canvasElem.KeyDown  -= OnCanvasKeyDown;
                canvasElem.KeyDown  += OnCanvasKeyDown;
                KeyboardManager.RegisterCanvasElement(canvasElem);
                canvasElem.GotFocus -= OnCanvasGotFocus;
                canvasElem.GotFocus += OnCanvasGotFocus;
                canvasElem.LostFocus -= OnCanvasLostFocus;
                canvasElem.LostFocus += OnCanvasLostFocus;
            }

            // DrawnView extends ContentView — MAUI wraps it in a ContentPanel which may
            // itself receive Tab focus. Subscribe the same handlers to the outer wrapper
            // so keyboard/focus events reach us regardless of which element Tab lands on.
            _outerElem = Handler?.PlatformView as Microsoft.UI.Xaml.FrameworkElement;
            if (_outerElem != null && !ReferenceEquals(_outerElem, canvasElem))
            {
                _outerElem.KeyDown   -= OnCanvasKeyDown;
                _outerElem.KeyDown   += OnCanvasKeyDown;
                KeyboardManager.RegisterCanvasElement(_outerElem);
                _outerElem.GotFocus  -= OnOuterGotFocus;
                _outerElem.GotFocus  += OnOuterGotFocus;
                _outerElem.LostFocus -= OnOuterLostFocus;
                _outerElem.LostFocus += OnOuterLostFocus;
            }

            // Context requests on the OUTER element: the gestures layer captures the pointer on it at press, so a right
            // click's request starts there and bubbles up, never down to the canvas element; a keyboard request (Menu
            // key, Shift+F10) starts at the focused canvas element and bubbles up to it too. One handler sees both.
            var contextElem = _outerElem ?? canvasElem;
            if (contextElem != null)
            {
                contextElem.ContextRequested -= OnCanvasContextRequested;
                contextElem.ContextRequested += OnCanvasContextRequested;
                _pointerKindHandler ??= OnCanvasPointerPressedKind;
                contextElem.RemoveHandler(UIElement.PointerPressedEvent, _pointerKindHandler);
                contextElem.AddHandler(UIElement.PointerPressedEvent, _pointerKindHandler, true); // also when the gestures layer handled it
            }

            // Snapshot may already have elements — force a rebuild on next frame
            // so GetChildrenCore gets the full tree after the UIA peer is created.
            AccessibilityManager.ForceRebuildOnNextFrame();
        }

        // Set when the outer wrapper redirects Tab focus to the canvas — lets OnCanvasGotFocus
        // know it should auto-focus the first virtual child even though FocusState is Programmatic.
        private bool _focusingCanvasFromTab;

        // When Tab lands on the outer MAUI wrapper (ContentPanel) instead of the canvas,
        // redirect XAML focus to the canvas so our GotFocus/KeyDown handlers fire.
        private void OnOuterGotFocus(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            var canvasElem = GetCanvasPlatformElement();
            if (canvasElem == null) return;
            // Native input sinks (e.g. SkiaEditor's hidden TextBox) live as children of the
            // ContentPanel and legitimately own WinUI focus while the user types.
            // Do NOT redirect focus away from them — that would kill keyboard input.
            if (e.OriginalSource is Microsoft.UI.Xaml.Controls.TextBox)
            {
                _nativeChildHasFocus = true;
                return;
            }
            // If the original focus target is NOT the canvas, redirect.
            // If it IS the canvas, this event just bubbled up — already handled.
            if (!ReferenceEquals(e.OriginalSource, canvasElem))
            {
                _focusingCanvasFromTab = true;
                canvasElem.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
            }
        }

        // Called when a native input child (TextBox) loses WinUI focus.
        // If focus went somewhere OUTSIDE _outerElem, clear virtual peer state —
        // OnCanvasLostFocus already fired when the canvas lost focus to the TextBox, so
        // it won't fire again when the TextBox loses focus to an external element.
        private void OnOuterLostFocus(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            if (e.OriginalSource is not Microsoft.UI.Xaml.Controls.TextBox)
                return;

            _nativeChildHasFocus = false;

            // Check if focus stayed within _outerElem's subtree (e.g. back to canvas).
            // If so, OnCanvasGotFocus or another handler will manage UIA state.
            var fe     = sender as Microsoft.UI.Xaml.FrameworkElement;
            var newFocus = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(fe?.XamlRoot)
                           as Microsoft.UI.Xaml.DependencyObject;
            if (newFocus != null && IsDescendantOf(newFocus, _outerElem))
                return;

            // Focus left the DrawnUI area entirely — clean up virtual peer.
            KeyboardFocusNode = null;
            var peer = _a11yHost?.A11yPeer as DrawnUi.Draw.DrawnUiAutomationPeer;
            if (peer == null) return;
            peer.FocusedPeer?.Source?.OnAccessibilityFocused(false);
            peer.ClearVirtualFocus();
        }

        private static bool IsDescendantOf(Microsoft.UI.Xaml.DependencyObject? child,
                                            Microsoft.UI.Xaml.DependencyObject? ancestor)
        {
            if (ancestor == null) return false;
            var current = child;
            while (current != null)
            {
                if (ReferenceEquals(current, ancestor)) return true;
                current = VisualTreeHelper.GetParent(current);
            }
            return false;
        }

        private Microsoft.UI.Xaml.Input.PointerEventHandler _pointerKindHandler;
        private AppoMobi.Gestures.PointerDeviceType _lastPointerDevice = AppoMobi.Gestures.PointerDeviceType.Mouse;

        private void OnCanvasPointerPressedKind(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            _lastPointerDevice = e.Pointer.PointerDeviceType switch
            {
                Microsoft.UI.Input.PointerDeviceType.Touch => AppoMobi.Gestures.PointerDeviceType.Touch,
                Microsoft.UI.Input.PointerDeviceType.Pen => AppoMobi.Gestures.PointerDeviceType.Pen,
                _ => AppoMobi.Gestures.PointerDeviceType.Mouse,
            };
        }

        /// <summary>
        /// Right click, Shift+F10, the Menu key, touch or pen press-and-hold: routed to <c>SkiaControl.ContextMenu</c>
        /// like a tap (deepest child first), as on WPF and the web heads. A right click still does what it did before;
        /// the request is marked handled when a control took it. The keyboard aims at the node in keyboard focus.
        /// </summary>
        private void OnCanvasContextRequested(UIElement sender, Microsoft.UI.Xaml.Input.ContextRequestedEventArgs e)
        {
            var scale = RenderingScale;
            AppoMobi.Gestures.PointerDeviceType? device = null;
            System.Drawing.PointF location;
            // positions in the canvas element's own space (the request may arrive on the outer wrapper)
            if (e.TryGetPosition(GetCanvasPlatformElement() ?? sender, out var point))
            {
                location = new System.Drawing.PointF((float)point.X * scale, (float)point.Y * scale);
                device = _lastPointerDevice;
            }
            else
            {
                var rect = (KeyboardFocusNode ?? AccessibilityManager.FocusedNode)?.GetAccessibilityPixelRect() ?? SKRect.Empty;
                if (rect.IsEmpty)
                    return; // keyboard request with no drawn node in focus: nothing to aim at
                location = new System.Drawing.PointF(rect.MidX, rect.MidY);
            }

            var args = new AppoMobi.Gestures.TouchActionEventArgs(0, AppoMobi.Gestures.TouchActionType.ContextMenu, location, null, scale)
            {
                IsInsideView = true,
                StartingLocation = location,
            };
            if (device.HasValue) // no pointer = keyboard: that is how SkiaControl derives ContextMenuSource
            {
                args.Pointer = new AppoMobi.Gestures.PointerData
                {
                    Button = AppoMobi.Gestures.MouseButton.Right,
                    ButtonNumber = 2,
                    State = AppoMobi.Gestures.MouseButtonState.Released,
                    DeviceType = device.Value,
                };
            }

            OnGestureEvent(AppoMobi.Gestures.TouchActionType.ContextMenu, args, AppoMobi.Gestures.TouchActionResult.ContextMenu);
            if (args.Pointer is { DeviceType: not AppoMobi.Gestures.PointerDeviceType.Mouse })
                AfterTouchContextMenu(args); // press-and-hold: the app's own menu takes the place of the drawn Copy button
            if (args.Handled)
                e.Handled = true;
        }

        private void OnCanvasKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            // Keys from native input children (SkiaEditor's hidden TextBox) bubble up here.
            // Don't intercept them — let the TextBox process its own input.
            if (e.OriginalSource is Microsoft.UI.Xaml.Controls.TextBox)
                return;

            // the element holding the key raises it once (it also bubbles to the outer wrapper): the canvas navigation
            // first, then KeyDown, which tells the app whether navigation used it (IsKeyHandled), as on the other heads
            if (!ReferenceEquals(sender, e.OriginalSource))
                return;
            var mapped = KeyboardManager.MapToMaui(e.Key);
            if (NavigateWithCanvasKey(e))
                KeyboardManager.MarkKeyHandled(mapped);
            if (KeyboardManager.IsAttached)
                KeyboardManager.KeyboardPressed(mapped);
        }

        /// <summary>Keyboard navigation of the drawn nodes with a key the canvas element holds. True when it used the key.</summary>
        private bool NavigateWithCanvasKey(Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            var peer = _a11yHost?.A11yPeer as DrawnUi.Draw.DrawnUiAutomationPeer;
            System.Diagnostics.Debug.WriteLine($"[A11y-KEY] OnCanvasKeyDown key={e.Key} peer={(peer == null ? "NULL" : "ok")} focusedPeer={(peer?.FocusedPeer == null ? "NULL" : peer.FocusedPeer.Role)}");
            if (peer == null) return false;

            // a control behind a dialog (tapped before it opened) is no focus: Tab, an arrow or Enter starts in the dialog
            if (AccessibilityManager.IsOutsideModal(peer.FocusedPeer?.Source))
                peer.ClearVirtualFocus();

            var key = e.Key;
            if (key == Windows.System.VirtualKey.Tab)
            {
                bool shift = Microsoft.UI.Input.InputKeyboardSource
                    .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
                    .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

                bool moved = peer.MoveFocusToNext(!shift);
                System.Diagnostics.Debug.WriteLine($"[A11y-KEY] Tab moved={moved} newFocusedPeer={(peer.FocusedPeer == null ? "NULL" : peer.FocusedPeer.Role)}");
                KeyboardFocusNode = peer.FocusedPeer?.Source;
                if (moved)
                {
                    e.Handled = true; // consume Tab; don't let XAML move focus away
                }
                // if not moved (past end/beginning) let XAML Tab continue to next element
            }
            else if (peer.FocusedPeer == null)
            {
                // the focused list item was scrolled away: the keys go on from it
                if (AccessibilityManager.MoveFromLostRow(KeyboardManager.MapToMaui(key)))
                {
                    e.Handled = true;
                }
                // no drawn node holds keyboard focus: the key is not ours (the app still gets it from KeyboardManager),
                // except an arrow that starts keyboard navigation as Tab does, when the app asked for it
                else if (ArrowStartsNavigation(KeyboardManager.MapToMaui(key)) is { } forward)
                {
                    var started = peer.MoveFocusToNext(forward);
                    KeyboardFocusNode = peer.FocusedPeer?.Source;
                    if (started)
                        e.Handled = true;
                }
            }
            else if (key == Windows.System.VirtualKey.Enter || key == Windows.System.VirtualKey.Space)
            {
                System.Diagnostics.Debug.WriteLine($"[A11y-KEY] Enter/Space — activating focusedPeer={(peer.FocusedPeer == null ? "NULL" : peer.FocusedPeer.Role)}");
                peer.ActivateFocused();
                e.Handled = true;
            }
            else if (key == Windows.System.VirtualKey.Escape)
            {
                // leave the drawn nodes, like WPF: the ring goes away, the next Tab starts over
                peer.FocusedPeer.Source?.OnAccessibilityFocused(false);
                peer.ClearVirtualFocus();
                KeyboardFocusNode = null;
                e.Handled = true;
            }
            else if (SkiaAccessibilityManager.Key(peer.FocusedPeer.Source, KeyboardManager.MapToMaui(key)))
            {
                // arrows / Home / End / PageUp / PageDown used by the node (a slider) or its list (focus moves to
                // another item at the next frame end); the keyboard is in use, so the ring shows
                KeyboardFocusNode ??= peer.FocusedPeer.Source;
                e.Handled = true;
            }
            return e.Handled;
        }

        // True while canvas holds XAML keyboard focus (between GotFocus / LostFocus).
        private bool _canvasHasXamlFocus;

        // True while a native child of _outerElem (e.g. SkiaEditor's hidden TextBox) holds
        // XAML focus. Distinct from _canvasHasXamlFocus so callers can test either/both.
        private bool _nativeChildHasFocus;

        /// <summary>
        /// True when this DrawnView's canvas OR any native child (e.g. a hidden input sink)
        /// currently holds WinUI XAML keyboard focus. Use this in gesture handlers to decide
        /// whether to call canvasElem.Focus() — skip the call when a child already owns it.
        /// </summary>
        internal bool CanvasOrChildHasXamlFocus => _canvasHasXamlFocus || _nativeChildHasFocus;

        private void OnCanvasGotFocus(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            _canvasHasXamlFocus = true;
            _nativeChildHasFocus = false;
            var peer = _a11yHost?.A11yPeer as DrawnUi.Draw.DrawnUiAutomationPeer;
            System.Diagnostics.Debug.WriteLine($"[A11y-FOCUS] OnCanvasGotFocus peer={(peer == null ? "NULL" : "ok")} FocusedPeer={(peer?.FocusedPeer == null ? "NULL" : peer.FocusedPeer.Role)}");
            if (peer == null) return;

            // Auto-focus first child only for keyboard (Tab directly) or when we redirected
            // Tab from the outer ContentPanel. For pointer clicks, virtual focus is set by
            // NotifyAccessibilityFocused from the element that was clicked.
            // Tab must really be down: the focus a window hands out at launch arrives here too (as Keyboard
            // or through the ContentPanel redirect), and it must not select a node or show the ring.
            var fe = sender as Microsoft.UI.Xaml.FrameworkElement;
            bool isTabEntry = (fe?.FocusState == Microsoft.UI.Xaml.FocusState.Keyboard || _focusingCanvasFromTab)
                              && Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Tab)
                                  .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            _focusingCanvasFromTab = false;

            if (isTabEntry && peer.FocusedPeer == null)
            {
                peer.MoveFocusToNext(forward: true);
                KeyboardFocusNode = peer.FocusedPeer?.Source;
            }
            else if (peer.FocusedPeer != null)
                peer.FocusedPeer.RaiseAutomationEvent(
                    Microsoft.UI.Xaml.Automation.Peers.AutomationEvents.AutomationFocusChanged);
        }

        private void OnCanvasLostFocus(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
        {
            _canvasHasXamlFocus = false;
            var peer = _a11yHost?.A11yPeer as DrawnUi.Draw.DrawnUiAutomationPeer;
            if (peer == null) return;

            // FocusManager already reflects the new focus target synchronously during LostFocus,
            // before GotFocus fires on the new element. Use IsDescendantOf to match exactly our
            // native child controls (e.g. SkiaEditor's hidden TextBox) without false-positives
            // from TextBox controls elsewhere on the page.
            var fe = sender as Microsoft.UI.Xaml.FrameworkElement;
            var newFocus = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(fe?.XamlRoot)
                           as Microsoft.UI.Xaml.DependencyObject;
            if (newFocus != null && IsDescendantOf(newFocus, _outerElem))
                return;

            // Focus truly left the DrawnUI area — deactivate any active input control.
            peer.FocusedPeer?.Source?.OnAccessibilityFocused(false);
            peer.ClearVirtualFocus();
            KeyboardFocusNode = null;
        }

        /// <summary>
        /// True while a native text input of this canvas (a SkiaEditor's hidden TextBox) holds WinUI keyboard focus.
        /// </summary>
        internal bool NativeInputHasFocus()
            => _outerElem?.XamlRoot is { } root
               && Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) is Microsoft.UI.Xaml.Controls.TextBox box
               && IsDescendantOf(box, _outerElem);

        // Called by SkiaEditor when Tab is pressed inside the hidden TextBox.
        // Deactivates the editor, returns WinUI focus to the canvas, and advances virtual UIA focus.
        internal bool HandleEditorA11yTabOut(SkiaEditor editor, bool forward)
        {
            var peer = _a11yHost?.A11yPeer as DrawnUi.Draw.DrawnUiAutomationPeer;
            var canvasElem = GetCanvasPlatformElement();

            // Return WinUI focus to canvas so MoveFocusToNext UIA events fire on the right element.
            if (canvasElem != null)
            {
                _focusingCanvasFromTab = true;
                canvasElem.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
            }

            if (peer == null) return false;

            // continue from this field even when a click focused it (a click does not move virtual focus), like WPF
            if (!ReferenceEquals(peer.FocusedPeer?.Source, editor))
                peer.NotifyFocusChanged(editor);

            bool moved = peer.MoveFocusToNext(forward);
            if (!moved)
                peer.ClearVirtualFocus();
            KeyboardFocusNode = peer.FocusedPeer?.Source;

            return moved;
        }


        private DrawnUi.Draw.IDrawnUiA11yHost? _a11yHost;
        private Microsoft.UI.Xaml.FrameworkElement? _outerElem;

        private MauiWindowsUiaProvider? _uiaProvider;

        private Microsoft.UI.Xaml.FrameworkElement? GetCanvasPlatformElement()
            => (CanvasView as View)?.Handler?.PlatformView as Microsoft.UI.Xaml.FrameworkElement;

        // Narrator follows UI Automation focus: the node in focus is the reader's node; when a rebuild drops it (its page
        // closed), focus moves to the first node that says something instead of staying on an empty spot
        private void OnA11yReaderRefocus(AccessibilityNode next)
        {
            var source = next.Source;
            if (source != null)
                MainThread.BeginInvokeOnMainThread(() => AccessibilityManager.NotifyFocused(source));
        }

        // the row of the focused list item went to another item: the peer lets go of it, or Enter would act on that one
        private void OnA11yRowFocusLost(DrawnUi.Draw.ISkiaAccessibilityNode node) => MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_a11yHost?.A11yPeer is DrawnUi.Draw.DrawnUiAutomationPeer peer && ReferenceEquals(peer.FocusedPeer?.Source, node))
                peer.ClearVirtualFocus();
        });

        private void OnA11yFocusChanged(DrawnUi.Draw.ISkiaAccessibilityNode? focused)
        {
            AccessibilityManager.NotifyReaderFocused(focused);
            var host = _a11yHost;
            if (host == null) return;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                var canvasElem = GetCanvasPlatformElement();

                // Request XAML focus only when canvas doesn't already have it.
                // If canvas already has focus, Focus(Programmatic) fires GotFocus which
                // would override FocusedPeer to the first child, conflicting with the
                // button-tap path that wants to focus the tapped element.
                // Skip when a native child (e.g. SkiaEditor's hidden TextBox) holds focus —
                // stealing it would kill keyboard input.
                if (!_canvasHasXamlFocus && !_nativeChildHasFocus)
                    canvasElem?.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);

                var peer = (host.A11yPeer as DrawnUi.Draw.DrawnUiAutomationPeer)
                    ?? Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.FromElement(
                           canvasElem) as DrawnUi.Draw.DrawnUiAutomationPeer;

                // Guard: a null focused notification arrives async from the ReportFocus chain
                // when an editor's FocusedChild changes during Tab navigation. If MoveFocusToNext
                // already set a new FocusedPeer, the null would wrongly clear it — skip.
                if (focused == null && peer?.FocusedPeer != null)
                    return;

                peer?.NotifyFocusChanged(focused);
            });
        }

        private System.Threading.Timer _a11yRefresh;

        /// <summary>
        /// The snapshot went stale inside its rebuild interval: rebuild it once the interval is over, even when no frame
        /// comes (the canvas went idle after a page opened), so Narrator and Tab never keep the previous page's nodes.
        /// A one-shot timer and the rebuild itself, never a frame; the rebuild is serialized with the render thread's.
        /// </summary>
        private void OnA11yRebuildSkipped(long remainingMs)
        {
            var due = Math.Max(1, remainingMs) + 16;
            if (_a11yRefresh == null)
                _a11yRefresh = new System.Threading.Timer(_ => AccessibilityManager.RefreshIfStale(RenderingScale), null, due, System.Threading.Timeout.Infinite);
            else
                _a11yRefresh.Change(due, System.Threading.Timeout.Infinite);
        }

        private void OnA11ySnapshotChanged()
        {
            var host = _a11yHost;
            if (host == null) return;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                var peer = (host.A11yPeer as DrawnUi.Draw.DrawnUiAutomationPeer)
                    ?? Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.FromElement(
                           GetCanvasPlatformElement()) as DrawnUi.Draw.DrawnUiAutomationPeer;
                peer?.NotifyStructureChanged();
            });
        }

        private static nint FindDesktopChildSiteBridge(nint parentHwnd)
        {
            nint found = 0;
            EnumChildWindows(parentHwnd, (hwnd, _) =>
            {
                var sb = new System.Text.StringBuilder(256);
                GetClassName(hwnd, sb, sb.Capacity);
                if (sb.ToString() == "Microsoft.UI.Content.DesktopChildSiteBridge")
                {
                    found = hwnd;
                    return false;
                }
                return true;
            }, 0);
            return found;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool EnumChildWindows(nint hWndParent, EnumChildProc lpEnumFunc, nint lParam);
        private delegate bool EnumChildProc(nint hwnd, nint lParam);

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int GetClassName(nint hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

        private void OnA11yLiveRegionUpdated(DrawnUi.Draw.ISkiaAccessibilityNode node)
        {
            var host = _a11yHost;
            if (host == null) return;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                (host.A11yPeer as DrawnUi.Draw.DrawnUiAutomationPeer)?.NotifyLiveRegion(node);
            });
        }

        private void TeardownWindowsAccessibility()
        {
            AccessibilityManager.Changed          -= OnA11ySnapshotChanged;
            AccessibilityManager.RebuildSkipped   -= OnA11yRebuildSkipped;
            _a11yRefresh?.Dispose();
            _a11yRefresh = null;
            AccessibilityManager.FocusChanged     -= OnA11yFocusChanged;
            AccessibilityManager.RowFocusLost     -= OnA11yRowFocusLost;
            AccessibilityManager.ReaderRefocusRequested -= OnA11yReaderRefocus;
            AccessibilityManager.LiveRegionUpdated -= OnA11yLiveRegionUpdated;
            var canvasElem = GetCanvasPlatformElement();
            if (canvasElem != null)
            {
                canvasElem.KeyDown   -= OnCanvasKeyDown;
                canvasElem.GotFocus  -= OnCanvasGotFocus;
                canvasElem.LostFocus -= OnCanvasLostFocus;
            }
            if (_outerElem != null)
            {
                _outerElem.KeyDown   -= OnCanvasKeyDown;
                _outerElem.GotFocus  -= OnOuterGotFocus;
                _outerElem.LostFocus -= OnOuterLostFocus;
                _outerElem = null;
            }
            _uiaProvider?.Dispose();
            _uiaProvider = null;
        }

        private int _frameSkipCounter = 0;
        private DateTime _viewportChangedTime;
        private readonly TimeSpan _visibilityCheckDelay = TimeSpan.FromSeconds(0.1);
        private bool _wasVisible = true;

        /// <summary>
        /// Check if element is visible within all parent bounds
        /// </summary>
        public void CheckElementVisibility(VisualElement element)
        {
            NeedCheckParentVisibility = false;

            if (Handler?.PlatformView is not FrameworkElement platformElement)
            {
                IsHiddenInViewTree = true;
                return;
            }

            IsHiddenInViewTree = !IsElementVisibleInParentChain(platformElement);
        }

        /// <summary>
        /// Check if element is visible through entire parent chain
        /// </summary>
        private bool IsElementVisibleInParentChain(FrameworkElement element)
        {
            // Quick checks first
            if (element.Visibility == Visibility.Collapsed ||
                element.ActualWidth <= 0 ||
                element.ActualHeight <= 0)
            {
                return false;
            }

            // Start with element bounds
            var elementBounds = new Rect(0, 0, element.ActualWidth, element.ActualHeight);

            DependencyObject current = element;
            DependencyObject parent = VisualTreeHelper.GetParent(current);

            // Walk up parent chain
            while (parent != null)
            {
                if (parent is FrameworkElement parentElement)
                {
                    // Check parent visibility
                    if (parentElement.Visibility == Visibility.Collapsed ||
                        parentElement.ActualWidth <= 0 ||
                        parentElement.ActualHeight <= 0)
                    {
                        return false;
                    }

                    try
                    {
                        // Transform to parent space
                        if (current is UIElement currentUI)
                        {
                            var transform = currentUI.TransformToVisual(parentElement);
                            elementBounds = transform.TransformBounds(elementBounds);
                        }

                        // Check if within parent bounds
                        var parentBounds = new Rect(0, 0, parentElement.ActualWidth, parentElement.ActualHeight);

                        if (!AreRectanglesIntersecting(elementBounds, parentBounds))
                        {
                            return false;
                        }

                        // Special handling for ScrollViewer
                        if (parent is Microsoft.UI.Xaml.Controls.ScrollViewer scrollViewer)
                        {
                            var viewportBounds = new Rect(0, 0, scrollViewer.ViewportWidth, scrollViewer.ViewportHeight);
                            if (!AreRectanglesIntersecting(elementBounds, viewportBounds))
                            {
                                return false;
                            }
                        }
                    }
                    catch
                    {
                        // Elements not in same visual tree
                        return false;
                    }
                }

                current = parent;
                parent = VisualTreeHelper.GetParent(current);
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool AreRectanglesIntersecting(Rect rect1, Rect rect2)
        {
            return rect1.Left < rect2.Right &&
                   rect1.Right > rect2.Left &&
                   rect1.Top < rect2.Bottom &&
                   rect1.Bottom > rect2.Top;
        }

        protected virtual void InitFrameworkPlatform(bool subscribe)
        {
            if (subscribe)
            {
                if (Handler?.PlatformView is FrameworkElement element)
                {
                    element.EffectiveViewportChanged += ElementOnEffectiveViewportChanged;
                    element.LayoutUpdated += ElementOnLayoutUpdated;
                }
                SetupWindowsAccessibility();
            }
            else
            {
                TeardownWindowsAccessibility();
                SubscribeVisibilityCheck(false);
                // the app window lives on: its Activated event must not keep this canvas
                DetachWindowEvents();
                if (Handler?.PlatformView is FrameworkElement element)
                {
                    element.EffectiveViewportChanged -= ElementOnEffectiveViewportChanged;
                    element.LayoutUpdated -= ElementOnLayoutUpdated;
                }
            }
        }

        private bool _checkVisibility;

        private void ElementOnEffectiveViewportChanged(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
        {
            _checkVisibility = true;
            _viewportChangedTime = DateTime.UtcNow;
            SubscribeVisibilityCheck(true);
            //Debug.WriteLine($"[DrawnView] CHANGED {Tag}");
        }

        private void ElementOnLayoutUpdated(object sender, object e)
        {
            // Similar to Android's OnGlobalLayout - fires when visual tree layout changes
            if (Handler?.PlatformView != null)
            {
                NeedCheckParentVisibility = true;
                Super.WakeFrameLoop();
            }
        }

        private bool _visibilityCheckSubscribed;

        // a Rendering handler makes WinUI compose every vsync: attached only while a visibility check is pending
        private void SubscribeVisibilityCheck(bool on)
        {
            if (on == _visibilityCheckSubscribed)
                return;
            _visibilityCheckSubscribed = on;
            if (on)
                CompositionTarget.Rendering += OnRendering;
            else
                CompositionTarget.Rendering -= OnRendering;
        }

        private void OnRendering(object sender, object e)
        {
            if (!_checkVisibility)
            {
                SubscribeVisibilityCheck(false);
                return;
            }

            var delay = DateTime.UtcNow - _viewportChangedTime;
            if (delay < _visibilityCheckDelay)
                return;

            if (Handler?.PlatformView is FrameworkElement element)
            {
                _checkVisibility = false;
                SubscribeVisibilityCheck(false);

                var hide = ! IsElementVisibleInParentChain(element);
                if (hide != IsHiddenInViewTree)
                {
                    IsHiddenInViewTree = hide;
                }
            }
        }


        protected virtual void OnSizeChanged()
        {
            if (Handler?.PlatformView is ContentPanel layout)
            {
                layout.Clip = new RectangleGeometry
                {
                    Rect = new Rect(0, 0, Width, Height)
                };
            }
            Update();
        }

        public virtual void SetupRenderingLoop()
        {
#if !LEGACY
            Super.OnFrame -= OnFrame;
            Super.OnFrame += OnFrame;
#endif
        }

        protected virtual void PlatformHardwareAccelerationChanged()
        {
        }

#if LEGACY
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool CheckCanDraw()
        {
            if (UpdateLocked && StopDrawingWhenUpdateIsLocked)
                return false;

            return CanvasView != null
                   && !IsRendering
                   && IsDirty
                   && IsVisible
                   && !IsHiddenInViewTree; // Added check
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void UpdatePlatform()
        {
            IsDirty = true;
            if (!OrderedDraw && CheckCanDraw())
            {
                OrderedDraw = true;
                InvalidateCanvas();
            }
        }
#else
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void UpdatePlatform()
        {
            IsDirty = true;
            Super.WakeFrameLoop();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool CheckCanDraw()
        {
            return CanvasView != null
                   && this.Handler != null
                   && this.Handler.PlatformView != null
                   //&& !CanvasView.IsDrawing
                   && IsDirty
                   && !(UpdateLocks > 0 && StopDrawingWhenUpdateIsLocked)
                   && IsVisible
                   && Super.EnableRendering
                   && !IsWindowMinimized();
        }

        private Microsoft.UI.Xaml.Window _nativeWindow;
        private IntPtr _nativeWindowHandle;

        // no frames nobody can see: the canvas stays dirty and draws when the window is back
        private bool IsWindowMinimized()
        {
            var native = Window?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;
            if (!ReferenceEquals(native, _nativeWindow))
            {
                _nativeWindow = native;
                _nativeWindowHandle = native == null ? IntPtr.Zero : WinRT.Interop.WindowNative.GetWindowHandle(native);
            }

            return _nativeWindowHandle != IntPtr.Zero && Super.IsIconic(_nativeWindowHandle);
        }
#endif

        protected virtual void DisposePlatform()
        {
            InitFrameworkPlatform(false); // Unsubscribe from rendering
            Super.OnFrame -= OnFrame;
        }
    }
}

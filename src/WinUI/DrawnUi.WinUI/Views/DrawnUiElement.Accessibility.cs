using DrawnUi.Draw;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace DrawnUi.WinUI;

public partial class DrawnUiElement
{
    private DrawnUiAutomationPeer? _peer;
    private DispatcherQueueTimer? _a11yRefresh;

    // the ring shows once the keyboard was used, never at launch or after a click (a tapped button takes focus too)
    private bool _keyboardNavigating;

    SkiaAccessibilityManager? IDrawnUiA11yHost.A11yManager { get; set; }

    Func<(double x, double y)>? IDrawnUiA11yHost.A11yGetOrigin { get; set; }

    Func<float>? IDrawnUiA11yHost.A11yGetScale { get; set; }

    AutomationPeer? IDrawnUiA11yHost.A11yPeer
    {
        get => _peer;
        set => _peer = value as DrawnUiAutomationPeer;
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => _peer ??= new DrawnUiAutomationPeer(this, this);

    private DrawnUiAutomationPeer? EnsurePeer() =>
        _peer ?? FrameworkElementAutomationPeer.CreatePeerForElement(this) as DrawnUiAutomationPeer;

    private void AttachAccessibility()
    {
        IDrawnUiA11yHost host = this;
        host.A11yManager = Canvas.AccessibilityManager;
        host.A11yGetOrigin = () => CanvasScreenOrigin();
        host.A11yGetScale = () => (float)Canvas.RenderingScale;

        Canvas.AccessibilityManager.Changed += OnA11yChanged;
        Canvas.AccessibilityManager.FocusChanged += OnA11yFocusChanged;
        Canvas.AccessibilityManager.LiveRegionUpdated += OnA11yLiveRegion;
        Canvas.AccessibilityManager.RebuildSkipped += OnA11yRebuildSkipped;
        Canvas.AccessibilityManager.ReaderRefocusRequested += OnA11yReaderRefocus;
        Canvas.AccessibilityManager.RowFocusLost += OnA11yRowFocusLost;

        GotFocus += OnElementGotFocus;
        LostFocus += OnElementLostFocus;
    }

    private void DetachAccessibility()
    {
        _a11yRefresh?.Stop();
        Canvas.AccessibilityManager.Changed -= OnA11yChanged;
        Canvas.AccessibilityManager.FocusChanged -= OnA11yFocusChanged;
        Canvas.AccessibilityManager.LiveRegionUpdated -= OnA11yLiveRegion;
        Canvas.AccessibilityManager.RebuildSkipped -= OnA11yRebuildSkipped;
        Canvas.AccessibilityManager.ReaderRefocusRequested -= OnA11yReaderRefocus;
        Canvas.AccessibilityManager.RowFocusLost -= OnA11yRowFocusLost;
    }

    /// <summary>The snapshot went stale inside its rebuild interval: rebuilt once the interval is over, even with no frame.</summary>
    private void OnA11yRebuildSkipped(long remainingMs) => Post(() =>
    {
        if (_disposed)
            return;

        if (_a11yRefresh == null)
        {
            _a11yRefresh = DispatcherQueue.CreateTimer();
            _a11yRefresh.IsRepeating = false;
            _a11yRefresh.Tick += (_, _) => Canvas.AccessibilityManager.RefreshIfStale(Canvas.RenderingScale);
        }

        _a11yRefresh.Stop();
        _a11yRefresh.Interval = TimeSpan.FromMilliseconds(Math.Max(1, remainingMs) + 16);
        _a11yRefresh.Start();
    });

    private void OnA11yChanged() => Post(() =>
    {
        _peer?.NotifyStructureChanged();
        UpdateFocusRing();
    });

    // the reader's node left the screen: focus moves to the first node that says something
    private void OnA11yReaderRefocus(AccessibilityNode next)
    {
        if (next.Source is { } source)
            Post(() => Canvas.AccessibilityManager.NotifyFocused(source));
    }

    private void OnA11yFocusChanged(ISkiaAccessibilityNode? node) => Post(() =>
    {
        Canvas.AccessibilityManager.NotifyReaderFocused(node);
        if (node == null && _peer?.FocusedPeer != null)
            return; // a late "nothing" after focus already moved on

        _peer?.NotifyFocusChanged(node);
        UpdateFocusRing();
    });

    // the row of the focused list item went to another item: the peer lets go of it, or Enter would act on that one
    private void OnA11yRowFocusLost(ISkiaAccessibilityNode node) => Post(() =>
    {
        if (_peer == null || !ReferenceEquals(_peer.FocusedPeer?.Source, node))
            return;

        _peer.ClearVirtualFocus();
        UpdateFocusRing();
    });

    private void OnA11yLiveRegion(ISkiaAccessibilityNode node) => Post(() =>
    {
        if (_peer == null)
            return;

        _peer.EnsureChildrenCached();
        _peer.CachedChildren.FirstOrDefault(p => ReferenceEquals(p.Source, node))?.RaiseLiveRegionChanged();
    });

    private bool HasKeyboard => FocusState != FocusState.Unfocused;

    /// <summary>Hands the node in keyboard focus to the canvas, which draws the focus ring around it.</summary>
    private void UpdateFocusRing() =>
        Canvas.KeyboardFocusNode = (HasKeyboard || NativeInputHasFocus) && _keyboardNavigating ? _peer?.FocusedPeer?.Source : null;

    private void OnElementGotFocus(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, this))
            return;

        // Tab came in from the native control before or after: the first or the last drawn node
        if (FocusState == FocusState.Keyboard && IsDown(VirtualKey.Tab) && EnsurePeer() is { FocusedPeer: null } peer)
        {
            _keyboardNavigating = true;
            peer.MoveFocusToNext(!IsDown(VirtualKey.Shift));
        }

        UpdateFocusRing();
    }

    private void OnElementLostFocus(object sender, RoutedEventArgs e)
    {
        if (_disposed || HasKeyboard || NativeInputHasFocus)
            return;

        _peer?.FocusedPeer?.Source?.OnAccessibilityFocused(false);
        _peer?.ClearVirtualFocus();
        UpdateFocusRing();
    }

    /// <summary>Tab / Shift+Tab walk the interactive nodes, Enter / Space activate, Escape leaves, other keys go to the node.</summary>
    private bool HandleNavigationKey(VirtualKey key)
    {
        var peer = EnsurePeer();
        if (peer == null)
            return false;

        // a control behind a dialog (tapped before it opened) is no focus: the keyboard starts in the dialog
        if (Canvas.AccessibilityManager.IsOutsideModal(peer.FocusedPeer?.Source))
            peer.ClearVirtualFocus();

        var mapped = KeyboardManager.MapToMaui(key);

        switch (key)
        {
            case VirtualKey.Tab:
                return Move(peer, !IsDown(VirtualKey.Shift)); // false past either end: WinUI moves focus out

            case VirtualKey.Enter or VirtualKey.Space when peer.FocusedPeer != null:
                peer.ActivateFocused();
                return true;

            case VirtualKey.Escape when peer.FocusedPeer != null:
                peer.FocusedPeer.Source?.OnAccessibilityFocused(false);
                peer.ClearVirtualFocus();
                UpdateFocusRing();
                return true;
        }

        // the focused list item was scrolled away: the keys go on from it
        if (peer.FocusedPeer == null && Canvas.AccessibilityManager.MoveFromLostRow(mapped))
        {
            _keyboardNavigating = true;
            return true;
        }

        // nothing in focus yet: an arrow starts keyboard navigation as Tab does, when the app asked for it
        if (peer.FocusedPeer == null)
            return Canvas.ArrowStartsNavigation(mapped) is { } forward && Move(peer, forward);

        // arrows / Home / End / PageUp / PageDown: a slider steps its value, else focus moves inside the list
        if (!SkiaAccessibilityManager.Key(peer.FocusedPeer.Source, mapped))
            return false;

        _keyboardNavigating = true;
        UpdateFocusRing();
        return true;
    }

    private bool Move(DrawnUiAutomationPeer peer, bool forward)
    {
        _keyboardNavigating = true;
        var moved = peer.MoveFocusToNext(forward);
        UpdateFocusRing();
        return moved;
    }

    /// <summary>Tab inside a drawn editor: the field lets go and focus moves to the next drawn node.</summary>
    internal bool TabOutOfEditor(SkiaEditor editor, bool forward)
    {
        var peer = EnsurePeer();
        Focus(FocusState.Programmatic);
        if (peer == null)
            return false;

        // from this field, also when a click focused it (a click does not move the keyboard's node)
        if (!ReferenceEquals(peer.FocusedPeer?.Source, editor))
            peer.NotifyFocusChanged(editor);

        var moved = Move(peer, forward);
        if (!moved)
            peer.ClearVirtualFocus();
        return moved;
    }
}

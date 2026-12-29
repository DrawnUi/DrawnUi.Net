using System.Runtime.Versioning;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using IValueProvider = Microsoft.UI.Xaml.Automation.Provider.IValueProvider;

namespace DrawnUi.Draw;

// ── Host interface ────────────────────────────────────────────────────────────
// Implemented by the platform view so the automation peer can read a11y state
// without a hard dependency on the private handler inner class.

[SupportedOSPlatform("windows")]
internal interface IDrawnUiA11yHost
{
    SkiaAccessibilityManager? A11yManager { get; set; }
    Func<(double x, double y)>? A11yGetOrigin { get; set; }
    Func<float>? A11yGetScale { get; set; }
    Microsoft.UI.Xaml.Automation.Peers.AutomationPeer? A11yPeer { get; set; }
}

// ── Container peer (backed by the SwapChainPanel platform view) ───────────────

[SupportedOSPlatform("windows")]
internal sealed class DrawnUiAutomationPeer : FrameworkElementAutomationPeer
{
    private readonly IDrawnUiA11yHost _host;
    private List<DrawnUiVirtualAutomationPeer> _cachedChildren = [];
    internal IReadOnlyList<DrawnUiVirtualAutomationPeer> CachedChildren => _cachedChildren;
    internal void EnsureChildrenCached() { if (_cachedChildren.Count == 0) GetChildrenCore(); }

    internal DrawnUiAutomationPeer(Microsoft.UI.Xaml.FrameworkElement owner, IDrawnUiA11yHost host)
        : base(owner)
    {
        _host = host;
    }

    // Stable peer cache: same ISkiaAccessibilityNode source → same peer instance.
    // WinUI3 finds siblings by reference equality inside GetChildrenCore results;
    // recreating new instances on every call breaks GetNextSibling navigation.
    private readonly Dictionary<ISkiaAccessibilityNode, DrawnUiVirtualAutomationPeer> _peerCache = new();

    // Which virtual peer currently holds keyboard focus (null = none).
    internal DrawnUiVirtualAutomationPeer? FocusedPeer { get; private set; }

    // Refresh the children now: keyboard navigation walks them, and without an AT client traversing
    // nobody else calls GetChildrenCore, so Tab kept the list of the first snapshot forever.
    internal void NotifyStructureChanged()
    {
        GetChildrenCore();
        RaiseStructureChangedEvent(AutomationStructureChangeType.ChildrenInvalidated, null);

        if (_liveWaiting.Count == 0)
            return;

        foreach (var peer in _cachedChildren.Where(p => p.Source != null && _liveWaiting.Contains(p.Source)))
            peer.RaiseLiveRegionChanged();
        _liveWaiting.Clear();
    }

    // live regions that changed before they had a peer (an empty status text has no size, so no node): read once they have
    private readonly HashSet<ISkiaAccessibilityNode> _liveWaiting = new();

    internal void NotifyLiveRegion(ISkiaAccessibilityNode node)
    {
        EnsureChildrenCached();
        if (_cachedChildren.FirstOrDefault(p => ReferenceEquals(p.Source, node)) is { } peer)
            peer.RaiseLiveRegionChanged();
        else
            _liveWaiting.Add(node);
    }

    internal void ClearVirtualFocus()
    {
        FocusedPeer = null;
    }

    // Returns true if focus moved to a child; false if we're past the boundary (let XAML Tab continue).
    internal bool MoveFocusToNext(bool forward)
    {
        if (_cachedChildren.Count == 0)
            GetChildren();
        if (_cachedChildren.Count == 0)
            return false;

        // a group of items (Aria.RoleList etc. on a container) is one Tab stop, the arrow keys move inside it
        var manager = _host.A11yManager;
        var focusable = _cachedChildren.Where(p => p.Source?.AccessibilityCanInteract == true
                                                   && manager?.IsTabStop(p.Source) != false).ToList();
        if (focusable.Count == 0)
            focusable = _cachedChildren;

        int current = FocusedPeer == null ? -1 : focusable.IndexOf(FocusedPeer);
        if (current < 0) // nothing in focus, or a control that takes no input any more
            current = manager?.TabStart(focusable.Select(p => p.Source), forward, FocusedPeer?.Source) ?? (forward ? -1 : focusable.Count);
        int next    = forward ? current + 1 : current - 1;
        if (manager?.KeyboardScope != null || manager?.ActiveModal != null)
            next = (next + focusable.Count) % focusable.Count; // inside an open popup Tab goes round, it never leaves

        if (next < 0 || next >= focusable.Count)
        {
            // past either end: leave the canvas' nodes, the next Tab starts over (WPF parity)
            FocusedPeer?.Source?.OnAccessibilityFocused(false);
            FocusedPeer?.RaisePropertyChangedEvent(AutomationElementIdentifiers.HasKeyboardFocusProperty, true, false);
            FocusedPeer = null;
            manager?.NotifyFocused(null);
            return false;
        }

        var prev = FocusedPeer;
        FocusedPeer = focusable[next];

        // Notify input controls (e.g. SkiaEditor) so they can activate/deactivate their
        // native input sink — gives Tab-in/Tab-out cursor behaviour matching standard fields.
        prev?.Source?.OnAccessibilityFocused(false);
        FocusedPeer.Source?.OnAccessibilityFocused(true);
        manager?.NotifyFocused(FocusedPeer.Source);
        if (FocusedPeer.Source is SkiaControl focusedControl)
            SkiaScroll.EnsureVisible(focusedControl);

        // Proper prev→next focus transition so Narrator reliably tracks virtual focus
        // even without an HWND-level change (same pattern as ListViewItemAutomationPeer).
        prev?.RaisePropertyChangedEvent(
            AutomationElementIdentifiers.HasKeyboardFocusProperty, true, false);
        FocusedPeer.RaisePropertyChangedEvent(
            AutomationElementIdentifiers.HasKeyboardFocusProperty, false, true);
        FocusedPeer.RaiseAutomationEvent(AutomationEvents.AutomationFocusChanged);

        return true;
    }

    internal void ActivateFocused()
    {
        // Called from OnCanvasKeyDown (already on main thread) — call directly.
        if (FocusedPeer?.Source != null)
        {
            FocusedPeer.RaiseAutomationEvent(AutomationEvents.InvokePatternOnInvoked);
            SkiaAccessibilityManager.Activate(FocusedPeer.Source);
            // Re-announce focused element so Narrator says the button name/role after invocation.
            FocusedPeer.RaiseAutomationEvent(AutomationEvents.AutomationFocusChanged);
        }
    }

    internal void NotifyFocusChanged(ISkiaAccessibilityNode? focused)
    {
        // Populate children cache if AT has not traversed yet.
        if (_cachedChildren.Count == 0)
            GetChildren();

        var prev = FocusedPeer;
        var peer = focused == null ? null : _cachedChildren.FirstOrDefault(p => ReferenceEquals(p.Source, focused));
        if (peer != null && ReferenceEquals(peer, prev))
            return; // Tab moved here and told the reader already

        FocusedPeer = peer;

        // Notify previous peer it lost focus — without this, Narrator keeps the old outline.
        if (prev != null && !ReferenceEquals(prev, FocusedPeer))
            prev.RaisePropertyChangedEvent(
                AutomationElementIdentifiers.HasKeyboardFocusProperty, true, false);

        if (FocusedPeer != null)
        {
            if (FocusedPeer.Source is SkiaControl focusedControl)
                SkiaScroll.EnsureVisible(focusedControl);

            // RaisePropertyChangedEvent signals Narrator even when canvas already holds
            // XAML focus and no HWND-level transition occurs — same pattern used by
            // ListViewItemAutomationPeer for in-list focus changes.
            FocusedPeer.RaisePropertyChangedEvent(
                AutomationElementIdentifiers.HasKeyboardFocusProperty, false, true);
            FocusedPeer.RaiseAutomationEvent(AutomationEvents.AutomationFocusChanged);
        }
    }

    protected override AutomationControlType GetAutomationControlTypeCore()
        => AutomationControlType.Pane;

    protected override string GetClassNameCore() => "DrawnUiCanvas";

    protected override AutomationPeer? GetPeerFromPointCore(Windows.Foundation.Point point)
    {
        if (_cachedChildren.Count == 0)
            GetChildren();

        for (int i = _cachedChildren.Count - 1; i >= 0; i--)
        {
            var child = _cachedChildren[i];
            var rect  = child.GetBoundingRectangle();
            if (point.X >= rect.Left && point.X <= rect.Right &&
                point.Y >= rect.Top  && point.Y <= rect.Bottom)
                return child;
        }
        return this;
    }

    protected override IList<AutomationPeer> GetChildrenCore()
    {
        var manager  = _host.A11yManager;
        var getScale = _host.A11yGetScale;
        if (manager == null || getScale == null)
            return base.GetChildrenCore() ?? [];

        manager.RefreshIfStale(getScale()); // a reader never gets the nodes of a page that left
        var snap = manager.Snapshot;
        var list = new List<DrawnUiVirtualAutomationPeer>(snap.Length);
        for (int i = 0; i < snap.Length; i++)
        {
            var node = snap[i];
            if (node.Source != null && _peerCache.TryGetValue(node.Source, out var existing))
            {
                existing.UpdateSnapshot(node, i);
                list.Add(existing);
            }
            else
            {
                var peer = new DrawnUiVirtualAutomationPeer(node, i, this, getScale);
                if (node.Source != null) _peerCache[node.Source] = peer;
                list.Add(peer);
            }
        }
        // forget peers whose node left the snapshot, they hold the removed controls (same rule as WPF)
        if (_peerCache.Count > list.Count * 2 + 16)
        {
            var alive = new HashSet<ISkiaAccessibilityNode>(list.Where(p => p.Source != null).Select(p => p.Source!));
            foreach (var dead in _peerCache.Keys.Where(k => !alive.Contains(k)).ToList())
                _peerCache.Remove(dead);
        }

        _cachedChildren = list;
        return [.. list];
    }
}

// ── Virtual peer (no backing UIElement) ──────────────────────────────────────

[SupportedOSPlatform("windows")]
// WinUI's IInvokeProvider spelled out: this file is in namespace DrawnUi.Draw, where DrawnUI's own COM IInvokeProvider
// (WindowsUiaInterfaces.cs, for the raw UIA provider) wins over a using. With that one the peer did not implement WinUI's,
// the Invoke pattern failed to cast (E_NOINTERFACE) and Narrator could not activate any drawn control.
internal sealed class DrawnUiVirtualAutomationPeer : AutomationPeer, Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider, IToggleProvider,
    IRangeValueProvider, IValueProvider, IScrollItemProvider, IExpandCollapseProvider
{
    private AccessibilityNode _node;
    private int _index;
    private readonly DrawnUiAutomationPeer _parent;
    private readonly Func<float> _getScale;

    internal ISkiaAccessibilityNode? Source => _node.Source;
    internal string? Role => _node.Role;

    internal void UpdateSnapshot(AccessibilityNode node, int index)
    {
        var wasPressed = _node.IsPressed;
        var wasExpanded = _node.IsExpanded;
        var wasValue = _node.Value;
        var wasText = _node.Text;
        _node  = node;
        _index = index;
        if (wasText != null && node.Text != null && wasText != node.Text)
            RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, wasText, node.Text);
        if (wasPressed != node.IsPressed)
            RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty, ToState(wasPressed), ToState(node.IsPressed));
        if (wasExpanded != node.IsExpanded && wasExpanded.HasValue && node.IsExpanded.HasValue)
            RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, ToExpandState(wasExpanded), ToExpandState(node.IsExpanded));
        if (wasValue is { } before && node.Value is { } now && before.Now != now.Now)
            RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, before.Now, now.Now);
    }

    internal DrawnUiVirtualAutomationPeer(
        AccessibilityNode node, int index,
        DrawnUiAutomationPeer parent,
        Func<float> getScale)
    {
        _node     = node;
        _index    = index;
        _parent   = parent;
        _getScale = getScale;
    }

    // ── Core overrides ────────────────────────────────────────────────────────

    // Read live label directly from Source so AT gets the latest value even before the
    // rate-limited snapshot rebuild fires.
    // a node whose title text says its name is not named again (every name is said once)
    protected override string GetNameCore()               => _node.NamedByChild ? string.Empty : Source?.AccessibilityLabel ?? _node.Label ?? string.Empty;
    protected override string GetHelpTextCore()           => _node.Hint  ?? string.Empty;
    protected override string GetClassNameCore()          => "DrawnUiElement";
    protected override string GetLocalizedControlTypeCore() => _node.Role ?? "custom";
    protected override string GetAutomationIdCore()       => $"drawnui_{_node.Id}";
    protected override string GetAcceleratorKeyCore()     => string.Empty;
    protected override string GetAccessKeyCore()          => string.Empty;
    protected override string GetItemStatusCore()         => string.Empty;
    protected override string GetItemTypeCore()           => string.Empty;

    protected override AutomationControlType GetAutomationControlTypeCore()
        => AriaToControlType(_node.Role);

    // a range control has a direction: without one VoiceOver read "circular slider", UIA clients guess the same
    protected override AutomationOrientation GetOrientationCore() => _node.Value is { } value
        ? value.Vertical ? AutomationOrientation.Vertical : AutomationOrientation.Horizontal
        : AutomationOrientation.None;

    protected override bool IsKeyboardFocusableCore() => _node.CanInteract;
    protected override bool IsEnabledCore()           => _node.CanInteract || !DrawnUi.Models.Aria.IsInteractiveRole(_node.Role);
    protected override bool IsOffscreenCore()         => false;
    protected override bool IsContentElementCore()    => true;
    protected override bool IsControlElementCore()    => true;
    protected override bool HasKeyboardFocusCore()    => ReferenceEquals(this, _parent.FocusedPeer);
    protected override bool IsPasswordCore()          => Source is SkiaEditor { IsPassword: true };
    protected override bool IsRequiredForFormCore()   => false;

    protected override AutomationLiveSetting GetLiveSettingCore() => (_node.Live ?? Source?.AccessibilityLive) switch
    {
        "assertive" => AutomationLiveSetting.Assertive,
        "polite"    => AutomationLiveSetting.Polite,
        _           => AutomationLiveSetting.Off,
    };

    internal void RaiseLiveRegionChanged()
    {
        // Refresh name from source so AT reads the latest value.
        RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    protected override Windows.Foundation.Rect GetBoundingRectangleCore()
    {
        // Use the parent peer's bounding rect (correct screen coords from FrameworkElementAutomationPeer)
        // as the canvas origin. _node.Rect is in DrawnUI logical units; multiply by renderingScale.
        var canvasRect = _parent.GetBoundingRectangle();
        var scale      = Math.Max(_getScale(), 1f);
        return new Windows.Foundation.Rect(
            canvasRect.X + _node.Rect.Left * scale,
            canvasRect.Y + _node.Rect.Top  * scale,
            _node.Rect.Width  * scale,
            _node.Rect.Height * scale);
    }

    protected override Windows.Foundation.Point GetClickablePointCore()
    {
        var r = GetBoundingRectangleCore();
        return new Windows.Foundation.Point(r.X + r.Width / 2, r.Y + r.Height / 2);
    }

    protected override AutomationPeer? GetLabeledByCore() => null;
    protected override IList<AutomationPeer>? GetChildrenCore() => null;

    protected override object? GetPatternCore(PatternInterface patternInterface) => patternInterface switch
    {
        PatternInterface.Invoke when _node.CanInteract => this,
        PatternInterface.Toggle when (Source?.AccessibilityIsPressed ?? _node.IsPressed).HasValue => this,
        PatternInterface.ExpandCollapse when IsExpanded.HasValue => this,
        PatternInterface.RangeValue when _node.Value.HasValue => this,
        PatternInterface.Value when TypedText != null || !string.IsNullOrEmpty(_node.Value?.Text) => this,
        PatternInterface.ScrollItem => this,
        _ => null,
    };

    // IRangeValueProvider: a slider / progress bar's value; read only for a progress bar and a slider that takes no input

    private AccessibilityValue RangeValue => Source?.GetAccessibilityValue() ?? _node.Value ?? default;

    double IRangeValueProvider.Value => RangeValue.Now;
    public double Minimum => RangeValue.Min;
    public double Maximum => RangeValue.Max;
    public double SmallChange => RangeValue.Step;
    public double LargeChange => Math.Max(RangeValue.Step, (RangeValue.Max - RangeValue.Min) / 10);
    bool IRangeValueProvider.IsReadOnly => RangeValue.Step <= 0 || !_node.CanInteract;

    void IRangeValueProvider.SetValue(double value)
    {
        var source = Source;
        if (source != null)
            MainThread.BeginInvokeOnMainThread(() => SkiaAccessibilityManager.SetValue(source, value));
    }

    // IValueProvider: a text field's typed text; the spoken text where a number alone is not it ("65%", "20 – 80")

    private string? TypedText => Source?.GetAccessibilityText() ?? _node.Text;

    string IValueProvider.Value => TypedText ?? RangeValue.Text ?? string.Empty;
    bool IValueProvider.IsReadOnly => TypedText == null || !_node.CanInteract;

    void IValueProvider.SetValue(string value)
    {
        var source = Source;
        if (source != null)
            MainThread.BeginInvokeOnMainThread(() => source.OnAccessibilitySetText(value));
    }

    // IScrollItemProvider: the scrolls above the node bring it into view, as keyboard focus does

    public void ScrollIntoView()
    {
        var source = Source;
        if (source != null)
            MainThread.BeginInvokeOnMainThread(() => SkiaAccessibilityManager.ScrollIntoView(source));
    }

    // UIA SetFocus moves the reader cursor onto the element; it must not activate it.
    // Same path as Tab: input controls get OnAccessibilityFocused (SkiaEditor opens its sink),
    // the manager's FocusChanged brings XAML focus to the canvas and raises the UIA focus events.
    protected override void SetFocusCore()
    {
        var source = _node.Source;
        if (source == null) return;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            var prev = _parent.FocusedPeer;
            if (ReferenceEquals(prev, this)) return;
            prev?.Source?.OnAccessibilityFocused(false);
            source.OnAccessibilityFocused(true);
            source.NotifyAccessibilityFocused(true);
        });
    }

    // IToggleProvider ─────────────────────────────────────────────────────────

    public void Toggle() => Invoke();

    public ToggleState ToggleState => ToState(Source?.AccessibilityIsPressed ?? _node.IsPressed);

    private static ToggleState ToState(bool? pressed) => pressed switch
    {
        true  => ToggleState.On,
        false => ToggleState.Off,
        _     => ToggleState.Indeterminate,
    };

    // IExpandCollapseProvider: the state only reports; Expand / Collapse tap the control, the app opens or closes it

    private bool? IsExpanded => Source?.AccessibilityIsExpanded ?? _node.IsExpanded;

    public ExpandCollapseState ExpandCollapseState => ToExpandState(IsExpanded);

    public void Expand()
    {
        if (IsExpanded == false)
            Invoke();
    }

    public void Collapse()
    {
        if (IsExpanded == true)
            Invoke();
    }

    private static ExpandCollapseState ToExpandState(bool? expanded) =>
        expanded == true ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    // IInvokeProvider ─────────────────────────────────────────────────────────

    public void Invoke()
    {
        var source = _node.Source;
        System.Diagnostics.Debug.WriteLine($"[A11y-UIA] Invoke() called on '{_node.Label}' role='{_node.Role}' source={(source == null ? "NULL" : source.GetType().Name)}");
        if (source != null)
        {
            RaiseAutomationEvent(AutomationEvents.InvokePatternOnInvoked);
            MainThread.BeginInvokeOnMainThread(() =>
            {
                SkiaAccessibilityManager.Activate(source);
                RaiseAutomationEvent(AutomationEvents.AutomationFocusChanged);
            });
        }
    }

    // ── Aria → AutomationControlType ─────────────────────────────────────────

    private static AutomationControlType AriaToControlType(string? role) => role switch
    {
        "button"           => AutomationControlType.Button,
        "link"             => AutomationControlType.Hyperlink,
        "checkbox"         => AutomationControlType.CheckBox,
        "radio"            => AutomationControlType.RadioButton,
        "switch"           => AutomationControlType.CheckBox,
        "slider"           => AutomationControlType.Slider,
        "spinbutton"       => AutomationControlType.Spinner,
        "textbox"          => AutomationControlType.Edit,
        "searchbox"        => AutomationControlType.Edit,
        "combobox"         => AutomationControlType.ComboBox,
        "listbox"          => AutomationControlType.List,
        "option"           => AutomationControlType.ListItem,
        "tab"              => AutomationControlType.TabItem,
        "tablist"          => AutomationControlType.Tab,
        "tabpanel"         => AutomationControlType.Pane,
        "menu"             => AutomationControlType.Menu,
        "menubar"          => AutomationControlType.MenuBar,
        "menuitem"         => AutomationControlType.MenuItem,
        "menuitemcheckbox" => AutomationControlType.MenuItem,
        "menuitemradio"    => AutomationControlType.MenuItem,
        "scrollbar"        => AutomationControlType.ScrollBar,
        "text"             => AutomationControlType.Text,
        "heading"          => AutomationControlType.Text,
        "img"              => AutomationControlType.Image,
        "list"             => AutomationControlType.List,
        "listitem"         => AutomationControlType.ListItem,
        "progressbar"      => AutomationControlType.ProgressBar,
        "tooltip"          => AutomationControlType.ToolTip,
        "group" or "radiogroup" => AutomationControlType.Group,
        "dialog"           => AutomationControlType.Pane,
        "alertdialog"      => AutomationControlType.Pane,
        "status"           => AutomationControlType.StatusBar,
        "alert"            => AutomationControlType.Text,
        "region"           => AutomationControlType.Pane,
        "navigation"       => AutomationControlType.Pane,
        "main"             => AutomationControlType.Pane,
        "separator"        => AutomationControlType.Separator,
        "presentation"     => AutomationControlType.Custom,
        _                  => AutomationControlType.Custom,
    };
}

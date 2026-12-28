using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using DrawnUi.Draw;
using DrawnUi.Views;
using IInvokeProvider = System.Windows.Automation.Provider.IInvokeProvider;
using Point = System.Windows.Point;


namespace DrawnUi.Wpf;

/// <summary>
/// UI Automation view of a <see cref="DrawnUiElement"/>: the element is a Pane whose children are
/// virtual peers, one per node of the engine's <see cref="SkiaAccessibilityManager.Snapshot"/>.
/// WPF port of the MAUI Windows peers (<c>Platforms/Windows/Accessibility/MauiWindowsAutomationPeer.cs</c>).
/// </summary>
internal sealed class DrawnUiElementAutomationPeer : FrameworkElementAutomationPeer
{
    private readonly DrawnUiElement _element;
    private List<DrawnUiVirtualAutomationPeer> _children = new();

    // Stable peers: the same source node keeps the same peer, or sibling navigation breaks.
    private readonly Dictionary<ISkiaAccessibilityNode, DrawnUiVirtualAutomationPeer> _cache = new();

    internal DrawnUiElementAutomationPeer(DrawnUiElement owner) : base(owner)
    {
        _element = owner;
    }

    /// <summary>The virtual peer holding keyboard focus, null when none.</summary>
    internal DrawnUiVirtualAutomationPeer FocusedPeer { get; private set; }

    internal DrawnUiElement Element => _element;

    internal void NotifyStructureChanged()
    {
        ResetChildrenCache();
        RaiseAutomationEvent(AutomationEvents.StructureChanged);

        if (_liveWaiting.Count == 0)
            return;

        GetChildrenCore();
        foreach (var peer in _children.Where(p => _liveWaiting.Contains(p.Source)))
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        _liveWaiting.Clear();
    }

    // live regions that changed before they had a peer (an empty status text has no size, so no node): read once they have
    private readonly HashSet<ISkiaAccessibilityNode> _liveWaiting = new();

    internal void ClearVirtualFocus()
    {
        var previous = FocusedPeer;
        FocusedPeer = null;
        previous?.Source?.OnAccessibilityFocused(false);
        previous?.RaisePropertyChangedEvent(AutomationElementIdentifiers.HasKeyboardFocusProperty, true, false);
    }

    /// <summary>Moves virtual focus; false when past either end, so WPF Tab navigation continues.</summary>
    internal bool MoveFocus(bool forward)
    {
        var canvas = _element.Canvas;
        var manager = canvas?.AccessibilityManager;

        // the snapshot is rebuilt at most once a second at a frame end: when the canvas went idle right after a change
        // (a page just opened), walk the current nodes, not the ones of the page that left (rendering runs on this thread)
        if (manager != null && manager.RefreshIfStale(canvas.RenderingScale))
            GetChildrenCore();

        EnsureChildren();
        // a group of items (Aria.RoleList etc. on a container) is one Tab stop, the arrow keys move inside it
        var focusable = _children.Where(p => p.Source?.AccessibilityCanInteract == true
                                             && manager?.IsTabStop(p.Source) != false).ToList();
        if (focusable.Count == 0)
            return false;

        var current = FocusedPeer == null ? -1 : focusable.IndexOf(FocusedPeer);
        if (current < 0) // nothing in focus, or a control that takes no input any more
            current = manager?.TabStart(focusable.Select(p => p.Source), forward, FocusedPeer?.Source) ?? (forward ? -1 : focusable.Count);
        var next = forward ? current + 1 : current - 1;
        if (manager?.KeyboardScope != null || manager?.ActiveModal != null)
            next = (next + focusable.Count) % focusable.Count; // inside an open popup Tab goes round, it never leaves
        if (next < 0 || next >= focusable.Count)
        {
            ClearVirtualFocus();
            manager?.NotifyFocused(null);
            return false;
        }

        SetFocused(focusable[next]);
        return true;
    }

    internal void ActivateFocused()
    {
        if (FocusedPeer?.Source == null)
            return;

        FocusedPeer.RaiseAutomationEvent(AutomationEvents.InvokePatternOnInvoked);
        SkiaAccessibilityManager.Activate(FocusedPeer.Source);
    }

    /// <summary>The engine reported a focus change (a control took focus by pointer).</summary>
    internal void NotifyFocusChanged(ISkiaAccessibilityNode focused)
    {
        EnsureChildren();
        var peer = focused == null ? null : _children.FirstOrDefault(p => ReferenceEquals(p.Source, focused));
        if (ReferenceEquals(peer, FocusedPeer))
            return;

        var previous = FocusedPeer;
        FocusedPeer = peer;
        if (peer?.Source is SkiaControl control)
            SkiaScroll.EnsureVisible(control);
        previous?.RaisePropertyChangedEvent(AutomationElementIdentifiers.HasKeyboardFocusProperty, true, false);
        peer?.RaisePropertyChangedEvent(AutomationElementIdentifiers.HasKeyboardFocusProperty, false, true);
        peer?.RaiseAutomationEvent(AutomationEvents.AutomationFocusChanged);
    }

    internal void NotifyLiveRegion(ISkiaAccessibilityNode node)
    {
        EnsureChildren();
        if (_children.FirstOrDefault(p => ReferenceEquals(p.Source, node)) is { } peer)
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        else
            _liveWaiting.Add(node);
    }

    private void SetFocused(DrawnUiVirtualAutomationPeer peer)
    {
        var previous = FocusedPeer;
        FocusedPeer = peer;

        // lets input controls (SkiaEditor) take / release their input sink on Tab-in / Tab-out
        previous?.Source?.OnAccessibilityFocused(false);
        peer.Source?.OnAccessibilityFocused(true);
        _element.Canvas?.AccessibilityManager.NotifyFocused(peer.Source);
        if (peer.Source is SkiaControl control)
            SkiaScroll.EnsureVisible(control); // same as MAUI Windows: the node Tab lands on scrolls into view

        previous?.RaisePropertyChangedEvent(AutomationElementIdentifiers.HasKeyboardFocusProperty, true, false);
        peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.HasKeyboardFocusProperty, false, true);
        peer.RaiseAutomationEvent(AutomationEvents.AutomationFocusChanged);
    }

    private void EnsureChildren()
    {
        if (_children.Count == 0)
            GetChildrenCore();
    }

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;

    protected override string GetClassNameCore() => "DrawnUiCanvas";

    protected override bool IsControlElementCore() => true;

    protected override bool IsContentElementCore() => true;

    protected override List<AutomationPeer> GetChildrenCore()
    {
        var manager = _element.Canvas?.AccessibilityManager;
        if (manager == null)
            return null;

        manager.RefreshIfStale(_element.Canvas.RenderingScale); // a reader never gets the nodes of a page that left
        var snapshot = manager.Snapshot;
        var list = new List<DrawnUiVirtualAutomationPeer>(snapshot.Length);
        for (var i = 0; i < snapshot.Length; i++)
        {
            var node = snapshot[i];
            if (node.Source != null && _cache.TryGetValue(node.Source, out var existing))
            {
                existing.Update(node, i);
                list.Add(existing);
            }
            else
            {
                var peer = new DrawnUiVirtualAutomationPeer(node, i, this);
                if (node.Source != null)
                    _cache[node.Source] = peer;
                list.Add(peer);
            }
        }

        // forget peers whose node left the snapshot
        if (_cache.Count > list.Count * 2 + 16)
        {
            var alive = new HashSet<ISkiaAccessibilityNode>(snapshot.Where(n => n.Source != null).Select(n => n.Source));
            foreach (var dead in _cache.Keys.Where(k => !alive.Contains(k)).ToList())
                _cache.Remove(dead);
        }

        _children = list;
        return list.Cast<AutomationPeer>().ToList();
    }

    protected override AutomationPeer GetPeerFromPointCore(Point point)
    {
        EnsureChildren();
        for (var i = _children.Count - 1; i >= 0; i--)
        {
            if (_children[i].GetBoundingRectangle().Contains(point))
                return _children[i];
        }

        return this;
    }
}

/// <summary>One accessibility node of the drawn tree; has no backing UIElement.</summary>
internal sealed class DrawnUiVirtualAutomationPeer : AutomationPeer, IInvokeProvider, IToggleProvider,
    IRangeValueProvider, IValueProvider, IScrollItemProvider, IExpandCollapseProvider
{
    private readonly DrawnUiElementAutomationPeer _parent;
    private AccessibilityNode _node;
    private int _index;

    internal DrawnUiVirtualAutomationPeer(AccessibilityNode node, int index, DrawnUiElementAutomationPeer parent)
    {
        _node = node;
        _index = index;
        _parent = parent;
    }

    internal ISkiaAccessibilityNode Source => _node.Source;

    /// <summary>Node rectangle in the element's device-independent units (DrawnUI points).</summary>
    internal System.Windows.Rect LocalRect => new(_node.Rect.Left, _node.Rect.Top, Math.Max(0, _node.Rect.Width), Math.Max(0, _node.Rect.Height));

    internal void Update(AccessibilityNode node, int index)
    {
        var wasValue = _node.Value;
        var wasExpanded = _node.IsExpanded;
        var wasText = _node.Text;
        _node = node;
        _index = index;
        if (wasText != null && node.Text != null && wasText != node.Text)
            RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, wasText, node.Text);
        if (wasExpanded != node.IsExpanded && wasExpanded.HasValue && node.IsExpanded.HasValue)
            RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, ToExpandState(wasExpanded), ToExpandState(node.IsExpanded));
        if (wasValue is { } before && node.Value is { } now && before.Now != now.Now)
            RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, before.Now, now.Now);
    }

    // live label: the snapshot is rate-limited, the source is not; a node whose title text says its name is not named again
    protected override string GetNameCore() => _node.NamedByChild ? string.Empty : Source?.AccessibilityLabel ?? _node.Label ?? string.Empty;
    protected override string GetHelpTextCore() => _node.Hint ?? string.Empty;
    protected override string GetClassNameCore() => "DrawnUiNode";
    protected override string GetLocalizedControlTypeCore() => _node.Role ?? "custom";
    protected override string GetAutomationIdCore() => $"drawnui_{_index}";
    protected override string GetAcceleratorKeyCore() => string.Empty;
    protected override string GetAccessKeyCore() => string.Empty;
    protected override string GetItemStatusCore() => string.Empty;
    protected override string GetItemTypeCore() => string.Empty;
    protected override AutomationControlType GetAutomationControlTypeCore() => AriaToControlType(_node.Role);
    // a range control has a direction (VoiceOver read "circular slider" without one)
    protected override AutomationOrientation GetOrientationCore() => _node.Value is { } value
        ? value.Vertical ? AutomationOrientation.Vertical : AutomationOrientation.Horizontal
        : AutomationOrientation.None;
    protected override bool IsKeyboardFocusableCore() => _node.CanInteract;
    // a control role that takes no input reads as unavailable, as on MAUI Windows (drawnui-cross 6c rule 2)
    protected override bool IsEnabledCore() => _node.CanInteract || !DrawnUi.Models.Aria.IsInteractiveRole(_node.Role);
    protected override bool IsOffscreenCore() => false;
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;
    protected override bool HasKeyboardFocusCore() => ReferenceEquals(this, _parent.FocusedPeer);
    protected override bool IsPasswordCore() => Source is SkiaEditor { IsPassword: true };
    protected override bool IsRequiredForFormCore() => false;
    protected override AutomationPeer GetLabeledByCore() => null;
    protected override List<AutomationPeer> GetChildrenCore() => null;

    protected override AutomationLiveSetting GetLiveSettingCore() => (_node.Live ?? Source?.AccessibilityLive) switch
    {
        "assertive" => AutomationLiveSetting.Assertive,
        "polite" => AutomationLiveSetting.Polite,
        _ => AutomationLiveSetting.Off,
    };

    protected override System.Windows.Rect GetBoundingRectangleCore()
    {
        var element = _parent.Element;
        if (PresentationSource.FromVisual(element) == null)
            return System.Windows.Rect.Empty;

        var local = LocalRect;
        var topLeft = element.PointToScreen(local.TopLeft);
        var bottomRight = element.PointToScreen(local.BottomRight);
        return new System.Windows.Rect(topLeft, bottomRight);
    }

    protected override Point GetClickablePointCore()
    {
        var rect = GetBoundingRectangleCore();
        return rect.IsEmpty ? new Point(double.NaN, double.NaN) : new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
    }

    public override object GetPattern(PatternInterface patternInterface) => patternInterface switch
    {
        PatternInterface.Invoke when _node.CanInteract => this,
        PatternInterface.Toggle when _node.CanInteract && (Source?.AccessibilityIsPressed ?? _node.IsPressed).HasValue => this,
        PatternInterface.ExpandCollapse when IsExpanded.HasValue => this,
        PatternInterface.RangeValue when _node.Value.HasValue => this, // also a read-only progress bar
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
            _parent.Element.Dispatcher.BeginInvoke(() => SkiaAccessibilityManager.SetValue(source, value));
    }

    // IValueProvider: a text field's typed text; the spoken text where a number alone is not it ("65%", "20 – 80")

    private string TypedText => Source?.GetAccessibilityText() ?? _node.Text;

    string IValueProvider.Value => TypedText ?? RangeValue.Text ?? string.Empty;
    bool IValueProvider.IsReadOnly => TypedText == null || !_node.CanInteract;

    void IValueProvider.SetValue(string value)
    {
        var source = Source;
        if (source != null)
            _parent.Element.Dispatcher.BeginInvoke(() => source.OnAccessibilitySetText(value));
    }

    // IScrollItemProvider: the scrolls above the node bring it into view, as keyboard focus does

    public void ScrollIntoView()
    {
        var source = Source;
        if (source != null)
            _parent.Element.Dispatcher.BeginInvoke(() => SkiaAccessibilityManager.ScrollIntoView(source));
    }

    protected override void SetFocusCore()
    {
        _parent.Element.Dispatcher.BeginInvoke(() =>
        {
            _parent.Element.Focus();
            _parent.NotifyFocusChanged(Source);
            _parent.Element.InvalidateFocusRing();
        });
    }

    /// <inheritdoc/>
    public void Invoke()
    {
        var source = Source;
        if (source == null)
            return;

        RaiseAutomationEvent(AutomationEvents.InvokePatternOnInvoked);
        _parent.Element.Dispatcher.BeginInvoke(() => SkiaAccessibilityManager.Activate(source));
    }

    /// <inheritdoc/>
    public void Toggle() => Invoke();

    /// <inheritdoc/>
    public ToggleState ToggleState => (Source?.AccessibilityIsPressed ?? _node.IsPressed) switch
    {
        true => ToggleState.On,
        false => ToggleState.Off,
        _ => ToggleState.Indeterminate,
    };

    // IExpandCollapseProvider: the state only reports; Expand / Collapse tap the control, the app opens or closes it

    private bool? IsExpanded => Source?.AccessibilityIsExpanded ?? _node.IsExpanded;

    /// <inheritdoc/>
    public ExpandCollapseState ExpandCollapseState => ToExpandState(IsExpanded);

    /// <inheritdoc/>
    public void Expand()
    {
        if (IsExpanded == false)
            Invoke();
    }

    /// <inheritdoc/>
    public void Collapse()
    {
        if (IsExpanded == true)
            Invoke();
    }

    private static ExpandCollapseState ToExpandState(bool? expanded) =>
        expanded == true ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    private static AutomationControlType AriaToControlType(string role) => role switch
    {
        "button" => AutomationControlType.Button,
        "link" => AutomationControlType.Hyperlink,
        "checkbox" or "switch" => AutomationControlType.CheckBox,
        "radio" => AutomationControlType.RadioButton,
        "slider" => AutomationControlType.Slider,
        "spinbutton" => AutomationControlType.Spinner,
        "textbox" or "searchbox" => AutomationControlType.Edit,
        "combobox" => AutomationControlType.ComboBox,
        "listbox" or "list" => AutomationControlType.List,
        "option" or "listitem" => AutomationControlType.ListItem,
        "tab" => AutomationControlType.TabItem,
        "tablist" => AutomationControlType.Tab,
        "menu" => AutomationControlType.Menu,
        "menubar" => AutomationControlType.MenuBar,
        "menuitem" or "menuitemcheckbox" or "menuitemradio" => AutomationControlType.MenuItem,
        "scrollbar" => AutomationControlType.ScrollBar,
        "text" or "heading" or "alert" => AutomationControlType.Text,
        "img" => AutomationControlType.Image,
        "progressbar" => AutomationControlType.ProgressBar,
        "tooltip" => AutomationControlType.ToolTip,
        "group" or "radiogroup" => AutomationControlType.Group,
        "status" => AutomationControlType.StatusBar,
        "separator" => AutomationControlType.Separator,
        "tabpanel" or "dialog" or "alertdialog" or "region" or "navigation" or "main" => AutomationControlType.Pane,
        _ => AutomationControlType.Custom,
    };
}

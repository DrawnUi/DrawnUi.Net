using System.Globalization;
using AppKit;
using CoreGraphics;
using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Views;
using Foundation;
using ObjCRuntime;

namespace DrawnUi.MacOS;

/// <summary>
/// VoiceOver, Voice Control and Full Keyboard Access: the view holds one accessibility element per node of the engine's
/// snapshot (<see cref="SkiaAccessibilityManager"/>), in reading order. Nothing is built until a client asks for the first time.
/// </summary>
public partial class DrawnUiView
{
    private Dictionary<int, DrawnUiAccessibilityElement> _a11yElements = new();
    private NSObject[] _a11yList = [];
    private int[] _a11yOrder = [];
    private NSTimer? _a11yRefresh;
    private bool _a11yOn;

    private SkiaAccessibilityManager A11y => Canvas.AccessibilityManager;

    private void EnsureAccessibility()
    {
        if (_a11yOn || _disposed)
            return;

        _a11yOn = true;
        A11y.Changed += OnA11yChanged;
        A11y.RebuildSkipped += OnA11yRebuildSkipped;
        A11y.FocusChanged += OnA11yFocusChanged;
        A11y.LiveRegionUpdated += OnA11yLiveRegion;
        A11y.ReaderRefocusRequested += OnA11yReaderRefocus;
        A11y.RefreshIfStale(Canvas.RenderingScale);
        UpdateA11yElements();
    }

    private void ReleaseAccessibility()
    {
        if (!_a11yOn)
            return;

        _a11yOn = false;
        A11y.Changed -= OnA11yChanged;
        A11y.RebuildSkipped -= OnA11yRebuildSkipped;
        A11y.FocusChanged -= OnA11yFocusChanged;
        A11y.LiveRegionUpdated -= OnA11yLiveRegion;
        A11y.ReaderRefocusRequested -= OnA11yReaderRefocus;
        _a11yRefresh?.Invalidate();
        foreach (var element in _a11yElements.Values)
            element.Node = null;
        _a11yElements.Clear();
        _a11yList = [];
        _a11yOrder = [];
    }

    // an element keeps its node id across rebuilds, so VoiceOver keeps its place; true when elements came, left or moved
    private bool UpdateA11yElements()
    {
        var snapshot = Array.FindAll(A11y.Snapshot, n => !SkiaAccessibilityManager.IsSilentGroup(n));
        var next = new Dictionary<int, DrawnUiAccessibilityElement>(snapshot.Length);
        var list = new NSObject[snapshot.Length];
        var order = new int[snapshot.Length];
        for (var i = 0; i < snapshot.Length; i++)
        {
            var node = snapshot[i];
            if (!_a11yElements.TryGetValue(node.Id, out var element))
                element = new DrawnUiAccessibilityElement(this);
            element.Update(node);
            next[node.Id] = element;
            list[i] = element;
            order[i] = node.Id;
        }

        if (order.AsSpan().SequenceEqual(_a11yOrder))
            return false;

        foreach (var (id, element) in _a11yElements)
        {
            if (next.ContainsKey(id))
                continue;
            element.Node = null;
            NSAccessibility.PostNotification(element, NSAccessibilityElement.UIElementDestroyedNotification);
        }

        _a11yElements = next;
        _a11yList = list;
        _a11yOrder = order;
        return true;
    }

    private DrawnUiAccessibilityElement? ElementOf(ISkiaAccessibilityNode? node) =>
        node != null && _a11yElements.TryGetValue(node.AccessibilityId, out var element) ? element : null;

    private void OnA11yChanged() => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (_a11yOn && UpdateA11yElements())
            NSAccessibility.PostNotification(this, NSAccessibilityElement.LayoutChangedNotification);
    });

    // a page that just opened may draw no more frames: rebuild the skipped snapshot once the rate limit allows
    private void OnA11yRebuildSkipped(long remainingMs) => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (!_a11yOn)
            return;

        _a11yRefresh?.Invalidate();
        var weak = new WeakReference<DrawnUiView>(this);
        _a11yRefresh = NSTimer.CreateScheduledTimer((Math.Max(1, remainingMs) + 16) / 1000.0, false, _ =>
        {
            if (weak.TryGetTarget(out var view) && view._a11yOn)
                view.A11y.RefreshIfStale(view.Canvas.RenderingScale);
        });
    });

    private void OnA11yFocusChanged(ISkiaAccessibilityNode? node) => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (!_a11yOn)
            return;

        A11y.NotifyReaderFocused(node);
        NSAccessibility.PostNotification((NSObject?)ElementOf(node) ?? this, NSAccessibilityElement.UIElementFocusedChangedNotification);
    });

    // VoiceOver's node left with its page: send it to the first node that says something
    private void OnA11yReaderRefocus(AccessibilityNode next) => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (_a11yOn && _a11yElements.TryGetValue(next.Id, out var element))
            NSAccessibility.PostNotification(element, NSAccessibilityElement.UIElementFocusedChangedNotification);
    });

    private void OnA11yLiveRegion(ISkiaAccessibilityNode node) => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (!_a11yOn || Window == null)
            return;

        var text = node.AccessibilityLabel;
        var value = node.GetAccessibilityValue()?.Text;
        if (!string.IsNullOrEmpty(value))
            text = string.IsNullOrEmpty(text) ? value : $"{text}, {value}";
        if (string.IsNullOrEmpty(text))
            return;

        var priority = node.AccessibilityLive == "assertive" ? 90 : 50; // NSAccessibilityPriorityHigh / Medium
        NSAccessibility.PostNotification(Window, NSAccessibilityElement.AnnouncementRequestedNotification,
            NSDictionary.FromObjectsAndKeys(
                [new NSString(text), NSNumber.FromInt32(priority)],
                [NSAccessibilityNotificationUserInfoKeys.AnnouncementKey, NSAccessibilityNotificationUserInfoKeys.PriorityKey]));
    });

    /// <summary>The reader moved to a node: scroll it in; a control that takes input gets the keyboard too.</summary>
    internal void OnReaderFocused(ISkiaAccessibilityNode source)
    {
        A11y.NotifyReaderFocused(source);
        SkiaAccessibilityManager.ScrollIntoReach(source);
        if (!source.AccessibilityCanInteract || ReferenceEquals(A11y.FocusedNode, source))
            return;

        Window?.MakeFirstResponder(this);
        A11y.FocusedNode?.OnAccessibilityFocused(false);
        source.OnAccessibilityFocused(true);
        A11y.NotifyFocused(source);
    }

    internal bool HasReaderFocus(ISkiaAccessibilityNode source) => ReferenceEquals(A11y.FocusedNode, source);

    /// <summary>A node's place on the screen. A node scrolled out of view waits just outside the canvas, on the side it comes in from.</summary>
    internal CGRect ScreenRect(AccessibilityNode node)
    {
        if (Window == null)
            return CGRect.Empty;

        var r = node.Rect;
        var local = new CGRect(r.Left, r.Top, r.Width, r.Height);
        if (r.IsEmpty && node.Source != null)
        {
            var side = A11y.OffscreenSide(node.Source);
            local = new CGRect(side.X * (Bounds.Width + 8), side.Y * (Bounds.Height + 8), Bounds.Width, Bounds.Height);
        }

        return NSAccessibility.GetFrameInView(this, local);
    }

    // the view itself is no element: its nodes stand directly in the window, nobody has to step into a group first
    [Export("isAccessibilityElement")]
    internal bool A11yIsElement() => false;

    [Export("accessibilityChildren")]
    internal NSArray A11yChildren()
    {
        EnsureAccessibility();
        return NSArray.FromNSObjects(_a11yList);
    }

    [Export("accessibilityHitTest:")]
    internal NSObject? A11yHitTest(CGPoint screenPoint)
    {
        EnsureAccessibility();
        if (Window == null)
            return null;

        var p = NSAccessibility.GetPointInView(this, screenPoint);
        for (var i = _a11yList.Length - 1; i >= 0; i--)
        {
            if (_a11yList[i] is DrawnUiAccessibilityElement { Node: { } node } element && node.Rect.Contains((float)p.X, (float)p.Y))
                return element;
        }

        return Window;
    }

    [Export("accessibilityFocusedUIElement")]
    internal NSObject? A11yFocused()
    {
        EnsureAccessibility();
        return (NSObject?)ElementOf(A11y.FocusedNode) ?? Window;
    }
}

/// <summary>One node of the snapshot. Name and value are read from the control when asked, the snapshot may be a second old.</summary>
[Register("DrawnUiAccessibilityElement")]
internal sealed class DrawnUiAccessibilityElement : NSAccessibilityElement
{
    private readonly WeakReference<DrawnUiView> _view;

    public DrawnUiAccessibilityElement(DrawnUiView view) => _view = new(view);

    public AccessibilityNode? Node;

    private DrawnUiView? View => _view.TryGetTarget(out var view) ? view : null;

    private ISkiaAccessibilityNode? Source => Node?.Source;

    private bool? Pressed => Source?.AccessibilityIsPressed ?? Node?.IsPressed;

    private bool? Expanded => Source?.AccessibilityIsExpanded ?? Node?.IsExpanded;

    private AccessibilityValue? Range => Node?.Value is { } value ? Source?.GetAccessibilityValue() ?? value : null;

    private string? Typed => Source?.GetAccessibilityText() ?? Node?.Text;

    private bool IsField => Node?.Role is "textbox" or "searchbox";

    private bool Adjustable => Node is { CanInteract: true, Value.Step: > 0 };

    public void Update(AccessibilityNode node)
    {
        var was = Node;
        Node = node;
        if (was == null)
            return;

        if (was.Value != node.Value || was.Text != node.Text || was.IsPressed != node.IsPressed)
            NSAccessibility.PostNotification(this, NSAccessibilityElement.ValueChangedNotification);
        if (was.IsExpanded != node.IsExpanded && node.IsExpanded is { } open)
            NSAccessibility.PostNotification(this, open ? NSAccessibilityElement.RowExpandedNotification : NSAccessibilityElement.RowCollapsedNotification);
        if (was.Label != node.Label)
            NSAccessibility.PostNotification(this, NSAccessibilityElement.TitleChangedNotification);
    }

    [Export("isAccessibilityElement")]
    internal bool IsElement() => Node != null;

    [Export("accessibilityParent")]
    internal NSObject? Parent() => View is { } view ? NSAccessibility.GetUnignoredAncestor(view) : null;

    [Export("accessibilityWindow")]
    internal NSObject? InWindow() => View?.Window;

    [Export("accessibilityTopLevelUIElement")]
    internal NSObject? TopLevel() => View?.Window;

    [Export("accessibilityFrame")]
    internal CGRect Frame() => Node is { } node && View is { } view ? view.ScreenRect(node) : CGRect.Empty;

    [Export("accessibilityRole")]
    internal NSString Role() => new(Node?.Role switch
    {
        "button" when Pressed.HasValue => "AXCheckBox", // a toggle button: read as on / off
        "button" or "option" => "AXButton",
        "tab" or "radio" or "menuitemradio" => "AXRadioButton",
        "checkbox" or "switch" or "menuitemcheckbox" => "AXCheckBox",
        "link" => "AXLink",
        "img" => "AXImage",
        "heading" => "AXHeading",
        "text" or "alert" or "status" or "tooltip" => "AXStaticText",
        "slider" => "AXSlider",
        "spinbutton" => "AXIncrementor",
        "progressbar" => "AXProgressIndicator",
        "textbox" or "searchbox" => "AXTextField",
        "combobox" => "AXPopUpButton",
        "menuitem" => Node.IsExpanded.HasValue ? "AXMenuButton" : "AXButton",
        "separator" => "AXSplitter",
        _ => Node is { CanInteract: true } ? "AXButton" : "AXGroup",
    });

    [Export("accessibilitySubrole")]
    internal NSString? Subrole() => Node?.Role switch
    {
        "switch" => new NSString("AXSwitch"),
        "button" when Pressed.HasValue => new NSString("AXSwitch"), // VoiceOver never says "off" for an AXToggle
        "tab" => new NSString("AXTabButton"),
        "searchbox" => new NSString("AXSearchField"),
        "textbox" when Source is SkiaEditor { IsPassword: true } => new NSString("AXSecureTextField"),
        _ => null,
    };

    [Export("accessibilityRoleDescription")]
    internal NSString? RoleText() =>
        NSAccessibility.GetRoleDescription(Role(), Subrole()!) is { Length: > 0 } text ? new NSString(text) : null;

    private string? Name => Node is null or { NamedByChild: true } ? null : Source?.AccessibilityLabel ?? Node.Label;

    // a text says itself as its value, as native labels do
    private bool SaysItself => Node?.Role is "text" or "alert" or "status" or "tooltip";

    [Export("accessibilityLabel")]
    internal NSString? Label() => !SaysItself && Name is { Length: > 0 } name ? new NSString(name) : null;

    [Export("accessibilityHelp")]
    internal NSString? Help() => Node?.Hint is { Length: > 0 } hint ? new NSString(hint) : null;

    [Export("accessibilityValue")]
    internal NSObject? Value()
    {
        if (Node == null)
            return null;
        if (SaysItself)
            return new NSString(Name ?? string.Empty);
        if (IsField)
            return new NSString(Typed ?? string.Empty);
        if (Pressed is { } pressed)
            return NSNumber.FromInt32(pressed ? 1 : 0);
        // a heading's value would be its level, which a node does not know
        return Range is { } range ? NSNumber.FromDouble(range.Now) : null;
    }

    [Export("setAccessibilityValue:")]
    internal void SetValue(NSObject? value)
    {
        if (Source is not { } source || Node is not { CanInteract: true })
            return;
        if (value is NSNumber number)
            SkiaAccessibilityManager.SetValue(source, number.DoubleValue);
        else if (value != null)
            source.OnAccessibilitySetText(value.ToString());
    }

    [Export("accessibilityValueDescription")]
    internal NSString? ValueText() => Range is { } range
        ? new NSString(string.IsNullOrEmpty(range.Text) ? range.Now.ToString("0.###", CultureInfo.CurrentCulture) : range.Text)
        : null;

    [Export("accessibilityMinValue")]
    internal NSObject? MinValue() => Range is { } range ? NSNumber.FromDouble(range.Min) : null;

    [Export("accessibilityMaxValue")]
    internal NSObject? MaxValue() => Range is { } range ? NSNumber.FromDouble(range.Max) : null;

    [Export("accessibilityOrientation")]
    internal nint Orientation() => Range is { } range ? range.Vertical ? 1 : 2 : 0;

    [Export("isAccessibilityEnabled")]
    internal bool Enabled() => Node is { } node && (node.CanInteract || !Aria.IsInteractiveRole(node.Role));

    [Export("isAccessibilityExpanded")]
    internal bool IsOpen() => Expanded == true;

    [Export("isAccessibilityFocused")]
    internal bool Focused() => Source is { } source && View?.HasReaderFocus(source) == true;

    [Export("setAccessibilityFocused:")]
    internal void SetFocused(bool focused)
    {
        if (focused && Source is { } source)
            View?.OnReaderFocused(source);
    }

    // a text field's text and selection

    private SkiaEditor? Editor => Source is SkiaEditor { IsPassword: false } editor ? editor : null;

    [Export("accessibilityNumberOfCharacters")]
    internal nint CharacterCount() => Typed?.Length ?? 0;

    [Export("accessibilitySelectedTextRange")]
    internal NSRange SelectedRange() => Editor is { } editor ? new NSRange(editor.CursorPosition, editor.SelectionLength) : new NSRange(0, 0);

    [Export("accessibilitySelectedText")]
    internal NSString? SelectedText() => Editor is { } editor ? new NSString(editor.GetSelectedText() ?? string.Empty) : null;

    [Export("accessibilityStringForRange:")]
    internal NSString? StringForRange(NSRange range)
    {
        var text = Typed;
        if (text == null || range.Location < 0 || range.Location > text.Length)
            return null;
        return new NSString(text.Substring((int)range.Location, (int)Math.Min(range.Length, text.Length - range.Location)));
    }

    // actions

    [Export("accessibilityPerformPress")]
    internal bool Press() => Node is { CanInteract: true } && SkiaAccessibilityManager.Activate(Source);

    [Export("accessibilityPerformIncrement")]
    internal bool Increment() => Adjustable && SkiaAccessibilityManager.Adjust(Source, true);

    [Export("accessibilityPerformDecrement")]
    internal bool Decrement() => Adjustable && SkiaAccessibilityManager.Adjust(Source, false);

    /// <summary>Only what the node has: VoiceOver would offer a press on a text, or call every node collapsed.</summary>
    [Export("isAccessibilitySelectorAllowed:")]
    internal bool Allowed(Selector selector) => selector.Name switch
    {
        "accessibilityPerformPress" => Node is { CanInteract: true },
        "accessibilityPerformIncrement" or "accessibilityPerformDecrement" => Adjustable,
        "setAccessibilityValue:" => Node is { CanInteract: true } && (IsField || Adjustable),
        "isAccessibilityExpanded" => Expanded.HasValue,
        "accessibilityMinValue" or "accessibilityMaxValue" or "accessibilityValueDescription" or "accessibilityOrientation" => Range.HasValue,
        "accessibilityNumberOfCharacters" or "accessibilitySelectedText" or "accessibilitySelectedTextRange" or "accessibilityStringForRange:" => IsField,
        _ => RespondsToSelector(selector),
    };

    // "scroll to visible" has no method of its own in the protocol, only this older pair

    [Export("accessibilityActionNames")]
    internal NSArray ActionNames()
    {
        var names = new List<NSObject> { NSAccessibilityActions.ScrollToVisibleAction };
        if (Node is { CanInteract: true })
            names.Add(NSAccessibilityActions.PressAction);
        if (Adjustable)
        {
            names.Add(NSAccessibilityActions.IncrementAction);
            names.Add(NSAccessibilityActions.DecrementAction);
        }

        return NSArray.FromNSObjects(names.ToArray());
    }

    [Export("accessibilityActionDescription:")]
    internal NSString? ActionText(NSString action) => new(NSAccessibility.GetActionDescription(action) ?? string.Empty);

    [Export("accessibilityPerformAction:")]
    internal void Perform(NSString action)
    {
        switch (action.ToString())
        {
            case "AXPress": Press(); break;
            case "AXIncrement": Increment(); break;
            case "AXDecrement": Decrement(); break;
            case "AXScrollToVisible" when Source is { } source: SkiaAccessibilityManager.ScrollIntoReach(source); break;
        }
    }
}

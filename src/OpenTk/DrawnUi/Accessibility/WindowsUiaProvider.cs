using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DrawnUi.Draw;
using DrawnUi.Views;

namespace DrawnUi.OpenTk;

// COM interfaces, UiaControlType/UiaPropertyId/UiaRect/UiaProviderOptions/UiaNavigateDirection
// are in DrawnUi.Draw (shared project: Shared/Platforms/Windows/WindowsUiaInterfaces.cs).

// ── Root provider ─────────────────────────────────────────────────────────────

[SupportedOSPlatform("windows")]
[ComVisible(true)]
internal sealed class WindowRootProvider
    : IRawElementProviderSimple, IRawElementProviderFragment, IRawElementProviderFragmentRoot
{
    private readonly nint _hwnd;
    internal readonly SkiaAccessibilityManager Manager;
    private readonly Func<float> _getScale;

    internal WindowRootProvider(nint hwnd, SkiaAccessibilityManager manager, Func<float> getScale)
    {
        _hwnd     = hwnd;
        Manager   = manager;
        _getScale = getScale;
    }

    internal float Scale => Math.Max(_getScale(), 1f);

    // IRawElementProviderSimple ───────────────────────────────────────────────

    public UiaProviderOptions ProviderOptions =>
        UiaProviderOptions.ServerSideProvider | UiaProviderOptions.UseComThreading;

    public object? GetPatternProvider(int patternId) => null;

    public object? GetPropertyValue(int propertyId) => propertyId switch
    {
        UiaPropertyId.ControlType      => UiaControlType.Pane,
        UiaPropertyId.IsControlElement => false,
        UiaPropertyId.IsContentElement => false,
        _ => null
    };

    public IRawElementProviderSimple? HostRawElementProvider
    {
        get
        {
            UiaHostProviderFromHwnd(_hwnd, out var p);
            return p;
        }
    }

    // IRawElementProviderFragment ─────────────────────────────────────────────

    public IRawElementProviderFragment? Navigate(UiaNavigateDirection direction)
    {
        var snap = Manager.Snapshot;
        Trace.WriteLine($"[UIA] Root.Navigate({direction}) snapshot={snap.Length}");
        return direction switch
        {
            UiaNavigateDirection.FirstChild => snap.Length > 0 ? MakeChild(snap[0], 0) : null,
            UiaNavigateDirection.LastChild  => snap.Length > 0 ? MakeChild(snap[^1], snap.Length - 1) : null,
            _ => null
        };
    }

    public int[]? GetRuntimeId() => null;

    public UiaRect BoundingRectangle => default;

    public object[]? GetEmbeddedFragmentRoots() => null;

    public void SetFocus() { }

    public IRawElementProviderFragmentRoot? FragmentRoot => this;

    // IRawElementProviderFragmentRoot ─────────────────────────────────────────

    public IRawElementProviderFragment? ElementProviderFromPoint(double x, double y)
    {
        var origin = GetClientScreenOrigin(_hwnd);
        var scale  = Scale;
        var snap   = Manager.Snapshot;

        // Reverse order: topmost (last) wins.
        for (int i = snap.Length - 1; i >= 0; i--)
        {
            var n = snap[i];
            var sl = origin.x + n.Rect.Left   * scale;
            var st = origin.y + n.Rect.Top    * scale;
            var sr = sl       + n.Rect.Width  * scale;
            var sb = st       + n.Rect.Height * scale;
            if (x >= sl && x <= sr && y >= st && y <= sb)
                return MakeChild(n, i);
        }
        return this;
    }

    /// <summary>The node keyboard navigation is on, so a screen reader asking where the focus is gets it.</summary>
    public IRawElementProviderFragment? GetFocus()
    {
        var focused = Manager.FocusedNode;
        if (focused == null)
            return null;

        var snap = Manager.Snapshot;
        var index = Array.FindIndex(snap, n => ReferenceEquals(n.Source, focused));
        return index < 0 ? null : MakeChild(snap[index], index);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    internal VirtualElementProvider MakeChild(AccessibilityNode node, int index)
        => new(node, index, this, _hwnd, _getScale);

    internal static (double x, double y) GetClientScreenOrigin(nint hwnd)
    {
        var pt = new POINT();
        ClientToScreen(hwnd, ref pt);
        return (pt.X, pt.Y);
    }

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint hwnd, ref POINT pt);

    [DllImport("UIAutomationCore.dll")]
    private static extern int UiaHostProviderFromHwnd(
        nint hwnd,
        [MarshalAs(UnmanagedType.Interface)] out IRawElementProviderSimple ppProvider);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }
}

// ── Virtual element provider ──────────────────────────────────────────────────

[SupportedOSPlatform("windows")]
[ComVisible(true)]
internal sealed class VirtualElementProvider
    : IRawElementProviderSimple, IRawElementProviderFragment, IInvokeProvider,
      IUiaToggleProvider, IUiaRangeValueProvider, IUiaValueProvider, IUiaScrollItemProvider, IUiaExpandCollapseProvider
{
    private readonly AccessibilityNode _node;
    private readonly int _index;
    private readonly WindowRootProvider _root;
    private readonly nint _hwnd;
    private readonly Func<float> _getScale;

    private const int UiaAppendRuntimeId = 3;

    internal VirtualElementProvider(
        AccessibilityNode node, int index,
        WindowRootProvider root, nint hwnd, Func<float> getScale)
    {
        _node     = node;
        _index    = index;
        _root     = root;
        _hwnd     = hwnd;
        _getScale = getScale;
    }

    // IRawElementProviderSimple ───────────────────────────────────────────────

    public UiaProviderOptions ProviderOptions =>
        UiaProviderOptions.ServerSideProvider | UiaProviderOptions.UseComThreading;

    public object? GetPatternProvider(int patternId) => patternId switch
    {
        UiaPatternId.Invoke when _node.CanInteract => this,
        UiaPatternId.Toggle when _node.CanInteract && (_node.Source?.AccessibilityIsPressed ?? _node.IsPressed).HasValue => this,
        UiaPatternId.ExpandCollapse when IsExpanded.HasValue => this,
        UiaPatternId.RangeValue when _node.Value.HasValue => this, // also a read-only progress bar
        UiaPatternId.Value when TypedText != null || !string.IsNullOrEmpty(_node.Value?.Text) => this,
        UiaPatternId.ScrollItem => this,
        _ => null
    };

    // Toggle: a switch / checkbox's state, pressing it activates the node as Invoke does
    void IUiaToggleProvider.Toggle() => Invoke();
    int IUiaToggleProvider.ToggleState => (_node.Source?.AccessibilityIsPressed ?? _node.IsPressed) switch { true => 1, false => 0, _ => 2 };

    // ExpandCollapse: open or closed only reports; Expand / Collapse tap the control, the app opens or closes it
    private bool? IsExpanded => _node.Source?.AccessibilityIsExpanded ?? _node.IsExpanded;
    void IUiaExpandCollapseProvider.Expand() { if (IsExpanded == false) Invoke(); }
    void IUiaExpandCollapseProvider.Collapse() { if (IsExpanded == true) Invoke(); }
    int IUiaExpandCollapseProvider.ExpandCollapseState => IsExpanded == true ? 1 : 0;

    // RangeValue: a slider / progress bar's value; read only for a progress bar and a slider that takes no input
    private AccessibilityValue RangeValue => _node.Source?.GetAccessibilityValue() ?? _node.Value ?? default;
    double IUiaRangeValueProvider.Value => RangeValue.Now;
    bool IUiaRangeValueProvider.IsReadOnly => RangeValue.Step <= 0 || !_node.CanInteract;
    double IUiaRangeValueProvider.Maximum => RangeValue.Max;
    double IUiaRangeValueProvider.Minimum => RangeValue.Min;
    double IUiaRangeValueProvider.LargeChange => Math.Max(RangeValue.Step, (RangeValue.Max - RangeValue.Min) / 10);
    double IUiaRangeValueProvider.SmallChange => RangeValue.Step;
    void IUiaRangeValueProvider.SetValue(double val)
    {
        var source = _node.Source;
        if (source != null)
            MainThread.BeginInvokeOnMainThread(() => SkiaAccessibilityManager.SetValue(source, val));
    }

    // Value: a text field's typed text; the spoken text where a number alone is not it ("65%", "20 – 80")
    private string? TypedText => _node.Source?.GetAccessibilityText() ?? _node.Text;
    string IUiaValueProvider.Value => TypedText ?? RangeValue.Text ?? string.Empty;
    bool IUiaValueProvider.IsReadOnly => TypedText == null || !_node.CanInteract;
    void IUiaValueProvider.SetValue(string val)
    {
        var source = _node.Source;
        if (source != null)
            MainThread.BeginInvokeOnMainThread(() => source.OnAccessibilitySetText(val));
    }

    // ScrollItem: the scrolls above the node bring it into view, as keyboard focus does
    void IUiaScrollItemProvider.ScrollIntoView()
    {
        var source = _node.Source;
        if (source != null)
            MainThread.BeginInvokeOnMainThread(() => SkiaAccessibilityManager.ScrollIntoView(source));
    }

    public void Invoke()
    {
        var source = _node.Source;
        if (source != null)
            MainThread.BeginInvokeOnMainThread(() => SkiaAccessibilityManager.Activate(source));
    }

    public object? GetPropertyValue(int propertyId) => propertyId switch
    {
        UiaPropertyId.Name                 => _node.NamedByChild ? null : _node.Label, // a title text inside says it
        UiaPropertyId.Orientation          => _node.Value is { } value ? (value.Vertical ? 2 : 1) : 0,
        UiaPropertyId.HelpText             => _node.Hint,
        UiaPropertyId.ControlType          => AriaToControlType(_node.Role),
        UiaPropertyId.LocalizedControlType => _node.Role ?? "custom",
        UiaPropertyId.IsKeyboardFocusable  => _node.CanInteract,
        UiaPropertyId.HasKeyboardFocus     => _node.Source != null && ReferenceEquals(_node.Source, _root.Manager.FocusedNode),
        UiaPropertyId.IsEnabled            => _node.CanInteract || !DrawnUi.Models.Aria.IsInteractiveRole(_node.Role),
        UiaPropertyId.IsControlElement     => true,
        UiaPropertyId.IsContentElement     => true,
        _ => null
    };

    public IRawElementProviderSimple? HostRawElementProvider => null;

    // IRawElementProviderFragment ─────────────────────────────────────────────

    public IRawElementProviderFragment? Navigate(UiaNavigateDirection direction)
    {
        var snap = _root.Manager.Snapshot;
        return direction switch
        {
            UiaNavigateDirection.Parent          => _root,
            UiaNavigateDirection.NextSibling     => _index + 1 < snap.Length
                                                        ? _root.MakeChild(snap[_index + 1], _index + 1)
                                                        : null,
            UiaNavigateDirection.PreviousSibling => _index > 0
                                                        ? _root.MakeChild(snap[_index - 1], _index - 1)
                                                        : null,
            _ => null
        };
    }

    public int[]? GetRuntimeId() => [UiaAppendRuntimeId, _node.Id];

    public UiaRect BoundingRectangle
    {
        get
        {
            var origin = WindowRootProvider.GetClientScreenOrigin(_hwnd);
            var scale  = Math.Max(_getScale(), 1f);
            return new UiaRect
            {
                left   = origin.x + _node.Rect.Left   * scale,
                top    = origin.y + _node.Rect.Top    * scale,
                width  = _node.Rect.Width  * scale,
                height = _node.Rect.Height * scale,
            };
        }
    }

    public object[]? GetEmbeddedFragmentRoots() => null;

    // UIA SetFocus moves the reader cursor onto the element; it must not activate it.
    public void SetFocus()
    {
        var source = _node.Source;
        if (source == null) return;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            source.OnAccessibilityFocused(true);
            source.NotifyAccessibilityFocused(true);
        });
    }

    public IRawElementProviderFragmentRoot? FragmentRoot => _root;

    // ── Aria → UIA control type ───────────────────────────────────────────────

    private static int AriaToControlType(string? role) => role switch
    {
        "button"           => UiaControlType.Button,
        "link"             => UiaControlType.Hyperlink,
        "checkbox"         => UiaControlType.CheckBox,
        "radio"            => UiaControlType.RadioButton,
        "switch"           => UiaControlType.CheckBox,
        "slider"           => UiaControlType.Slider,
        "spinbutton"       => UiaControlType.Spinner,
        "textbox"          => UiaControlType.Edit,
        "searchbox"        => UiaControlType.Edit,
        "combobox"         => UiaControlType.ComboBox,
        "listbox"          => UiaControlType.List,
        "option"           => UiaControlType.ListItem,
        "tab"              => UiaControlType.TabItem,
        "tablist"          => UiaControlType.Tab,
        "tabpanel"         => UiaControlType.Pane,
        "menu"             => UiaControlType.Menu,
        "menubar"          => UiaControlType.MenuBar,
        "menuitem"         => UiaControlType.MenuItem,
        "menuitemcheckbox" => UiaControlType.MenuItem,
        "menuitemradio"    => UiaControlType.MenuItem,
        "scrollbar"        => UiaControlType.ScrollBar,
        "text"             => UiaControlType.Text,
        "heading"          => UiaControlType.Text,
        "img"              => UiaControlType.Image,
        "list"             => UiaControlType.List,
        "listitem"         => UiaControlType.ListItem,
        "progressbar"      => UiaControlType.ProgressBar,
        "tooltip"          => UiaControlType.ToolTip,
        "group" or "radiogroup" => UiaControlType.Group,
        "dialog"           => UiaControlType.Pane,
        "alertdialog"      => UiaControlType.Pane,
        "status"           => UiaControlType.StatusBar,
        "alert"            => UiaControlType.Text,
        "region"           => UiaControlType.Pane,
        "navigation"       => UiaControlType.Pane,
        "main"             => UiaControlType.Pane,
        "separator"        => UiaControlType.Separator,
        "presentation"     => UiaControlType.Custom,
        _                  => UiaControlType.Custom,
    };
}

internal enum StructureChangeType
{
    ChildrenAdded       = 0,
    ChildrenRemoved     = 1,
    ChildrenReordered   = 2,
    ChildrenBulkAdded   = 3,
    ChildrenBulkRemoved = 4,
    ChildrenInvalidated = 5,
}

// ── Orchestrator ──────────────────────────────────────────────────────────────

[SupportedOSPlatform("windows")]
internal sealed class WindowsUiaProvider : IDisposable
{
    private readonly nint _hwnd;
    private readonly WindowRootProvider _root;
    private readonly SkiaAccessibilityManager _manager;

    private const uint WM_GETOBJECT   = 0x003D;
    private static readonly nint UiaRootObjectId = (nint)(-25);

    internal WindowsUiaProvider(nint hwnd, SkiaAccessibilityManager manager, Func<float> getScale)
    {
        _hwnd    = hwnd;
        _manager = manager;
        _root    = new WindowRootProvider(hwnd, manager, getScale);
        _manager.Changed += OnSnapshotChanged;
        _manager.ReaderRefocusRequested += OnReaderRefocus;
        _manager.RebuildSkipped += OnRebuildSkipped;
        _getScale = getScale;
    }

    private readonly Func<float> _getScale;
    private System.Threading.Timer? _refresh;

    // a page that just opened may draw no more frames once its slide ends (Dynamic mode stops rendering at rest): rebuild
    // the skipped snapshot once the rate limit allows, so a screen reader never keeps the previous page's nodes
    private void OnRebuildSkipped(long remainingMs)
    {
        var due = Math.Max(1, remainingMs) + 16;
        if (_refresh == null)
            _refresh = new System.Threading.Timer(_ => _manager.RefreshIfStale(Math.Max(_getScale(), 1f)), null, due, System.Threading.Timeout.Infinite);
        else
            _refresh.Change(due, System.Threading.Timeout.Infinite);
    }

    // the screen reader follows UI Automation focus: when a rebuild drops the node in focus (its page closed), focus
    // moves to the first node that says something instead of staying on an empty spot
    private void OnReaderRefocus(AccessibilityNode next)
    {
        var source = next.Source;
        if (source != null)
            MainThread.BeginInvokeOnMainThread(() => _manager.NotifyFocused(source));
    }

    internal nint HandleMessage(uint msg, nint wParam, nint lParam)
    {
        if (msg != WM_GETOBJECT) return 0;

        Trace.WriteLine($"[UIA] WM_GETOBJECT lParam=0x{lParam:X} UiaRootId=0x{UiaRootObjectId:X} snapshot={_manager.Snapshot.Length}");

        if (lParam == UiaRootObjectId)
        {
            var result = UiaReturnRawElementProvider(_hwnd, wParam, lParam, _root);
            Trace.WriteLine($"[UIA] UiaReturnRawElementProvider → 0x{result:X}");
            return result;
        }
        return 0;
    }

    private void OnSnapshotChanged()
    {
        Trace.WriteLine($"[UIA] Snapshot changed → {_manager.Snapshot.Length} nodes, raising StructureChanged");
        UiaRaiseStructureChangedEvent(_root, StructureChangeType.ChildrenInvalidated, null, 0);
    }

    internal void NotifyFocusChanged(ISkiaAccessibilityNode? focused)
    {
        _manager.NotifyReaderFocused(focused);
        if (focused == null) return;
        if (focused is SkiaControl focusedControl)
            SkiaScroll.EnsureVisible(focusedControl);
        var snap = _manager.Snapshot;
        var idx  = Array.FindIndex(snap, n => ReferenceEquals(n.Source, focused));
        if (idx < 0) return;
        UiaRaiseAutomationEvent(_root.MakeChild(snap[idx], idx), UIA_AutomationFocusChangedEventId);
    }

    public void Dispose()
    {
        _manager.Changed -= OnSnapshotChanged;
        _manager.ReaderRefocusRequested -= OnReaderRefocus;
        _manager.RebuildSkipped -= OnRebuildSkipped;
        _refresh?.Dispose();
        _refresh = null;
    }

    [DllImport("UIAutomationCore.dll", SetLastError = false)]
    private static extern nint UiaReturnRawElementProvider(
        nint hwnd, nint wParam, nint lParam,
        [MarshalAs(UnmanagedType.Interface)] IRawElementProviderSimple el);

    [DllImport("UIAutomationCore.dll", SetLastError = false)]
    private static extern int UiaRaiseStructureChangedEvent(
        [MarshalAs(UnmanagedType.Interface)] IRawElementProviderSimple provider,
        StructureChangeType structureChangeType,
        int[]? runtimeId,
        int runtimeIdLen);

    private const int UIA_AutomationFocusChangedEventId = 20005;

    [DllImport("UIAutomationCore.dll", SetLastError = false)]
    private static extern int UiaRaiseAutomationEvent(
        [MarshalAs(UnmanagedType.Interface)] IRawElementProviderSimple provider,
        int id);
}

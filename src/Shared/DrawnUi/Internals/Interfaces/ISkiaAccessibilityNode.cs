namespace DrawnUi.Draw;

/// <summary>
/// Marks a drawn control as an accessibility node visible to screen readers and assistive technology.
/// Analogous to <see cref="ISkiaGestureListener"/> for the gesture system — implement this interface
/// (or set <c>AccessibilityRole</c> on a <see cref="SkiaControl"/>) and the control registers itself
/// automatically with the <c>SkiaAccessibilityManager</c> on first layout and unregisters on detachment.
/// </summary>
public interface ISkiaAccessibilityNode
{
    /// <summary>Stable per-control id; platform layers use it as the automation / runtime id so AT keeps its place across snapshot rebuilds.</summary>
    int AccessibilityId { get; }

    /// <summary>ARIA/platform role string. Setting this makes <see cref="IsAccessibilityElement"/> true. Use <see cref="DrawnUi.Models.Aria"/> constants.</summary>
    string? AccessibilityRole { get; set; }

    /// <summary>Human-readable label announced by screen readers (e.g. button text, image description).</summary>
    string? AccessibilityLabel { get; set; }

    /// <summary>Additional hint announced after the label (e.g. "Double-tap to activate").</summary>
    string? AccessibilityHint { get; set; }

    /// <summary>
    /// When true the overlay element gets a tab-stop, pointer cursor, and click/keyboard handlers.
    /// Set via <c>.WithAccessibility(..., canInteract: true)</c> or directly.
    /// </summary>
    bool AccessibilityCanInteract { get; set; }

    /// <summary>
    /// Maps to <c>aria-pressed</c>. Use for toggle buttons: <c>true</c> = pressed, <c>false</c> = not pressed, <c>null</c> = not a toggle (attribute omitted).
    /// </summary>
    bool? AccessibilityIsPressed { get; set; }

    /// <summary>
    /// Maps to <c>aria-expanded</c>. Use for a control that opens something (a menu bar title, a dropdown): <c>true</c> =
    /// open, <c>false</c> = closed, <c>null</c> = opens nothing (attribute omitted, the default).
    /// </summary>
    bool? AccessibilityIsExpanded => null;

    /// <summary>
    /// Live region setting. When set, screen readers announce value changes automatically.
    /// Use <see cref="DrawnUi.Models.Aria.LivePolite"/> or <see cref="DrawnUi.Models.Aria.LiveAssertive"/>.
    /// null/empty = off (default).
    /// </summary>
    string? AccessibilityLive { get; set; }

    /// <summary>True when <see cref="AccessibilityRole"/> is non-null. Computed, not stored.</summary>
    bool IsAccessibilityElement { get; }

    /// <summary>
    /// Returns the control's hit rect in raw pixels, used to position the overlay element.
    /// Typically <c>VisualLayer.HitBoxWithTransforms.Pixels</c> with <c>DrawingRect</c> as fallback.
    /// </summary>
    SKRect GetAccessibilityPixelRect();

    /// <summary>
    /// Called by the platform a11y layer (e.g. Blazor overlay click/Enter) to activate the control.
    /// Default implementation synthesises a Tapped gesture directly on this control.
    /// </summary>
    void OnAccessibilityActivated();

    /// <summary>
    /// Called by the platform a11y layer for a key pressed while this node holds keyboard focus
    /// (arrows, Home, End, PageUp, PageDown). Return true when the node used the key, e.g. a slider stepping its value.
    /// Default implementation returns false.
    /// </summary>
    bool OnAccessibilityKey(InputKey key);

    /// <summary>
    /// The value of a range control (slider, progress bar), what screen readers read and adjust; null for other nodes.
    /// The value is never the node's name: that stays <see cref="AccessibilityLabel"/>.
    /// </summary>
    AccessibilityValue? GetAccessibilityValue() => null;

    /// <summary>
    /// A screen reader sets the value (UI Automation RangeValue.SetValue). Snap it to the step; true when used.
    /// </summary>
    bool OnAccessibilitySetValue(double value) => false;

    /// <summary>
    /// The typed text of a text field, what screen readers read as its value (empty while nothing is typed); null for
    /// other controls and for a password, whose text is never given out. Never the node's name: that stays <see cref="AccessibilityLabel"/>.
    /// </summary>
    string? GetAccessibilityText() => null;

    /// <summary>
    /// A screen reader or a dictation tool replaces the typed text (UI Automation Value.SetValue). True when used.
    /// </summary>
    bool OnAccessibilitySetText(string text) => false;

    /// <summary>
    /// Registers or updates this node in the superview's <c>SkiaAccessibilityManager</c>.
    /// Called automatically on first layout; call manually when label/hint/state changes at runtime.
    /// </summary>
    void NotifyAccessibility();

    /// <summary>Called by <c>SkiaAccessibilityManager</c> when this node is removed from the registry.</summary>
    void OnAccessibilityUnregistered();

    /// <summary>
    /// Called by the control when it gains or loses keyboard/tab focus.
    /// Platforms raise the corresponding focus-changed event (UIA AutomationFocusChanged, ARIA focus, etc.).
    /// </summary>
    void NotifyAccessibilityFocused(bool focused);

    /// <summary>
    /// Called by the platform a11y layer when UIA/Tab focus arrives on or leaves this node.
    /// Allows input controls (e.g. SkiaEditor) to auto-activate their native input sink on Tab-in
    /// and release it on Tab-out, matching standard text-field keyboard behavior.
    /// Default implementation is a no-op.
    /// </summary>
    void OnAccessibilityFocused(bool focused);
}

/// <summary>
/// The value of a range control for screen readers: <paramref name="Now"/> between <paramref name="Min"/> and
/// <paramref name="Max"/>; <paramref name="Step"/> is one Increment / Decrement (0 for a read-only progress bar);
/// <paramref name="Text"/>, when set, is spoken instead of the number ("65%", "20 – 80").
/// </summary>
public readonly record struct AccessibilityValue(double Now, double Min, double Max, double Step, string? Text = null, bool Vertical = false);

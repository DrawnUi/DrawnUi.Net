namespace DrawnUi.Models
{
    /// <summary>
    /// ARIA role constants for use with <see cref="DrawnUi.Draw.SkiaControl.AccessibilityRole"/>.
    /// Pass these to <c>.WithAccessibility(Aria.RoleButton, ...)</c> to expose drawn controls
    /// to screen readers and assistive technology.
    /// </summary>
    public static class Aria
    {
        // ── Interactive widgets ────────────────────────────────────────────────

        /// <summary>A clickable element that triggers an action.</summary>
        public static readonly string RoleButton = "button";

        /// <summary>A navigational hyperlink.</summary>
        public static readonly string RoleLink = "link";

        /// <summary>A two-state on/off control.</summary>
        public static readonly string RoleCheckbox = "checkbox";

        /// <summary>A single-select option within a group of radio buttons.</summary>
        public static readonly string RoleRadio = "radio";

        /// <summary>A toggle switch with on/off semantics (use <c>aria-checked</c> for state).</summary>
        public static readonly string RoleSwitch = "switch";

        /// <summary>A draggable range control (e.g. volume, brightness).</summary>
        public static readonly string RoleSlider = "slider";

        /// <summary>A spin-button for incrementing/decrementing a numeric value.</summary>
        public static readonly string RoleSpinButton = "spinbutton";

        /// <summary>A single-line text input.</summary>
        public static readonly string RoleTextBox = "textbox";

        /// <summary>A text input specialised for search queries.</summary>
        public static readonly string RoleSearchBox = "searchbox";

        /// <summary>A combo-box: a text input paired with a pop-up list of options.</summary>
        public static readonly string RoleComboBox = "combobox";

        /// <summary>A scrollable list of selectable options.</summary>
        public static readonly string RoleListBox = "listbox";

        /// <summary>A single option inside a <see cref="RoleListBox"/>.</summary>
        public static readonly string RoleOption = "option";

        /// <summary>A tab in a tab-strip (paired with a <see cref="RoleTabPanel"/>).</summary>
        public static readonly string RoleTab = "tab";

        /// <summary>The content panel associated with a <see cref="RoleTab"/>.</summary>
        public static readonly string RoleTabPanel = "tabpanel";

        /// <summary>Container that holds a set of <see cref="RoleTab"/> elements.</summary>
        public static readonly string RoleTabList = "tablist";

        /// <summary>A menu — a list of choices or commands.</summary>
        public static readonly string RoleMenu = "menu";

        /// <summary>A single item inside a <see cref="RoleMenu"/>.</summary>
        public static readonly string RoleMenuItem = "menuitem";

        /// <summary>A menu item that acts as a checkbox.</summary>
        public static readonly string RoleMenuItemCheckbox = "menuitemcheckbox";

        /// <summary>A menu item that acts as a radio button.</summary>
        public static readonly string RoleMenuItemRadio = "menuitemradio";

        /// <summary>A scrollbar widget.</summary>
        public static readonly string RoleScrollBar = "scrollbar";

        // ── Structure & landmark ───────────────────────────────────────────────

        /// <summary>Static text — use when the element is purely informational.</summary>
        public static readonly string RoleText = "text";

        /// <summary>A heading (announce level via <c>aria-level</c> 1–6).</summary>
        public static readonly string RoleHeading = "heading";

        /// <summary>An image. Provide a meaningful <c>AccessibilityLabel</c>; use empty string for decorative images.</summary>
        public static readonly string RoleImg = "img";

        /// <summary>A list container (pairs with <see cref="RoleListItem"/>).</summary>
        public static readonly string RoleList = "list";

        /// <summary>A single item inside a <see cref="RoleList"/>.</summary>
        public static readonly string RoleListItem = "listitem";

        /// <summary>A horizontal or vertical visual divider.</summary>
        public static readonly string RoleSeparator = "separator";

        /// <summary>A progress indicator (determinate or indeterminate).</summary>
        public static readonly string RoleProgressBar = "progressbar";

        /// <summary>A small contextual tooltip.</summary>
        public static readonly string RoleTooltip = "tooltip";

        /// <summary>A dialog window (modal). Use <see cref="RoleAlertDialog"/> for urgent messages.</summary>
        public static readonly string RoleDialog = "dialog";

        /// <summary>A modal dialog that requires an immediate response (e.g. confirmation, error).</summary>
        public static readonly string RoleAlertDialog = "alertdialog";

        /// <summary>A live region for important but non-urgent status messages.</summary>
        public static readonly string RoleStatus = "status";

        /// <summary>A live region for urgent messages that interrupt the user.</summary>
        public static readonly string RoleAlert = "alert";

        /// <summary>A logical grouping of related controls.</summary>
        public static readonly string RoleGroup = "group";

        /// <summary>A landmark region with a user-visible label (provide <c>aria-label</c>).</summary>
        public static readonly string RoleRegion = "region";

        /// <summary>Primary navigation landmark.</summary>
        public static readonly string RoleNavigation = "navigation";

        /// <summary>Main content landmark — use once per page.</summary>
        public static readonly string RoleMain = "main";

        /// <summary>
        /// Removes all ARIA semantics from an element so assistive technology ignores it.
        /// Equivalent to <c>aria-hidden="true"</c> at the role level.
        /// </summary>
        public static readonly string RolePresentation = "presentation";

        /// <summary>
        /// True for roles a user operates (button, link, checkbox, slider, textbox...). A node with such a role and
        /// <c>AccessibilityCanInteract == false</c> is reported as disabled by platform layers.
        /// </summary>
        public static bool IsInteractiveRole(string? role) => role is "button" or "link" or "checkbox" or "radio" or "switch"
            or "slider" or "spinbutton" or "textbox" or "searchbox" or "combobox" or "listbox" or "option" or "tab"
            or "menuitem" or "menuitemcheckbox" or "menuitemradio" or "scrollbar";

        /// <summary>
        /// Roles whose content is their look, not more nodes (ARIA "children presentational": button, check box, radio,
        /// switch, tab, option, slider, progress bar, image..., and a text field, whose typed text is its value): a screen reader says the control's name once, never the
        /// texts inside it again. A link, a group, a list keep their content.
        /// </summary>
        public static bool ChildrenArePresentational(string? role) => role is "button" or "checkbox" or "radio" or "switch"
            or "tab" or "option" or "slider" or "progressbar" or "meter" or "scrollbar" or "separator" or "img"
            or "menuitemcheckbox" or "menuitemradio" or "textbox" or "searchbox";

        /// <summary>
        /// The ARIA attribute that carries a node's pressed state (<c>AccessibilityIsPressed</c>) for its role: aria-checked
        /// for check boxes, switches and radios, aria-selected for options and tabs, aria-pressed for the rest (a toggle
        /// button). Browsers read a switch's state only from aria-checked: with aria-pressed it reads as off.
        /// </summary>
        public static string PressedStateAttribute(string? role) => role switch
        {
            "checkbox" or "switch" or "radio" or "menuitemcheckbox" or "menuitemradio" => "aria-checked",
            "option" or "tab" => "aria-selected",
            _ => "aria-pressed",
        };

        /// <summary>A grid of items navigated in two dimensions (rows and columns of cells).</summary>
        public static readonly string RoleGrid = "grid";

        /// <summary>A row of commands, usually buttons.</summary>
        public static readonly string RoleToolbar = "toolbar";

        /// <summary>Container of <see cref="RoleRadio"/> elements, one of them checked.</summary>
        public static readonly string RoleRadioGroup = "radiogroup";

        /// <summary>A horizontal menu, container of <see cref="RoleMenuItem"/> elements.</summary>
        public static readonly string RoleMenuBar = "menubar";

        /// <summary>
        /// Roles of containers whose items keyboard navigation walks with the arrow keys, one Tab stop for the whole group:
        /// <see cref="RoleList"/>, <see cref="RoleListBox"/>, <see cref="RoleGrid"/>, <see cref="RoleToolbar"/>,
        /// <see cref="RoleRadioGroup"/>, <see cref="RoleTabList"/>, <see cref="RoleMenu"/>, <see cref="RoleMenuBar"/>.
        /// </summary>
        public static bool IsCompositeRole(string? role) => role is "list" or "listbox" or "grid" or "toolbar"
            or "radiogroup" or "tablist" or "menu" or "menubar";

        // ── Live region settings ───────────────────────────────────────────────

        /// <summary>
        /// Announced when the user is idle. Use for status text, score displays, counters.
        /// Pass to <c>.WithAccessibilityLive(Aria.LivePolite)</c>.
        /// </summary>
        public static readonly string LivePolite = "polite";

        /// <summary>
        /// Announced immediately, interrupting the user. Use for error messages, alerts.
        /// Pass to <c>.WithAccessibilityLive(Aria.LiveAssertive)</c>.
        /// </summary>
        public static readonly string LiveAssertive = "assertive";
    }
}

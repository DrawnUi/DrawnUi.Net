---
description: "Tooltips and context menus for drawn desktop apps: hints on any control under the mouse and popup windows for context menus and dropdowns."
---

# Tooltips and Menus

Desktop apps expect two things from every control under the mouse: a short hint when the mouse rests on it, and a
menu where it is right-clicked. DrawnUI draws both: **tooltips** on any control, and **popup windows** that hold a
context menu, a dropdown or the menus of a menu bar. They work on every head; on Windows (WPF, MAUI Windows, OpenTK)
they open in windows of their own, so they can go past the edge of the app window.

The Hello apps show all of it on their **Tooltips & Menus** screen.

## Tooltips

Give any control a `Tooltip`:

```csharp
new SkiaSvg { SvgString = saveIcon, WidthRequest = 24, HeightRequest = 24 }
    .WithTooltip("Save")
    .OnTapped(me => Save());
```

- It shows after the mouse rests on the control for `ShowDelayMs` (600 ms). Moving straight to the next control with a
  tooltip shows that one at once.
- It is attached to its control: centered 6 pt above it, below it where there is no room. It stays in place while the
  mouse moves over the control.
- It closes when the mouse leaves the control, on a press, the wheel, any key, when content scrolls under the pointer,
  and when the app window loses the focus. After a press it stays closed until the mouse moves to another control.
- Touch never shows tooltips. A tooltip does not make a control take hover (`IsHovered`).

### One text for tooltips and screen readers

Icon buttons already carry their name for screen readers. Turn on `Super.TooltipsFromAccessibility` and a control
without a `Tooltip` shows its `AccessibilityHint`, or, when it shows no text of its own (an icon, an image), its
`AccessibilityLabel`:

```csharp
Super.TooltipsFromAccessibility = true;

new SkiaShape { AccessibilityLabel = "Settings", WidthRequest = 40, HeightRequest = 40 } // shows "Settings"
    .WithChildren(new SkiaSvg { SvgString = gearIcon });
```

A control that shows its own text (a button with a caption, a label) gets no tooltip from its accessibility label.

### Look, timing and position

`TooltipStyle` sets them for the whole app (`Super.TooltipStyle`) or for one canvas (`TooltipStyle` on the canvas,
which wins over the app's). A change applies from the next tooltip shown.

```csharp
Super.TooltipStyle = new TooltipStyle
{
    BackgroundColor = Color.Parse("#262B3B"),
    BorderColor = Color.Parse("#3B4256"),
    TextColor = Colors.White,
    AtCursor = true,   // at the mouse, as the Windows and macOS tooltips
    OffsetY = 4,
};
```

| Property | Default | |
|---|---|---|
| `BackgroundColor` | #2B2D31 | fill of the box |
| `TextColor` | #F2F3F5 | |
| `BorderColor` | white at 14% | 1 pt border, null or transparent for none |
| `ShadowColor` | black at 35% | soft shadow, null or transparent for none |
| `FontFamily`, `FontSize` | default font, 13 | |
| `CornerRadius` | 6 | |
| `Padding` | 12, 8 | |
| `MaxWidth` | 320 | longer text wraps |
| `ShowDelayMs` | 600 | how long the mouse rests before it shows |
| `FollowWindowMs` | 500 | the next tooltip shows at once within this time after one closed |
| `AtCursor` | false | false: attached to the control; true: below and to the right of the pointer where it rested, above it where there is no room |
| `OffsetX`, `OffsetY` | 0, 0 | moves it right / down from where it would go, in points; on the flipped side the vertical offset moves it the other way |
| `CreateTooltip` | null | builds your own content for a text |

### Where tooltips show

| Head | Tooltips | Past the window edge |
|---|---|---|
| WPF | Yes | Yes, in a popup window |
| MAUI Windows | Yes | Yes, in a popup window |
| OpenTK on Windows | Yes | Yes, in a popup window |
| MAUI Mac Catalyst | Yes | Not yet: drawn inside the canvas |
| OpenTK on Linux and macOS | Yes | Not yet: drawn inside the canvas |
| Blazor, WebAssembly | Yes | No: drawn inside the canvas |
| MAUI Android (with a mouse) | Yes | No: drawn inside the canvas |
| MAUI iOS | No | No |

## Popup windows

A popup window shows any content over everything, opening from a point or from a control the way native menus do.
It is the same API as DrawnUI for Rust's `open_popup_window`.

```csharp
PopupId menu = canvas.OpenPopupWindow(content, anchor, options);
canvas.ClosePopupWindow(menu);
canvas.ClosePopupWindows();
canvas.IsPopupWindowOpen(menu);
```

- **Anchor** (`PopupAnchor`): a point in canvas points (where a right click was): the popup's top-left corner is
  there; or a control or a rect (a dropdown's button): the popup opens below it, left edges together. Where there is
  no room it flips to the other side and stays inside. A control anchor follows the control where it is now, through
  scrolling and caches.
- **Where it shows**: on WPF, MAUI Windows and OpenTK on Windows a popup opens in a window of its own, so it can go
  past the edge of the app window and stays inside the screen. On the other heads it is drawn inside the canvas and
  stays inside it.
- **Options** (`PopupWindowOptions`): `Size` (else the size its content measures to), `CloseOnPointerLeave`,
  `Beside` (opens next to the anchor, as a submenu), `OnCanvas` (drawn inside the canvas on every host), `Cpu`,
  `Passive` (shows only, as a tooltip: takes no input).
- **It closes** with a press outside it (that press goes nowhere, as with native menus), Escape, the wheel outside it,
  the app window losing the focus, and from code. On WPF, OpenTK and MAUI Windows, popup windows and the tooltip also
  close when the app window moves or resizes, or its title bar is pressed. `PopupWindowClosed` tells which one closed,
  whatever closed it.
- **Keyboard**: menu lines (`Aria.RoleMenuItem`) draw no keyboard focus ring: their lit look is the marker. A menu line
  that puts the keyboard on another control (sets `FocusedChild`, or a field that focuses itself) leaves it there when
  the menu closes.
- **Input**: over the popup its controls take the mouse; nothing below it sees that input.

### Context menu

Right-click anywhere on a page (`OnContextMenu`, raised by the desktop and browser heads), then open the menu at the
point:

```csharp
page.OnContextMenu((me, e) =>
{
    _menu = me.Superview.OpenPopupWindow(Menu("Cut", "Copy", "Paste"), e.Location);
    return true; // taken: the browser's own menu does not show
});
```

A menu is any content. The Hello apps use a rounded panel of items, each highlighted under the mouse and closing the
menu when picked:

```csharp
SkiaControl Menu(params string[] items) => new SkiaShape
{
    CornerRadius = 8,
    BackgroundColor = Color.Parse("#262B3B"),
    StrokeColor = Color.Parse("#3B4256"),
    StrokeWidth = 1.5,
    WidthRequest = 200,
    Padding = new Thickness(4),
    AccessibilityRole = Aria.RoleMenu,
    Children = new List<SkiaControl>
    {
        new SkiaStack
        {
            Spacing = 0,
            Children = items.Select(text => (SkiaControl)new SkiaShape
            {
                CornerRadius = 6,
                HorizontalOptions = LayoutOptions.Fill,
                Padding = new Thickness(12, 7),
                AccessibilityRole = Aria.RoleMenuItem,
                Children = new List<SkiaControl> { new SkiaLabel(text) { TextColor = Colors.White } },
            }
            .OnHovered((me, on) => me.BackgroundColor = on ? Color.Parse("#343B52") : Colors.Transparent)
            .OnTapped(me => { Pick(text); me.Superview?.ClosePopupWindow(_menu); })).ToList(),
        },
    },
};
```

### Dropdown

Anchor the popup to the button: it opens below it, or above it where there is no room.

```csharp
new SkiaButton("Choose a fruit")
    .OnTapped(me => _menu = me.Superview.OpenPopupWindow(Menu("Apple", "Banana", "Cherry"), me));
```

### Submenu

`Beside` opens a menu to the right of the line it belongs to, tops level, or on its left where the screen ends:

```csharp
new SkiaLabel("Share")
    .OnTapped(me => me.Superview.OpenPopupWindow(
        Menu("Mail", "Copy link"),
        me,
        new PopupWindowOptions { Beside = true }));
```

The first menu stays open and keeps its lines in place. For a gap between the two, give the submenu's content a left and right `Margin`.

### Menu bar

A desktop menu bar is a row of titles (`Aria.RoleMenuBar`), each opening its menu below it with
`OpenPopupWindow(menu, title)`. The Hello apps' menu bar works the way desktop users expect, from the mouse and from
the keyboard alone:

- **Mouse:** a click opens a menu; while one is open, the mouse over another title opens that one.
- **Alt alone** puts the keyboard on the bar: the first title is highlighted, no menu opens. A text field that had the
  keyboard gives it up. Alt with the underlined letter opens that menu directly (Alt+F for File).
- **On the bar:** Left and Right move between all titles and go round at the ends. Down, Enter or Space opens the
  highlighted title's menu on its first usable item.
- **In a menu:** Up, Down, Home and End move through the usable items only, skipping dimmed items and separators, and
  go round at the ends. Right opens a submenu on its first item, or the next menu; Left closes the submenu, or opens the
  previous menu. Enter or Space runs the item or opens its submenu. Escape closes one level (submenu, menu, then the
  bar); Alt also leaves. Leaving gives the keyboard back to where it was.
- **Look:** wherever the keyboard is (a title, the open menu's title, the lit item) shows the menus' selected look in
  the accent color, clearly visible; the mouse hover keeps its lighter look. A resting mouse does not take the
  highlight back while the keyboard drives; a real mouse move does.
- **Shortcuts** show at the right of each item (Ctrl+S, F1) and work with the menus closed too; unusable items are
  dimmed and read as unavailable.
- **Screen readers:** the bar is `Aria.RoleMenuBar`, each menu `Aria.RoleMenu`, each item `Aria.RoleMenuItem` (checkbox
  or radio items for toggles), with their expanded and checked states; the screen-reader focus follows the lit item.

The keys come from `KeyboardManager.KeyDown`, the modifiers from `KeyboardManager.IsAltPressed` /
`IsControlPressed`; the open title goes back to normal when its menu closes for any reason (`PopupWindowClosed`).

> [!TIP]
> Test the menu keys with popup windows on (WPF, MAUI Windows and OpenTK on Windows open them in windows of their own),
> not only with menus drawn inside the canvas: a menu that walks its own items from the keys works in both.

The full code is the `TooltipsMenusPage` of the HelloMaui sample.

---
description: "Page lifecycle in DrawnUI SkiaShell: OnAppearing, OnAppeared, OnDisappearing, OnDisappeared and OnRemoved for pages, popups, modals and toasts, in .NET (IVisibilityAware) and React (useShellLifecycle)."
---

# Page lifecycle

Pages, popups, modals and toasts in `SkiaShell` tell you when they show, hide and leave for good:

| Call | When |
|------|------|
| `OnAppearing` | about to show |
| `OnAppeared` | shown |
| `OnDisappearing` | about to hide |
| `OnDisappeared` | hidden: covered by another page, or tab switched away |
| `OnRemoved` | left its stack for good |

Rule of thumb: start and pause on `OnAppeared` / `OnDisappeared`, release what the view holds outside itself (camera, streams, subscriptions) on `OnRemoved`.

# [.NET](#tab/net)

```csharp
public class PlayerPage : SkiaLayout, IVisibilityAware
{
    public override void OnAppeared()
    {
        if (!Video.IsPlaying)
            Video.Play();
    }

    public override void OnDisappeared() => Video.Pause();

    public void OnRemoved() => Stream.Close();
}
```

A page that is a layout, as here, also gets `OnAppeared` at its first draw, while it may still be sliding in. It can come more than once, so start only what is not running yet.

# [React](#tab/react)

```tsx
function Player() {
  useShellLifecycle({
    OnAppeared: () => video.play(),
    OnDisappeared: () => video.pause(),
    OnRemoved: () => stream.close(),
  });
  // ...
}
```

Engine controls (`drawnui-react/core`) implement the same methods.

---

## OnRemoved

- Comes once, when the view leaves its stack for good: a popped page (also `PopToRoot` / `PopTabToRoot`), a closed popup, modal (also dragged down) or toast.
- Comes after the exit animation and `OnDisappearing`, before the view is disposed. A popped page you keep alive gets it too.
- Never for a page that is only covered, nor on a tab switch: those get `OnDisappeared`.
- A handler that throws is logged, and navigation goes on.

## Tabs

Quick tab changes always end on the tab you picked last.

## Versions

DrawnUI for .NET 1.11.0.9 and 1.10.9.16, DrawnUi.React 1.7.0 (lifecycle since 1.6.0).

See also [Shell](controls/shell.md).

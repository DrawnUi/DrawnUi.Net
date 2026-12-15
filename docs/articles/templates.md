---
description: "Start a DrawnUI app from a ready template for MAUI, Blazor, WebAssembly, OpenTK, WPF or React: copy one folder, rename it, run it."
---

# Start from a template

Every DrawnUI host has a starter app in the repo under [`tpls/`](https://github.com/DrawnUi/DrawnUi.Net/tree/main/tpls). Each one is a small app that runs as it is: fonts registered, startup done, one screen to replace with your own UI.

| Template | Host | Package | Your UI goes in |
|---|---|---|---|
| [`tpls/MAUI/EmptyCode`](https://github.com/DrawnUi/DrawnUi.Net/tree/main/tpls/MAUI/EmptyCode) | .NET MAUI: Android, iOS, Mac Catalyst, Windows | `DrawnUi.Maui` | `MainPage.cs` |
| [`tpls/Blazor/EmptyCode`](https://github.com/DrawnUi/DrawnUi.Net/tree/main/tpls/Blazor/EmptyCode) | Blazor WebAssembly | `DrawnUi.Blazor.Wasm` | `MainPage.razor.cs` |
| [`tpls/Wasm/EmptyCode`](https://github.com/DrawnUi/DrawnUi.Net/tree/main/tpls/Wasm/EmptyCode) | Pure WebAssembly, no Blazor | `DrawnUi.Web` | `MainPage.cs` |
| [`tpls/OpenTK/EmptyCode`](https://github.com/DrawnUi/DrawnUi.Net/tree/main/tpls/OpenTK/EmptyCode) | OpenTK desktop window: Windows, Linux | `DrawnUi.OpenTk` | `MainWindow.cs` |
| [`tpls/WPF/EmptyCode`](https://github.com/DrawnUi/DrawnUi.Net/tree/main/tpls/WPF/EmptyCode) | WPF window | `DrawnUi.Wpf` | `MainWindow.cs` |
| [`tpls/React/EmptyCode`](https://github.com/DrawnUi/DrawnUi.Net/tree/main/tpls/React/EmptyCode) | Vite + React in the browser | `drawnui-react` (npm) | `src/MainPage.tsx` |

The .NET templates target .NET 11 and pin the current DrawnUI release (`1.11.0.6` at the time of writing) in their `.csproj`. Raise that version when a new release comes out. The React template takes the latest `drawnui-react` from npm.

## Copy one

Take the template folder alone, for example with `degit`:

```bash
npx degit DrawnUi/DrawnUi.Net/tpls/Wasm/EmptyCode MyApp
```

Or clone the repo and copy the folder. Then give it your name:

1. Rename `EmptyCode.csproj` to `MyApp.csproj`.
2. Replace the namespace `EmptyCode` with `MyApp` in the `.cs` / `.razor` files (one find and replace).
3. MAUI only: set `ApplicationTitle` and `ApplicationId` in the `.csproj`.

Run it:

```bash
dotnet run          # .NET templates
npm install && npm run dev   # React
```

## What is already wired

- **Fonts.** OpenSans Regular and Semibold registered as `FontText` and `FontTextTitle`, the same names DrawnUI Fiddle uses, so code exported from the Fiddle finds its fonts. Labels and button captions draw in `FontText` by default. The React template also adds symbol and emoji fonts, since a browser canvas has no system fonts to fall back on.
- **Startup.** `UseDrawnUi()` with its settings in `MauiProgram.cs` / `Program.cs` / `App.xaml.cs` / `src/main.tsx`, and one canvas showing your page.
- **Assets.** `drawnui.svg` and `dotnetbotcar.png`, addressed by bare file name (`Source = "drawnui.svg"`), as in the Fiddle.
- **Desktop window.** MAUI on Windows / Mac, OpenTK and WPF open a phone-sized window (375 x 750), so the layout matches mobile. Change or remove those numbers for a normal window. OpenTK and WPF come with an app icon, MAUI with its icon and splash screen.
- **Keyboard.** MAUI listens to hardware keys on desktop (`UseDesktopKeyboard`).
- **Web: new versions and saved settings.** The Blazor and WebAssembly templates reload once when a new deploy arrives, check for newer versions every 30 minutes with a "New version available" bar, and keep settings across reloads. See [New versions and saved settings](web/getting-started.md#new-versions-and-saved-settings).
- **Publishing.** The OpenTK template publishes one trimmed executable per platform; see its `README.md`.

## Related

- [Platforms and Packages](platforms.md)
- [Your First DrawnUI App](first-app.md)
- [Fluent Extensions](fluent-extensions.md)

---
description: "DrawnUI agent skills teach Claude Code, Codex, Cursor and other AI coding agents how DrawnUI really works, so they write correct apps from the start."
---

# AI Skills

DrawnUI ships agent skills — focused instruction files that teach an AI coding agent how this framework actually works, so it stops guessing at APIs and layout rules.

They live in the [DrawnUI Skills](https://github.com/DrawnUi/DrawnUi.Skills) repository, for Rust, .NET and React, and are published here too.

## Quick start

1. You need an AI coding agent (Claude Code, Codex, Cursor) and Node.js.
2. Add the skills:

   ```
   npx skills add DrawnUi/DrawnUi.Skills
   ```

3. In an empty folder, ask your agent:

   ```
   build me a habit tracker for desktop, phone and web
   ```

It checks your machine, builds the app in Rust (or C# or React, if you ask for it) and runs it on desktop, in the browser and on your phone.

## Install by asking your agent

Paste this into your agent (Claude Code, Cursor, Copilot — anything that can fetch URLs and write files):

```
Fetch https://drawnui.net/llms.txt and install the DrawnUI skills
```

The agent downloads every skill (including multi-file bundles) into its own skills folder. Done.

## Installing manually

Save each skill as `SKILL.md` inside a folder named after the skill:

```
~/.claude/skills/
    drawnui/
        SKILL.md
    drawnui-fluent/
        SKILL.md
```

Claude Code loads them from `~/.claude/skills/`; other agents use their own skills folder — the files are plain markdown with YAML frontmatter and are not tied to any specific agent.

Some skills are multi-file bundles. If a `SKILL.md` links to `references/*.md`, download those into the same folder keeping the relative paths, otherwise the links break.

Agents that understand [llms.txt](https://drawnui.net/llms.txt) can discover and fetch all of this on their own — point yours at `https://drawnui.net/llms.txt`.

## Available skills

| Skill | Load it for |
|---|---|
| [drawnui](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui/SKILL.md) | Always, for any DrawnUI work: controls, layouts, caching, gestures, virtualization |
| [drawnui-fluent](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-fluent/SKILL.md) | Writing C# code-behind / fluent composition, porting XAML to C# |
| [drawnui-game](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-game/SKILL.md) | Games on `DrawnUi.Gaming.DrawnGame`: game loop, sprites, pooling, collision, WASM startup |
| [drawnui-blazor](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-blazor/SKILL.md) | Blazor WASM heads: startup, rendering modes, single-threaded divergences, font subsetting, GitHub Pages |
| [drawnui-web-app](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-web-app/SKILL.md) | Pure-WebAssembly `DrawnUi.Web` apps (no Blazor), shared-source projects, WASM bug hunting |
| [drawnui-web-tweaks](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-web-tweaks/SKILL.md) | Web apps that work on iPhone Safari, Android Chrome and in-app browsers from the first version, for .NET, React and Rust |
| [drawnui-opentk](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-opentk/SKILL.md) | OpenTK desktop apps: `DrawnUiWindow`, `CanvasHost` GL overlays, window chrome, Linux fixes |
| [drawnui-net-harness](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-net-harness/SKILL.md) | Headless testing and repros — render frames and simulate gestures with no device or GPU |
| [drawnui-pdf](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-pdf/SKILL.md) | Rendering a layout to PDF or image: report templates, real paper pages split between table rows, async images, preview window, headless export |
| [drawnui-shaders](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-shaders/SKILL.md) | Writing SkSL shaders for `VisualEffects` and porting GLSL / Shadertoy / CodePen shaders: uniforms, sampling, same look on preview and photo, glass, transitions, performance |
| [drawnui-3d](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-3d/SKILL.md) | Real 3D inside DrawnUI screens with the [3D add-on](add3d.md): `SkiaModel3D` viewers, `SkiaScene3D` layers, glTF models, animations, materials, looks, in .NET, React and Rust |
| [drawnui-skmesh](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-skmesh/SKILL.md) | SkiaSharp `SKMesh` custom mesh drawing with SkSL. Bundle: also fetch [references/api-overview.md](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-skmesh/references/api-overview.md) and [references/examples.md](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-skmesh/references/examples.md) |
| [drawnui-react](https://raw.githubusercontent.com/DrawnUi/DrawnUi.React/master/skills/drawnui-react/SKILL.md) | [DrawnUI for React](react/index.md) (npm `drawnui-react`): install, startup, composition rules. From the [DrawnUi.React repository](https://github.com/DrawnUi/DrawnUi.React/tree/master/skills/drawnui-react) |
| [drawnui-rust](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Rust/main/skills/drawnui-rust/SKILL.md) | [DrawnUI for Rust](rust/index.md) (crate `drawnui`): adding the crate, the browser build, the web page, Android, Linux. From the [DrawnUi.Rust repository](https://github.com/DrawnUi/DrawnUi.Rust/tree/main/skills/drawnui-rust) |
| [drawnui-port-net-to-rust](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Rust/main/skills/drawnui-port-net-to-rust/SKILL.md) | Porting a DrawnUI .NET app, page or custom control to [DrawnUI for Rust](rust/index.md): the workflow, the C# to Rust mapping (composition, bindings, handlers, animations, lists, custom controls), a worked example. From the [DrawnUi.Rust repository](https://github.com/DrawnUi/DrawnUi.Rust/tree/main/skills/drawnui-port-net-to-rust) |
| [drawnui-fiddle](https://drawfiddle.com/skills/drawnui-fiddle/SKILL.md) | Driving the in-browser [Fiddle](https://drawfiddle.com) programmatically via its `window.fiddle` API |

Load `drawnui` for everything, then add whichever ones match the target head and the kind of code you are writing.

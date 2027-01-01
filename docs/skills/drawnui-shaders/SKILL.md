---
name: drawnui-shaders
description: Writing SkSL shaders for DrawnUI and porting GLSL / Shadertoy / CodePen shaders to it — SkiaShaderEffect in VisualEffects (inline ShaderCode or a ShaderSource file), the standard uniforms (declare the ones a shader uses, with their types), custom uniforms, sampling the control's picture, compile errors, time-driven shaders, resolution-independent patterns (preview vs full photo), film grain that keeps a picture alive (and the hash trap behind it), warming shaders up before their first use (the GPU compile spike, worst on the web), backdrop / glass effects, shader slide transitions, and the performance rules. Load before writing, porting or debugging any shader used in a DrawnUI app.
triggers:
  - sksl
  - shader
  - SkiaShaderEffect
  - shadertoy
  - glsl
version: 1.0.0
tags: [drawnui, skiasharp, shader, sksl, glsl]
---
<!-- Copy of skills/drawnui-shaders in https://github.com/DrawnUi/DrawnUi.Skills: edit it there, this file is overwritten. -->


# DrawnUI shaders (SkSL)

Works with: DrawnUI for .NET 1.11.0.16 (.NET 11) and 1.10.9.20 (.NET 9 and 10).

DrawnUI draws with SkiaSharp, so shaders are **SkSL runtime effects**. Load the `drawnui` skill as well for controls and caching, and `drawnui-fluent` for C# composition. Custom meshes with SkSL vertex programs: `drawnui-skmesh`.

## 1. A shader on a control

A shader runs as a post-renderer in a control's `VisualEffects`: it receives the control's own picture as `iImage1` and draws the result in its place.

```csharp
const string Desaturate = """
uniform float4 iMouse;
uniform float  iTime;
uniform float2 iResolution;
uniform float2 iImageResolution;
uniform shader iImage1;
uniform float2 iOffset;
uniform float  uAmount;

half4 main(float2 fragCoord) {
    float2 inputCoord = (fragCoord - iOffset) * iImageResolution / iResolution;
    half4 c = iImage1.eval(inputCoord);
    half grey = dot(c.rgb, half3(0.299, 0.587, 0.114));
    c.rgb = mix(c.rgb, half3(grey), half(uAmount));
    return c;
}
""";

new SkiaImage
{
    Source = "photo.jpg",
    UseCache = SkiaCacheType.Image,          // the cache IS the effect's input picture, see section 7
    VisualEffects =
    {
        new SkiaShaderEffect { ShaderCode = Desaturate }
            .SetUniform("uAmount", 0.7f)
            .OnShaderError((me, error) => Console.WriteLine($"[SkSL] {error}"))
    }
}
```

- **Inline code**: `ShaderCode`, written as a raw string literal (`"""`) in its own `const`, never a verbatim `@"..."` string: no `""` escaping, and the closing `"""` strips the C# indentation so compiler error columns match.
- **A file**: `ShaderSource = @"Shaders\myeffect.sksl"`. MAUI loads it from `Resources/Raw`, OpenTK / WPF from the exe folder (`CopyToOutputDirectory`), web heads from the site, asynchronously (the effect draws nothing until the file arrives). In the browser the synchronous `SkiaShader.FromResource` / `SkSl.LoadFromResources` throw for a file not loaded yet: `await SkSl.PrecompileAsync(...)` first.
- `UseBackground` defaults to `Always` (input read every frame). `Once` freezes the first picture; reset `AquiredBackground` to take a new one. `Never` (no input texture, generative shaders) still gets `iOffset` at the control's corner on DrawnUi after 1.10.8.25, so a shader placing itself by `iOffset` draws inside its control (1.10.8.25 and earlier pass 0 there).

## 2. Uniforms

- **Declare the standard uniforms you use, with these types**: `iMouse` (float4), `iTime` (float), `iResolution` (float2), `iImageResolution` (float2), `iImage1` (shader), `iOffset` (float2). The engine feeds the ones the shader declares (looked up once per compile), the same as DrawnUI for Rust and React; a declared one with another type throws ("Unable to write ..."). A generative shader may leave out `iImage1`: then no texture is bound. On DrawnUi 1.10.8.25 and earlier, declare all of them, even unused ones: those versions write every one each frame, and an undeclared one stops the effect from drawing.
  - `iResolution`: the destination size in pixels. `iImageResolution`: the input picture size in pixels. `iOffset`: where the destination starts on the canvas. `iTime`: seconds.
- **Custom uniforms**: `.SetUniform("uName", value)` with float / float2 / float3 / float4 overloads, or a `float[]` for an array uniform (a one-element array is written as a scalar: SkiaSharp rejects `float[1]` for a `float`). It is chainable, can be called again at runtime (a slider) and redraws by itself. A custom uniform the shader does not declare is only logged: a typo silently does nothing. The reverse is a trap too: a uniform the shader declares but nothing writes is not 0, it holds whatever memory it got (measured 2026-10-25: the same test drew red or garbage from run to run), so write every declared uniform.
- **Uniform changes and animation ticks keep the parent's cache** (since 1.10.7.14), so a big cached layer under an animated effect is not re-rendered every frame. Ticks, `SetUniform` and `UpdateUniforms()` only redraw the effect over the same cache; call `UpdateUniforms()` after changing a value your own `CreateUniforms` reads, `Update()` is for shader changes and always rebuilds. Set `ShouldInvalidateParentCache = true` only when the parent's content refreshes through the effect's redraws (a custom Paint reading live data without calling `Update()`): every change then rebuilds the cache, the pre-1.10.7.14 behavior.
- **What the effect gets and replaces, per cache type of its control** (headless-measured, ShaderEffectContentByCacheTests): CACHED (Image, GPU, Operations, OperationsFull) = the shader replaces the control (a transparent result hides it) and `iImage1` is the control's own content; UNCACHED (None) = the control paints, the shader draws over it, `iImage1` is the canvas there (the control plus what is behind it). So cache the control to transform it (dissolve, tint, wipe), leave it uncached for glass / ripple over what is behind. For Operations / OperationsFull (the default of SkiaShape, SkiaLabel, SkiaSvg) the picture is drawn into an image once per cache (since 1.10.7.14).
- **Compile errors**: subscribe `.OnShaderError(...)`; without it a failed compile shows only as a blank effect.
- **Time-driven shaders** repaint only when something asks for frames: keep the canvas drawing with `.UpdateNonStop()` or a looping `SkiaValueAnimator` that calls `effect.Update()`.

## 3. Sampling the picture

`iImage1.eval(coord)` takes **pixel coordinates of the input picture**, not 0..1 UVs. Always map the output pixel first:

```glsl
float2 inputCoord = (fragCoord - iOffset) * iImageResolution / iResolution; // input pixels
half4 c = iImage1.eval(inputCoord);
```

This is correct in both render paths: as a `SkiaShaderEffect` (picture size = destination size) and when drawing an image directly with `SkiaShader.DrawImage` / `DrawRect(canvas, image, dst)` (picture size = image size).

- A neighbour pixel is `inputCoord + float2(1.0, 0.0) * scale` (see section 5). `1.0 / iImageResolution` is a UV step: added to a pixel coordinate it moves ~0.001 px, so the kernel silently samples the centre pixel and the effect does nothing.
- Sampling is linear by default; `p + 0.5` puts a tap between four texels, a free 2x2 average.
- Guard every division whose divisor can reach 0, such as a color dodge on pure white: `a / max(1.0 - b, 0.001)`. `0.0 / 0.0` can give NaN, NaN passes through `mix` and `step`, and on some phone GPUs it shows as black patches. Check each look on a pure white and a pure black picture.

## 4. Porting GLSL / Shadertoy / CodePen shaders

SkSL runtime effects follow GLSL ES 2.0 strictly. Most web shaders port in minutes; these are the differences (each checked against the SkiaSharp 4.148 compiler).

| GLSL / Shadertoy | DrawnUI SkSL |
|---|---|
| `void mainImage(out vec4 fragColor, in vec2 fragCoord)` or `void main()` + `gl_FragColor` | `half4 main(float2 fragCoord) { ... return color; }`. A Shadertoy `mainImage` can stay as it is and be called from `main` |
| `gl_FragCoord` | the `main` parameter (`gl_FragCoord` is a reserved name) |
| `iResolution` (vec3) | `iResolution` (float2), destination pixels |
| `iTime`, `iMouse` | same names |
| `iChannel0` + `texture(iChannel0, uv)` | `iImage1.eval(uv * iImageResolution)`: pixels, not UV (section 3) |
| `texelFetch`, `textureLod`, `dFdx` / `fwidth` | not available: compute the step yourself (one output pixel = `iImageResolution / iResolution` input pixels) |
| `varying vec2 vUv` (three.js / CodePen) | no varyings: `float2 uv = fragCoord / iResolution` |
| `precision mediump float;`, `#define`, `#ifdef` | remove; `#define K 2.0` becomes `const float K = 2.0;` |

- **Y axis**: `fragCoord` starts at the TOP-left, in GLSL at the bottom-left. A shader that comes out upside down needs `uv.y = 1.0 - uv.y` (or `fragCoord.y = iResolution.y - fragCoord.y`) at the top of `main`.
- **Types**: `vec2/3/4` and `mat2/3/4` compile as aliases of `float2/3/4` and `float2x2`...; no renaming needed. Return the color as `half4`. Not allowed: `uint`, bit operators (`&`, `|`, `<<`), integer `%`. Use `mod(x, n)` on floats and a float hash instead of an integer one, e.g. `fract(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453)`.
- **Loops**, the usual compile error:
  - no `while` and no `do-while`: rewrite as `for`;
  - the index must be compared with a CONSTANT: `i < 8` works, `i < count` with a uniform fails. Loop to a constant maximum and `break` at the real count;
  - the index must not change inside the body.
- **Arrays**: an index must be a constant or the loop index (`a[int(x)]` fails). Array constructors (`float[3](1, 2, 3)`) fail: assign the elements one by one, or use a `float3` / `float4`. Uniform arrays (`uniform float4 colors[4];`) work.
- **Reserved names**: `out`, `input`, `gl_FragCoord`, `precision` cannot name a variable (`out` becomes `outColor`). No recursion.
- **Give the shader an input**: DrawnUI's standard uniforms (section 2) must be declared even when the ported shader only generates a pattern.
- **Respect the license** of what you port: a public CodePen is MIT by default, Shadertoy defaults to CC BY-NC-SA (no commercial use) unless the author says otherwise. Keep the author credit.

## 5. Same look at every size (preview, photo, video)

The same shader often renders a ~720-1080 px preview, a thumbnail and a 12 MP photo. Anything sized in OUTPUT pixels gets N times finer on the big picture and averages away or aliases when it is shown fit-to-screen. Build patterns and distances in picture-relative units:

```glsl
float2 inputCoord = (fragCoord - iOffset) * iImageResolution / iResolution;
float scale = min(iImageResolution.x, iImageResolution.y) / 720.0; // input pixels per reference pixel
float2 p = inputCoord / scale;                                     // pattern space, same density at any size
```

- **Cells** (dither, halftone, pixelation): look up by `floor(p)`, never by `fragCoord`.
- **Grain**: a hash like `fract(sin(dot(c, k)) * 43758.5453)` is chaotic at sub-unit steps, so scaling its input does NOT enlarge the grain. Put it on a lattice: hard grain `hash(floor(p))`, soft grain a value noise of `p`:

```glsl
float hash21(float2 p) { return fract(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
float valueNoise(float2 p) {
    float2 i = floor(p);
    float2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(i), hash21(i + float2(1, 0)), f.x),
               mix(hash21(i + float2(0, 1)), hash21(i + float2(1, 1)), f.x), f.y);
}
```

- **Stripes / scanlines**: frequency from `p` or from a UV, never from raw pixels.
- **Pixel distances** (blur radius, kernel taps, neighbours, chromatic offsets): multiply by `scale`. Kernel WEIGHTS stay computed from the unscaled tap index.
- **Anti-aliasing is the exception**: shapes are picture-relative, but an edge's blend width must stay about one OUTPUT pixel: `aa = 0.75 * max(iImageResolution.x / iResolution.x, iImageResolution.y / iResolution.y)` in input pixels, then `smoothstep(-aa, aa, distance)`. Scaling the AA with the picture blurs edges on the photo.
- **Reference**: pick one (720 above) per app; `min(...)` keeps the look when preview and photo differ in orientation. Below the reference (thumbnails) cells become sub-pixel.
- **Grain on the output grid**: put grain on `inputCoord`, not on distorted sampling coordinates, or it drifts off the pixel grid and averages away on the photo.

## 6. Film grain: a living picture for games and apps

A faint random speckle added to the final picture, new every frame, like film grain. Barely visible on its own, it takes away the flat "computer" look, hides banding in gradients and makes a still picture feel alive. Put it at the end of a full-screen post shader (games) or of a look (photo and camera apps), after the color is computed:

```glsl
uniform float iTime;   // seconds since the scene started (DrawnUI's iTime counts from the first shader frame)

float hash(float2 p) {
    float3 q = fract(float3(p.x, p.y, p.x) * float3(0.1031, 0.1030, 0.0973));
    q += dot(q, float3(q.y, q.x, q.z) + 33.33);
    return fract((q.x + q.y) * q.z);
}

// ... col = the finished color ...
float g = hash(floor(fragCoord) + floor(fract(iTime * 7.0) * 64.0) * float2(37.0, 17.0));
col += half3((g - 0.5) * 0.035);
```

- **Strength**: 0.035 is subtle; 0.02 to 0.06 is the useful range. Above that it reads as noise, not film.
- **New every frame**: the `floor(fract(iTime * 7.0) * 64.0)` offset picks one of 64 grain patterns, switching about 7 times a second. For a still result (a saved photo), pass a fixed time.
- **Size**: one grain per output pixel, which is what film grain on a screen should look like. For grain that has to scale with a photo instead, see section 5.

**Keep every hash input small: no `sin`-based hash on big numbers.** The common one-liner `fract(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453)` works only while the `sin` argument stays small. Pixel coordinates on a 3x phone already put it near 200,000, and a clock added to it grows all the time. The GPU's float32 and its fast `sin` then lose the fraction: the grain turns into frozen diagonal stripes after about an hour, and disappears after hours. Use the `sin`-free hash above, on the whole pixel coordinate plus a small per-frame offset, and feed shaders a time that stays small: seconds since the scene or run began, never since the app or device started.

**Animated cell patterns (stars, glitter, drops): count cycles from the cell's whole numbers, not from a hash.** A pixel looks at the cells around it, so one cell is computed from several places in the loop, and the GPU may round a hash differently in each. For a position that is invisible; inside `floor(...)` or multiplied by a large time it picks another cycle, and the shape is cut along the cell line. Use `float n = floor(mod(c.x * 7.0 + c.y * 13.0 + 0.5, 37.0));` and build the cycle count and phase from `n`. For a clock that wraps at T seconds, give every cell a whole number of cycles in T, and the restart does not show. Check: render the same shader with a 2x2 and a 3x3 neighbourhood; the two pictures must be identical.

## 7. Performance

- **A shader effect re-runs every frame the canvas draws**: a control with `VisualEffects` skips its cached blit, builds the uniforms and draws the shader each frame, then flushes the canvas. The cost scales with the NUMBER of shader-carrying controls on screen more than with the shader's length: a strip of ~8 live shader thumbnails over a camera preview took a high-end Windows GPU from 60 to 36 fps.
- **Keep an image cache on the shaded control.** With an `Image` / `GPU` cache the effect reads that cache as its input; without one (or with `Operations`, which stores no image) it snapshots the canvas every frame (`Canvas.Flush()` + snapshot). Removing the cache makes the control much more expensive.
- **An effect drawn while an `Image` cache is made runs on the CPU** (raster surface, drawing thread): a heavy shader costs tens of ms per tile, a stutter in a scrolling list. Give such controls a GPU cache, or bake the result off the UI thread.
- **Content that changes far slower than the frame rate gets no live effect**: render the shaded result once per change into an `SKImage` and show it in a plain cached `SkiaImage`.
- **Timing on a phone: finish every draw.** Phone GPUs drop a draw that the next one covers completely, so a loop of full-size draws measures only the last one. Call `context.Flush(true, true)` after each draw, and alternate the versions you compare within one run.
- **A wide or many-tap blur goes into a small copy**: draw the picture at a quarter of its size with linear sampling, blur there, then mix the result in at full size in one cheap pass that keeps the original where the two differ a lot (edges). On a mid-range Android phone (1080x1920) this took a skin-smoothing effect from about 9 ms to 3.5 ms. Masks that vary slowly belong in the small copy too, in its alpha.
- **Count texture reads**: `iImage1.eval` is the main cost of most picture effects. When comparing two versions on a desktop, render both alternately several times; a single run is noisy, and desktop CPU timings never stand in for the cost on a phone GPU: measure on the device.
- **Speed up the math around the reads too.** Measured on a Mali phone GPU at 1080x1920, with the picture kept the same or within rounding:
  - A look with 26 reads went from 37 to 29 ms with two changes together. The taps are written in rings with one constant weight per ring, because weights that depend only on the distance to the center are known beforehand and need no `exp(...)` per tap. The RGB / HSL conversions have no branches (`mix` + `step`). Make both changes: the rings alone, with the branching conversion, were slower.
  - Repeated shapes (stars, bulbs, drops) in one loop with an early `continue`, the cheapest test that rejects the most first, instead of several calls of one big function: 24.4 to 21.6 ms for a field of stars.
  - Time every variant on the device, in one run and in turns: some rewrites that look cheaper on paper are slower there.
- **Leave early where the effect draws nothing.** Lights, spots and overlays often cover a small part of the frame: test the distance (or the row) first and return the color unchanged beyond the reach of the falloff. Measured on a mid-range Android phone at 1080x1440: a string of lights along the top went from 18.3 to 4.9 ms, ten scattered spots from 14.4 to 6.3 ms, with the same picture. Put the limit where the falloff is below 1/1000, so no edge shows.
- **Write fixed kernels out.** A loop that computes its sample offsets costs time in every pixel: precompute the offsets as constants and list the reads (13 reads: 11.8 to 10.3 ms, same picture).
- **Compare speed on a phone with old and new alternating in one run**, and log its temperature and CPU clock limit (`dumpsys thermalservice`, `scaling_max_freq`): a warm phone lowers its clocks within a minute, and a later run then looks slower whatever the shader does.

## 8. Warm up shaders before their first use

`SkSl.PrecompileAsync(files)` loads the `.sksl` files and builds each `SKRuntimeEffect` on the CPU. The GPU program for a shader is still built the first time that shader actually draws. In the browser (WebGL; ANGLE on Windows) that first draw is a visible spike: the first time an effect appears in play, the game or app stutters. Native GPU backends (Metal, Vulkan, desktop GL) pay less, but they compile on first draw as well.

The fix is a warm-up DRAW, not another precompile:

- **Draw every effect once, set up exactly as the app uses it**: the same effect class, the same host control and cache type (for example a GPU-cached layer whose cache is the effect's input), the same `BlendMode`, the same `UseBackground` and input texture source. A different setup can need a different GPU program, which then still compiles at first real use.
- **Hide it under something opaque.** DrawnUI does not cull content that something else covers, so controls under an opaque overlay still draw and nobody sees them.
- **Let it draw for the effect's duration** (call `Play()` on animated effects), then remove and dispose the warm-up controls.
- **Do it in the UI tree.** GPU work happens only while the canvas draws, so a background `Task` cannot warm anything up.
- **Await `SkSl.PrecompileAsync` first**: in the browser an effect with `ShaderSource` draws nothing until its file has arrived.

When:

- **Web**: right after the startup resources load, under the loading screen. The compile time is hidden there, at the cost of a slightly longer loading screen.
- **Native (iOS, Android, desktop)**: when the first screen appears, or under the splash. It costs a few heavy frames while that screen is still, where nobody notices.

```csharp
await SkSl.PrecompileAsync("Shaders/preview.sksl", "Shaders/clear.sksl");

// the app's own effect classes, with the settings it uses in play
var preview = new PreviewEffect { ShaderSource = "Shaders/preview.sksl", BlendMode = SKBlendMode.SrcOver };
var clear = new ClearEffect { ShaderSource = "Shaders/clear.sksl", DurationMs = 400 };

SkiaLayout warmup;
screen.AddSubView(new SkiaLayout
{
    Type = LayoutType.Absolute,
    ZIndex = loadingOverlay.ZIndex - 1,          // drawn every frame, hidden by the opaque overlay
    Children =
    {
        // one host per effect, cached and sized like the real one
        new SkiaLayout { UseCache = SkiaCacheType.GPU, WidthRequest = 100, HeightRequest = 100, VisualEffects = { preview } },
        new SkiaLayout { UseCache = SkiaCacheType.GPU, Left = 100, WidthRequest = 100, HeightRequest = 100, VisualEffects = { clear } },
    }
}.Assign(out warmup));

clear.Play();
await Task.Delay((int)clear.DurationMs + 300);   // the longest effect, plus a few frames
screen.RemoveSubView(warmup);
warmup.Dispose();
```

## 9. Backdrop and glass

- `SkiaBackdrop` + a `SkiaShaderEffect` in its `VisualEffects` shades whatever is drawn BEHIND it (it snapshots the canvas surface; on OpenTK that includes raw GL content). Set `SkiaBackdrop.Blur = 0` when the shader does its own blur.
- Liquid glass panel: the backdrop as the first child inside the `SkiaShape`; no Image / GPU cache on that shape unless what shows through the glass is inside it (the snapshot would hold only that cache). Its default picture cache (`Operations`) keeps the backdrop's copy until the cache is recorded again: decide by what shows through the glass. Something moves behind it after the cache is recorded (an animated equalizer, a scrolling list, a panel moving over content, a picture still loading) = set `UseCache = None` on that shape and on every other picture-cached ancestor, so the glass copies and shades on every frame. Only a still, already-loaded background behind it = keep the cache: same look, no per-frame cost. The library always leaves your caches as you set them. Shader uniforms are in pixels: a corner radius in points goes in multiplied by `RenderingScale`.
- A backdrop copies the screen area it really covers, also inside a scaled, moved, turned or 3D-turned parent (a zooming popup): the layout rect is mapped through the canvas matrix, copied and drawn back 1:1, clipped to the backdrop's own shape, so `Blur` stays the same on screen while the parent scales. A picture-cached ancestor (Operations / OperationsFull, the default of SkiaShape, so a frosted SkiaShape panel) freezes the backdrop: the picture records its copy of the screen once and replays it on every frame, so a zooming panel would keep the glass of its first frame. Set `UseCache = None` on such ancestors yourself whenever what is behind or the panel itself moves after the cache is recorded; a one-time log names a backdrop recorded into a picture. Inside an Image / GPU cached ancestor it copies that cache's own surface, not the screen behind: right when what shows through the glass is inside the same cache (the hello apps' Shell card does this on purpose), wrong when it should show content outside it (then keep such ancestors uncached).
- Inside a `SkiaShell` modal a backdrop snapshots the screen UNDER the modal, not the modal's own picture: when the picture behind the glass is your own content, put the effect on the cached layer that draws it (`UseBackground = Always` reads its own cache) and pass the panel rect as a uniform.

## 10. Shader slide transitions

`SkiaShaderCarousel` (`DrawnUi.Controls`) blends the from / to slides with a gl-transitions style shader (`vec4 transition(vec2 uv)` using `getFromColor(uv)` / `getToColor(uv)`, uniforms `progress` and `ratio`): `TransitionShader` (file), `TransitionShaderCode` (inline) or a custom `TransitionTemplate`. The transition text also carries its own `main`, in every engine (.NET, React, Rust): `half4 main(float2 coord) { float2 uv = (coord - iOffset) / iResolution; return transition(float2(uv.x, 1.0 - uv.y)); }`; shaders from the gl-transitions collection come without it, so add it when porting one. Cell templates must use `UseCache = Image` (the effect samples the cells' caches). A swipe during a transition finishes it in `InterruptedTransitionMs` (default 50), then plays the next.

## 11. Checking a shader without a device

A single-file console compiles and renders a shader with SkiaSharp in seconds:

```csharp
#:package SkiaSharp@4.159.0
using SkiaSharp;
var effect = SKRuntimeEffect.CreateShader(File.ReadAllText(args[0]), out var error)
             ?? throw new Exception(error);   // the error names the line
```

Set the standard uniforms (`SKRuntimeEffectUniforms`), pass a picture as `iImage1` (`SKRuntimeEffectChildren`), draw a rect into an `SKBitmap` and save it (`dotnet run check.cs -- myeffect.sksl`). Render the same picture at N and 4N pixels to check that patterns scale with the picture (section 5). In the DrawnUI Fiddle use inline code (`ShaderCode`, `TransitionShaderCode`). Working samples: HelloMaui `Pages/ShadersPage.cs` in the DrawnUi repo.

## 12. Game layers: see-through foreground, sparkle trails

Both run inside a control's own `Paint` / `DrawSource` with a plain `SKRuntimeEffect`: no `VisualEffects`, no offscreen layer, so they cost almost nothing per frame (well under 1 ms of CPU in a Debug WASM build). Working sample: the Blazor sandbox Parallax game (`ParallaxGame.RepeatingStripControl.cs`, `ParallaxGame.SparkleTrailControl.cs`).

**See-through foreground** (a pillar or wall in front of the player turns partly transparent around the player, as in most platformers):

```glsl
uniform shader band;     // the layer's image: an image shader made ONCE, scale-only matrix
uniform float2 uOrigin;  // where the image is drawn this frame
uniform float2 uCenter;  // the player's body center, pixels
uniform float2 uRadius;  // oval radii: body half size + a margin
uniform float uKeep;     // 0.3: the layer stays faintly visible

half4 main(float2 p) {
    half4 c = band.eval(p - uOrigin);
    float w = 1.0 - smoothstep(0.35, 1.0, length((p - uCenter) / uRadius));
    return c * half(mix(1.0, uKeep, w));
}
```

- Draw the layer as usual with `canvas.ClipRect(ovalBounds, SKClipOperation.Difference)`, then `DrawRect(ovalBounds)` with the shader: it runs only over the small oval, and the rest stays a plain blit.
- Skip the shader when no opaque part of the layer is inside the oval (read the opaque column span of the source image once). Then the effect costs nothing while the player is in the open.
- Move the image with the `uOrigin` uniform, not a new image shader per frame. Reuse the uniform `float[]` arrays.
- A smooth oval falloff and no outline read cleanest; drawn edge lines on the pillar sides look dull.
- Coordinates: `main(p)` gets the draw's local coordinates, the same space as the rects you draw with, so the player box comes from scene units times `ctx.Scale` from the layer's `ctx.Destination`.

**Sparkle / particle trail** (glints left behind a moving character, drifting, shrinking, twinkling out):

- Bake the sprites once: draw an SkSL shader into a small GPU surface (`DrawnView.CreateSurface`). It holds a star cell (soft core, thin cross rays, faint diagonals) and a dot cell, white with premultiplied alpha.
- Draw every particle in ONE `canvas.DrawAtlas(atlas, sprites, transforms, colors, SKBlendMode.Modulate, sampling, paint)` call with `paint.BlendMode = SKBlendMode.Plus`: colors tint the white sprites, and additive blending makes them glow on a dark scene.
- Fixed arrays sized to the pool (about 160), so there are no allocations. A free slot gets a transparent color and a zero-scale transform; when the pool is full, the oldest particle is reused.
- Keep particles in world space (x plus the camera offset at birth) so they stay where they were born while the scene scrolls. Emit only while the character moves, and let the live ones finish their fade.
- Twinkle = alpha times `0.55 + 0.45 * sin(phase + age * 24)`; fade = `1 - t²`; shrink with age. Warm gold and white read as magic over cool blue scenes.

**Measuring frame rate in a shared browser**: CDP CPU throttling (`Emulation.setCPUThrottlingRate`) slows the whole tab. The app's own FPS badge then shows the throttled numbers to anyone watching it (at 6x a 60 fps scene shows about 20). Compare against a baseline built from a git worktree, run back to back in the same browser and window size, and report the unthrottled run as the result.

## 13. Shaders on 3D models (the 3D add-on)

`SkiaModel3D` and `SkiaScene3D` take SkSL in material slots. Each slot takes the unchanged text of a `SkiaShaderEffect` (`half4 main(float2 fragCoord)`), and the add-on translates it for GL, Vulkan and Metal. Full contract, names per engine and examples: the `drawnui-3d` skill.

| Slot | What its output does |
|---|---|
| color | Base color in place of the material's color and texture, then lit by the scene. Premultiplied sRGB. |
| glow | Emissive, added after tone mapping and fog, so it stays bright in the dark. `.a` scales it. |
| alpha | `.a` multiplies the surface alpha; such surfaces draw in the blended pass. |
| normal | rgb = tangent-space normal map, green up. |
| movement | Vertex stage: rgb is added to the vertex position in model units, before skinning. |

- Inputs: `fragCoord = uv * shaderSize` (y down), `iResolution` = shader size (512 x 512 by default), `iTime` (a slot that reads it redraws every frame while on screen), `iMouse` mapped onto the surface. Declare 3D extras as uniforms when needed: `iPosition`, `iNormal`, `iViewDirection`, `iMaterialIndex`, and `uniform shader iMaterialImage` (the material's own texture, so a color slot can tint it instead of replacing it).
- A look that depends on one value, like a particle's age, is drawn by one slot; don't split it across color and glow. Example: fire particles have a black material and no color slot, and the glow slot draws the whole look (flame first, then grey smoke). That gives one value per fragment and one program less.
- Slots in different stages that must agree on a value (movement places a particle, glow colors it) compute it from the same inputs with a sin-free hash (section 6). A `sin` hash can give different numbers per stage or per GPU.
- No statement after an unconditional `return`: the Vulkan / Metal translation rejects unreachable code, and the surface then draws plain (the control's shader error names the cause).
- Many slot sets on one screen: warm their programs up while loading (section 8 applies to 3D too).
- Lengthening one phase of a particle's life (smoke rising high above a short flame): make the box taller and the life longer at the same climb rate, squeeze the other phases into a smaller share of the life, and raise the particle count in the same ratio, so the short phase keeps its size and density.

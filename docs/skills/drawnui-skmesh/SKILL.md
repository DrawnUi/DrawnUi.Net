---
name: drawnui-skmesh
description: Guidance for SkiaSharp SKMesh custom mesh drawing with SkSL shaders. Use this whenever the user mentions SKMesh, SKMech, custom vertex meshes, mesh shaders, SkSL vertex/fragment programs, 2.5D effects, perspective-warped quads, indexed triangle meshes, or wants to draw geometry through SKCanvas.DrawMesh instead of regular paths or SKVertices.
version: 1.0.1
tags: [drawnui, skiasharp, mesh, shader, sksl]
---
<!-- Copy of skills/drawnui-skmesh in https://github.com/DrawnUi/DrawnUi.Skills: edit it there, this file is overwritten. -->


# SKMech / SKMesh

Use this skill for the experimental SkiaSharp mesh API that wraps Skia's `SkMesh`.

**DrawnUI apps: use DrawnUi's own `SKMesh` (`using DrawnUi.Draw.Meshes;`) on the regular SkiaSharp NuGet.** It is pure C# (no interop, no special SkiaSharp build): the same classes and methods as SkiaSharp's upcoming `SKMesh`, drawn through `SKCanvas.DrawVertices` and one runtime shader, so it also draws on CPU canvases. When SkiaSharp ships its own, removing that `using` switches to it. Reference: the Dungeon Run .NET sample (`Dungeon.Shared/Game/Scene.cs`). The PR packages below are only for trying SkiaSharp's own API.

This API is not the ordinary released 4.147.0 preview surface. Verified on:

- SkiaSharp source branch: `mattleibow/dev-skmesh-api`
- package version: `4.147.0-pr.3779.2` (PR #3779 build artifacts)
- EAP feed short URL: `https://aka.ms/skiasharp-eap/index.json`

When helping a user, first establish which of these they actually have:

1. mesh-enabled package version
2. mesh-enabled source branch
3. a project that restores from the correct feed or local source

If they are on ordinary stable SkiaSharp packages, do not assume `SKMesh` exists.

If `SKMesh`, `SKMeshSpecification`, `SKMeshVertexBuffer`, `SKMeshIndexBuffer`, or `SKCanvas.DrawMesh(...)` cannot be found, treat that as a package/source mismatch first, not as a coding mistake. In that case use the verified mesh-enabled packages, version `4.147.0-pr.3779.2`.

Those packages were verified from the Azure DevOps public PR build artifacts for PR `#3779`:

- build page: `https://dev.azure.com/xamarin/public/_build/results?buildId=157123`
- artifact source: `nuget_preview` from build `157123`

Do not assume `4.147.0-preview.1.1` or `4.147.0-preview.1.3` contain `SKMesh`; they were checked and did not expose the mesh API.

## Core mental model

The flow is always:

1. Define a mesh specification with attributes, varyings, and SkSL shader source.
2. Create vertex data, and optionally index data.
3. Wrap that data in `SKMeshVertexBuffer` and optionally `SKMeshIndexBuffer`.
4. Create `SKMesh` or `SKMesh.MakeIndexed(...)`.
5. Draw it with `SKCanvas.DrawMesh(...)`.

The important objects are:

- `SKMeshSpecification`: schema + SkSL programs
- `SKMeshVertexBuffer`: raw vertex bytes
- `SKMeshIndexBuffer`: raw index bytes (`ushort` indices)
- `SKMesh`: compiled draw object
- `SKCanvas.DrawMesh(mesh, paint)` or `SKCanvas.DrawMesh(mesh, blender, paint)`

## Constraints to remember

These come from the native `SkMesh` design and matter during diagnosis:

- At least one attribute is required.
- Vertex shader signature must be `Varyings main(const Attributes attrs)`.
- Fragment shader signature must be either `float2 main(const Varyings varyings)` or `float2 main(const Varyings varyings, out half4 color)` / `out float4 color`.
- A `float2` varying named `position` must exist in the final varying set. If omitted, native Skia adds it implicitly; if declared manually with the wrong type, specification creation fails.
- Maximum stride is `1024` bytes.
- Maximum attributes is `8`.
- Maximum varyings is `6`.
- Stride and offsets must be 4-byte aligned.
- Indexed meshes use unsigned 16-bit indices.
- Use `SKRect bounds` that fully encloses the generated geometry. Bad bounds lead to undefined results or clipped output.
- **If the fragment shader has the `out half4 color` / `out float4 color` parameter you MUST call the `SKMeshSpecification.Make` overload that takes `SKColorSpace` + `SKAlphaType`.** The 5-arg overload (no color space) returns `null` with error: `Must provide a color space if FS returns a color`. Pass `SKColorSpace.CreateSrgb()` and `SKAlphaType.Premul` for normal cases.

## Indexed mesh on Blazor WASM - broken PInvoke

In `4.147.0-pr.3779.2`, calling `SKMeshIndexBuffer.Make(...)` followed by `SKMesh.MakeIndexed(...)` from a Blazor WASM host crashes the Mono interpreter immediately and aborts the runtime. Symptom in browser console:

```
[MONO] /__w/1/s/src/runtime/src/mono/mono/mini/interp/interp.c:1502 <disabled>
  ... ves_pinvoke_method ... get_build_args_from_sig_info
program exited (with status: 1) ... ExitStatus
```

The non-indexed `SKMesh.Make(...)` path works fine. The crash is on the PInvoke signature build for the indexed-mesh native call, not on shader / spec / buffer content. Until the SkiaSharp WASM build fixes that signature, on Blazor:

- Use `SKMesh.Make(spec, SKMeshMode.Triangles, vb, vertexCount, 0, bounds, out err)` and duplicate shared vertices (6 verts for a quad instead of 4 + indices).
- For triangle strips a contiguous strip via `SKMesh.Make(spec, SKMeshMode.TriangleStrip, ...)` is also fine.

This restriction is WASM-specific. MAUI / desktop AOT paths can still use `MakeIndexed`. A Release Blazor publish (interpreter, no AOT, `RootMode="All"`) draws the indexed quad of the sandbox probe correctly (`SKMeshIndexBuffer.Make` + `SKMesh.MakeIndexed`, 4.147.0-pr.3779.2, 2026-11-11); the crash above is from a Debug build, so test the indexed path in the build type you ship.

## Backend support - CRITICAL

**`SKCanvas.DrawMesh` is a silent no-op on the CPU/raster backend in the current `4.147.0-pr.3779.2` build.** The mesh creation succeeds (`spec != null`, `mesh.IsValid == true`), `DrawMesh` returns without exception, but no pixels are produced. You MUST draw onto a GPU surface for the mesh to be visible.

Surface implications by host:

- **Blazor WebAssembly (DrawnUI)**: default `Canvas` `RenderingMode` is `Default` -> CPU raster -> mesh invisible. Set `RenderingMode="@RenderingModeType.Accelerated"` to switch to `SkiaViewAccelerated` (WebGL surface) where `DrawMesh` actually rasterises. Verified working with the yellow triangle in `BlazorSandbox/Pages/SkMeshProbe.razor`.
- **MAUI / desktop**: ensure draw target is a GPU-backed surface (e.g. `SKCanvasView` with hardware acceleration / `SkiaViewAccelerated`).
- **Server-side / `SKSurface.Create(SKImageInfo)`**: that is a raster surface - mesh will not draw. Use `SKSurface.Create(GRRecordingContext, ...)` if you need offscreen GPU.

If a mesh "draws nothing" but no errors appear and `mesh.IsValid` is `true`, the backend is the first suspect, before shader or buffer packing.

## Blazor WebAssembly trimming - CRITICAL

`SkiaSharp` ships as a *trimmable* assembly. In a default Blazor WASM build (Debug `dotnet build` is enough - does not require Publish) the trimmer removes every `SKMesh*` type from the runtime `SkiaSharp.wasm` because the host project does not statically reference them at build time, even when user razor pages reference them. Razor-compiled references are not seen by the trimmer's flow analysis early enough to keep the type metadata.

Symptom at runtime:

```
System.TypeLoadException: Could not resolve type with token 0100004c from typeref
(expected class 'SkiaSharp.SKMeshSpecificationAttribute'
 in assembly 'SkiaSharp, Version=4.147.0.0, Culture=neutral, PublicKeyToken=0738eb9f132ed756')
```

Verification commands:

```bash
# compile-time DLL still has the types
grep -ao "SKMesh[A-Za-z]*" bin/Debug/net10.0/SkiaSharp.dll | sort -u
# webcil-bundled WASM assembly does NOT
tr -c '[:print:]' '\n' < bin/Debug/net10.0/wwwroot/_framework/SkiaSharp.*.wasm | grep -E "^SKMesh"
```

Fix - add to the host `.csproj` (e.g. `BlazorSandbox.csproj`):

```xml
<ItemGroup>
  <TrimmerRootAssembly Include="SkiaSharp" RootMode="All" />
</ItemGroup>
```

Do NOT use `<TrimmerRootAssembly Include="SkiaSharp" />` alone - without `RootMode="All"` (the valid ILLink value; `EntireAssembly` fails a Release publish with `IL1037: Invalid assembly root mode`, and Debug builds do not trim so they never show it) the assembly is rooted but individual unused types are still pruned, so the symptom persists. After changing this you usually have to **delete `bin/` and `obj/` of the Blazor host project** before rebuilding because the webcil output is content-hashed and the cached trimmed copy is otherwise reused.

## Practical workflow

When asked to implement or debug mesh drawing:

1. Verify package/branch availability first.
2. Verify host is rendering on a GPU surface (Accelerated mode, WebGL canvas, hardware MAUI canvas) - raster = silent no-op.
3. For Blazor WASM, verify trimmer is rooting `SkiaSharp` (`TrimmerRootAssembly` with `RootMode="All"`).
4. Start from a tiny non-indexed triangle.
5. Keep the first spec minimal: one `Float2` position attribute, no custom varyings.
6. Make the fragment shader output a solid color first - and use the `Make` overload with `SKColorSpace` + `SKAlphaType` because `out half4 color` requires it.
7. Only after that works, add indexed geometry, uniforms, children, or perspective math.
8. Treat the `errors` out parameter from `SKMeshSpecification.Make(...)` and `SKMesh.Make(...)` as the first diagnostic signal.

## Diagnostic decision tree

Symptom-first triage when "mesh doesn't draw":

1. `System.TypeLoadException` for any `SKMesh*` type -> trimmer stripped types. Apply `TrimmerRootAssembly RootMode="All"` and clean `bin/`+`obj/`.
2. Mono interp crash with `ves_pinvoke_method` / `get_build_args_from_sig_info` after a successful unrelated mesh draw -> indexed-mesh PInvoke broken on Blazor WASM. Switch to non-indexed `SKMesh.Make`.
3. `spec == null`, error contains `Must provide a color space if FS returns a color` -> switch to color-space overload of `SKMeshSpecification.Make`.
4. `spec == null`, other shader text -> SkSL syntax / missing varying / wrong main signature.
5. `mesh == null` -> vertex/index count, offset, or bounds wrong.
6. `mesh.IsValid == true`, `DrawMesh` returns silently, no pixels -> CPU raster backend. Switch host to GPU surface (Accelerated mode in Blazor / hardware-accelerated surface in MAUI).
7. Pixels appear but wrong color/position -> fragment returning bad position; flip to outputting solid color and `return varyings.position` as-is to verify pipeline.

## Performance: what a mesh costs per pixel

DrawnUI for .NET ships its own SKMesh (`DrawnUi.Draw.Meshes`, the same API on the current SkiaSharp) until SkiaSharp ships `SKMesh`. It draws through `DrawVertices` + one runtime shader, so the GPU cannot interpolate varyings itself: each pixel reads its triangle's 3 corners from a texture.

- **Each varying float4 costs about 3 texel reads per pixel** (a `Float` varying 6: a high and a low fp16 half per corner; a `Half` varying 3). That is the stand-in's whole extra cost: a mesh with no varyings besides `position` draws as fast as the real one.
- Measured, Dungeon corridor (8020 triangles, 3 float4 varyings, drawn 8 times, 1280x800, desktop GL, GPU time): fragment program that only reads the varyings, real SKMesh 1.4-2.0 ms, stand-in 7.4-9.9 ms; with no varyings read, both 1.1-1.5 ms. On a Mali phone (Mali-G57, Vulkan) the full Dungeon draws 20-24 fps on the stand-in (32-42 with a fragment program that only reads the varyings), 35-37 on the real SKMesh.
- Raw cost of N fp16 texel reads per pixel on the same scene: 0 reads 1.1 ms, 3 reads 1.6, 6 reads 2.5, 9 reads 3.6-4.4, 18 reads 7.3.
- **For speed on .NET, keep varyings few.** Compute per pixel what you can from `position` and uniforms (camera, light, time); pass only what truly varies per vertex, packed into as few float4 as possible; use `Half` varyings where fp16 is enough. On that desktop scene every Float float4 removed saves about 2 ms of GPU (6 reads), a Half float4 about 1 ms (3 reads).
- This cost goes away once SkiaSharp ships `SKMesh`: the same code then interpolates varyings in hardware.
- A vertex program **without uniforms** runs once per vertex (a varyings pass); one with uniforms runs again per pixel for every corner, which costs far more. Move per-frame values to the fragment program when you can.
- Real SkiaSharp `SKMeshVertexBuffer` (4.147.0-pr.3779.2) has only a CPU `Make`: every draw uploads its vertices (1.35 MB per draw for the Dungeon corridor). On desktop that makes the real one slower in wall time (10-16 ms against 4-9 ms for 8 draws) while its GPU time is lower; a GPU-bound phone does not show it.

## Shader math on Mali (and any strict GPU)

- Mali computes IEEE float32 exactly: 0 × infinity is NaN, and a NaN in a color draws black. Many desktop GPUs and Skia's CPU path happen to return 0 there, so a shader can look right on the desktop and in headless tests and draw black on a phone.
- Keep shader math inside the float32 normal range: no power of two above 2^127 or below 2^-126 in any intermediate (a loop that squares or doubles, a reciprocal of a tiny value). Clamp the input first; the DrawnUI stand-in's fp16 high/low split searches its power of two from 2^-14 up.
- Judge every phone run by a screenshot of the scene, never by FPS alone: a black scene runs at a plausible frame rate.

## API reminders

- `SKMeshSpecification.Make(...)` returns `null` plus an error string on shader/spec failure.
- `SKMesh.Make(...)` and `SKMesh.MakeIndexed(...)` also return `null` plus an error string on failure.
- `mesh.IsValid` is a useful sanity check after creation.
- `SKMeshVertexBuffer.Make(ReadOnlySpan<byte>)` and `SKMeshIndexBuffer.Make(ReadOnlySpan<byte>)` copy raw bytes, so callers usually pack `float[]` or `ushort[]` with `MemoryMarshal.AsBytes(...)`.
- `SKMesh.Make(...)` can take optional `SKData uniforms` and `ReadOnlySpan<SKRuntimeEffectChild> children`.
- `SKCanvas.DrawMesh(...)` still requires a normal `SKPaint`.

## What to read next

Read [references/api-overview.md](references/api-overview.md) when you need the API surface, packaging notes, and common failure modes.

Read [references/examples.md](references/examples.md) when you need copyable examples for:

- first triangle
- indexed quad
- upgrade from plain color to paint shader/blender interaction
- debugging checklist

## Output expectations

When answering with this skill active:

- state whether the user's package/source likely contains `SKMesh`
- give the smallest working example first
- call out whether the issue is package mismatch, shader/spec error, buffer packing error, or bounds error
- prefer concrete code over abstract explanation
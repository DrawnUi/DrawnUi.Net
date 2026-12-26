# Isles · C# World3D on Blazor WebAssembly

MAUI is a geographic pun. Host is Blazor WebAssembly. Course takes inspiration from Maui, with fictional terrain and gate positions. Project and namespace retain Isles for existing builds.

Run 8-gate slalom sets around palm islands. Steer between striped buoys with Left / Right or A / D. Tap either half to move target by 3 m. Up / Down or W / S changes throttle. C toggles camera, P pauses or resumes and R restarts. Counter tracks successes over gates attempted in current set. Gate counts once stern clears both buoys. Missing gate in open water costs no speed. Hull contact pushes buoy aside and slows boat according to impact angle. Shore collision uses exposed rock samples inside steering range. FPS shows DrawnUI canvas rate at bottom right, or below pause controls on narrow screens.

## Island scenery

Scene.cs uses HDR panorama for environment lighting and an unlit sky dome for background. Dome uses stronger blue tint and remaps elevation to show more cloud detail near horizon. This is photographic sky with static clouds. Exposure and angular mapping differ from reflection map.

Geometry.cs builds 2 palm crown layers around common trunk tip. IslesPage.Pose moves both layers and understory with shared wind phase, with different flexibility per layer. Tropics.cs bakes trunk growth rings into 1 small texture. Seabirds.cs instances 8 birds with separate inner and outer wings. Flight paths are relative to scrolling channel so flock stays near boat. Motion follows game time and freezes on pause.

## Local build

Use Windows with .NET 10 wasm-tools, Python 3, Rust wasm32-unknown-emscripten and Emscripten. Keep DrawnUi.Rust (web-seo, net-world changes included) next to this checkout. Follow Rust web prerequisites including matching Skia archive. From this directory run

```powershell
./BuildWorld.ps1 -Emsdk $env:EMSDK
dotnet publish -c Release -o ./bin/isles
python -m http.server 47878 --bind 127.0.0.1 --directory ./bin/isles/wwwroot
```

For different Rust location pass -RustRoot to BuildWorld.ps1 and -p:WorldBridge=FULL_PATH_TO_drawnui_add3d.a to publish. Rerun BuildWorld after ABI changes. Managed code uses interpreter by default. Native Rust stays optimized. No native archive checked in.

## Embedding

- Use accelerated Canvas with DrawnUi.Blazor.Add3d. Copy WorldBridge, NativeFileReference, EmccExtraLDFlags and WasmOptConfigurationFlags settings from IslesBlazor.csproj. Archive is opt-in.
- Add SkiaWorld3D as normal child. Build registers immutable mesh groups, maps and lighting on GL thread. Save group offsets returned by Add and clear old offsets on rebuild. Mesh3D.FromIndexed accepts positions, normals, triangle indices and optional UVs.
- Frame sets Camera and fills Transforms in registration order. Use System.Numerics row-vector model matrices. Call Update when pose changes. Keep drawing logic inside control. Paint can also run during pause or resize, so never advance simulation in Frame.
- SetPlane selects reflected instances. SetReceiver marks water. Enable ScreenReflections on control. Costs include reflected geometry pass and receiver redraw. Inspect World.Stats on render thread.
- World3DGl.Render pins contiguous matrices for 1 frame call and returns borrowed texture-backed image. Control handles flush, reset, size and drawing. Never cache or dispose borrowed image. Keep GL current during disposal. Browser context loss and other hosts need separate validation.
- See src/Shared/Samples/Isles for C# controls, gameplay, geometry and material code. Blazor head owns startup only.

## Game loop

Isles references DrawnUi.Blazor.Game alongside DrawnUi.Blazor.Add3d. Only sample depends on Game. IslesPage derives from DrawnGame and starts its loop once from Blazor after canvas attachment.

- GameLoop advances boat, throttle, checkpoint score and HUD with delta capped at 60 ms. It requests view.Update(). RenderPose supplies camera and transforms from current simulation state.
- OnKeyDown and OnKeyUp receive keys through DrawnGame. Touch uses DrawnUI tap handlers. Avoid extra static keyboard subscriptions.
- OnPaused stops loop and clears held keys. OnResumed starts it again. StopLoop runs before base disposal. Background simulation stays disabled.
- MainPage uses WasDrawn once to dismiss loading screen.

## Native linkage

prepare.py removes duplicate Skia native objects by keeping Rust codegen units. It normalizes 2 LLVM feature annotations unsupported by .NET 10.0.15 bundled wasm-opt. Bulk memory stays enabled. Postlink validation allows saturating float-to-int. Recheck with each toolchain update. This preview uses no extra JS renderer, pixel readback, web worker or second canvas.

## Rendering

Runabout.cs builds curved hull, deck planks, curved windscreen, cabin, brass lettering and fittings in C#. Tropics.cs reads packed scans, generates normal map and samples wake along previous boat positions. Ground and foliage batches share materials. Distance-based placement recycles island groups along route.

- World3DGl.SetEnvironmentHdr reads 2:1 Radiance image, sets reflection cube with capped highlights and returns matching tone-mapped panorama texture. Sky mesh uses unlit surface. This is reflection lighting. Direct sunlight and hemisphere fill are still separate.
- World3DGl.SetSurface controls reflection, filmic exposure, cutout threshold, sidedness, unlit shading, shadow casting/receiving and optional alpha blending. Alpha blending disables depth writes. Surface settings apply to whole instance group.
- Texture3D.DecodeWithAlpha combines separate JPEG color and mask of identical dimensions. Red channel drives coverage.
- Rebuild native archive when adding P/Invoke entry points. .NET 10.0.15 may leave runtime.o stale after signature table changes. Project invalidates only this intermediate object when generated wasm_m2n_invoke.g.h is newer.

## Asset provenance

Poly Haven [CC0](https://polyhaven.com/license) sources. HDR is radiance data for reflections. Terrain and vegetation JPEGs and packed meshes reused from DrawnUi.Rust Coast.

- [Kloofendal 48d Partly Cloudy Pure Sky](https://polyhaven.com/a/kloofendal_48d_partly_cloudy_puresky), 2K Radiance, renamed sky.hdr. Sky photograph does not depict Maui.
- [Cliff Side](https://polyhaven.com/a/cliff_side) and [Aerial Grass Rock](https://polyhaven.com/a/aerial_grass_rock), diffuse and OpenGL normal maps.
- [Rock Moss Set 01](https://polyhaven.com/a/rock_moss_set_01) by Kless Gyzen, 3 simplified scans and diffuse texture.
- [Fern 02](https://polyhaven.com/a/fern_02) by Rob Tuytel and Rico Cilliers, simplified mesh, diffuse and mask.
- [Tree Small 02](https://polyhaven.com/a/tree_small_02) by Rico Cilliers, leaf color and alpha on procedural branch clusters.

## Navigation lights

Press P to pause, then L or tap Lights to compare identical poses. NavigationLights.cs attaches 3 lamps to hull and 12 flashing amber beacons to buoys. UpdateLights transforms lamp positions to world space and submits nearby sources in 1 batch. Glow stays visible beyond illumination range.

C# World3DGl (Blazor WebGL2 verified locally) requires matching net-world build. SetPointLights(ReadOnlySpan<PointLight3D>) replaces up to 12 valid world-space lights in priority order. Use PointLight3D(position, linearRgb, intensity, radius) and SetPointLights([]) to clear. Point shading applies only to standard MetallicRoughness, including custom compositions. AddGlow(localPosition, new Glow3D(color), parent) returns independent glow handle. Omit parent for world space. SetGlowTints(first, tints) updates contiguous handles with Vector4(linearRgb, intensity). Zero intensity hides glow. Reuse arrays. See src/Shared/Samples/Isles/NavigationLights.cs. Rebuild bridge before use. Native OpenTK lighting runtime unverified.

## Riding controls

Bottom row follows Coast. Autopilot targets next gate until manual input. Turning autopilot off by button, keyboard or steering tap selects Camera B. Camera cycles A offset, B centered, C high and D bow. Weather cycles Dry, Rain, Fog. Rain adds wind-driven streaks, small splashes and rings. Time cycles Midday, Sundown, Night, Midnight, Local and Sunrise. Local follows device hour. Use C, Y and T respectively. Top right menu controls lights, bloom (B), focus (F), grade (G) and restart. Pause with P for comparisons. Focus is off by default.

Conditions.cs installs 2 hull emitters and 1 rain volume. World3DGl handles GPU rendering and simulation clock comes from Advance. Bloom and grade run on scene before HUD. See drawnui-add3d/WORLD3D.md for controls and limits. Lamps, time, weather and camera switches work while paused.

## Object motion blur
M or Motion in settings toggles camera-relative blur on moving buoys. Disabled by default. Uses 1/90 s exposure, with history reset on camera changes, pause and restart. Rebuild matching net-world archive.

## Sea mist
Select Fog (Y twice from Dry) for volumetric fog. Conditions.cs sets 16 steps at half width and height. Offset compensates course motion while world wind moves banks around islands. Lighting follows time presets. SetVolumetricFog(null) disables volume in Dry and Rain.

## Rain
Conditions.cs installs Rain3D at water level. SetRainState passes simulation time, traveled distance and speed so falling streaks follow relative motion and rings stay on water as course scrolls. Landing plane is flat. Geometry hides occluded rain, but impacts on deck and rocks are not simulated.

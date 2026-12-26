# Parts Studio • private Alpha evaluation

Use .NET 11 SDK. Extract whole folder. Bundled feed contains matched private WPF and Blazor (interaction.9) packages. Desktop checks use WinUI and OpenTK interaction.9. MAUI requires interaction.10 for Windows lifecycle fixes and combined Apple archive. Other dependencies restore from NuGet.org.

Windows x64 • from Wpf folder run `dotnet run -c Release`. For scripted camera and vase checks append ` -- --check`.

Blazor • install wasm-tools workload for your SDK. From Blazor folder run `dotnet publish -c Release` and serve bin/Release/net11.0/publish/wwwroot over HTTP. Use WebGL2. This runs C# and World3D through WASM. No standalone Rust app or model upload.

Open camera, pick part in viewport or list, change finish and orbit. Open vase to see textured material. Drop local GLB on WPF window or web file control. Inspection reports default scene bounds from POSITION metadata, mesh primitive names, material slots, warnings and estimated RGBA bytes before mipmaps. Full GPU allocation differs. Failed import restores previous valid model.

Use trusted self-contained static GLB 2.0 with opaque triangles, one UV set and embedded PNG/JPEG buffer views. 32 MiB file and 128 MiB estimated texture limits are sample policies. Avoid skins, animation, morphs and compressed geometry. File inspection is not a security sandbox.

Camera adapted from DrawnUI Coast 35. Brass vase by Poly Haven (CC0), from DrawnUi.ModelViewer. RaceBox excluded. DrawnUI mark from clipart/drawnui_gray.svg.


Host checks run from WinUI, OpenTK and Maui folders with dotnet run -c Release on Windows x64. Inspect host-check.txt beside executable for PASS. Each check selects camera and vase, rejects transparent GLB and selects restored vase. Set STUDIO_WARMUP=0 to check on-demand shader compilation. Stats must be read on render thread with current context.

For MAUI mobile builds set both TargetFrameworks and TargetFramework to same net11.0-android, net11.0-ios or net11.0-maccatalyst value. Use matching ARM64 runtime. Mobile shows camera, vase and rejection controls for manual checks. Desktop and mobile checks use bundled models. Only WPF and Blazor offer complete inspector.

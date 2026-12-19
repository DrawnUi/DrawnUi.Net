# Atelier 01

Shared C# product viewer for DrawnUI Add3D. Use .NET 10 SDK from repository root.

    dotnet run -c Release --project src/OpenTk/Samples/AtelierOpenTk
    dotnet workload install wasm-tools
    dotnet publish src/Wasm/Samples/AtelierWeb -c Release -p:RunAOTCompilation=false -o out/atelier
    python -m http.server 47849 --bind 127.0.0.1 --directory out/atelier/wwwroot

Open http://127.0.0.1:47849/ for browser build. For prebuilt Windows archive, install .NET 10 x64 runtime, extract entire archive and launch AtelierOpenTk.exe.

Choose Champagne or Steel. Toggle lacquer, brushing, leather or crystal. Use Macro for close-up. Choose Explode, then Inspect 4 times to focus on movement. Continue with leather enabled to reach strap and toggle Press. Scan switches on custom post-processing.

WatchPage.cs coordinates scene and animation. Watch.cs builds dial and case, Movement.cs builds gear assembly, Straps.cs builds bracelet and leather. Controls.cs connects DrawnUI controls to materials, camera and post effects. Assets contains shared shader sources and studio lighting.

Lacquer and brushing are shader approximations. Crystal uses transparency without physical refraction. Strap press uses transforms. Desktop Chrome build uses WebAssembly without AOT. No measured performance parity with Rust.

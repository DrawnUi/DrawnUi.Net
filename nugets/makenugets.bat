@echo off
 

dotnet pack  ..\src\Net\DrawnUi\DrawnUi.Net.csproj -c Release
dotnet pack  ..\src\OpenTk\DrawnUi\DrawnUi.OpenTk.csproj -c Release
dotnet pack ..\src\Maui\DrawnUi\DrawnUi.Maui.csproj -c Release
dotnet pack  ..\src\Blazor\DrawnUi\DrawnUi.Blazor.csproj -c Release
dotnet pack  ..\src\Blazor\DrawnUi.Server\DrawnUi.Blazor.Server.csproj -c Release
dotnet pack  ..\src\Blazor\DrawnUi.Wasm\DrawnUi.Blazor.Wasm.csproj -c Release
dotnet pack  ..\src\Wasm\DrawnUi\DrawnUi.Wasm.csproj -c Release
dotnet pack  ..\src\Wpf\Drawnui.Wpf\DrawnUi.Wpf.csproj -c Release
dotnet pack  ..\src\WinUI\DrawnUi.WinUI\DrawnUi.WinUI.csproj -c Release
dotnet pack  ..\src\MacCatalyst\DrawnUi.MacCatalyst\DrawnUi.MacCatalyst.csproj -c Release
dotnet pack  ..\src\MacOS\DrawnUi.MacOS\DrawnUi.MacOS.csproj -c Release
dotnet pack  ..\src\iOS\DrawnUi.iOS\DrawnUi.iOS.csproj -c Release
dotnet pack  ..\src\Android\DrawnUi.Android\DrawnUi.Android.csproj -c Release

dotnet pack  ..\src\Net\Addons\DrawnUi.Net.Game\DrawnUi.Net.Game.csproj -c Release
dotnet pack  ..\src\Blazor\Addons\DrawnUi.Blazor.Game\DrawnUi.Blazor.Game.csproj -c Release
dotnet pack ..\src\OpenTk\Addons\DrawnUi.OpenTk.Game\DrawnUi.OpenTk.Game.csproj -c Release
dotnet pack ..\src\Maui\Addons\DrawnUi.Maui.Game\DrawnUi.Maui.Game.csproj -c Release
dotnet pack ..\src\Maui\Addons\DrawnUi.Maui.MapsUi\DrawnUi.Maui.MapsUi.csproj -c Release
dotnet pack ..\src\Maui\Addons\DrawnUi.MauiGraphics\DrawnUi.MauiGraphics.csproj -c Release
dotnet pack ..\src\Wasm\Addons\DrawnUi.Wasm.Game\DrawnUi.Wasm.Game.csproj -c Release
dotnet pack ..\src\Wpf\Addons\DrawnUi.Wpf.Game\DrawnUi.Wpf.Game.csproj -c Release
dotnet pack ..\src\WinUI\Addons\DrawnUi.WinUI.Game\DrawnUi.WinUI.Game.csproj -c Release
dotnet pack ..\src\MacCatalyst\Addons\DrawnUi.MacCatalyst.Game\DrawnUi.MacCatalyst.Game.csproj -c Release
dotnet pack ..\src\MacOS\Addons\DrawnUi.MacOS.Game\DrawnUi.MacOS.Game.csproj -c Release
dotnet pack ..\src\iOS\Addons\DrawnUi.iOS.Game\DrawnUi.iOS.Game.csproj -c Release
dotnet pack ..\src\Android\Addons\DrawnUi.Android.Game\DrawnUi.Android.Game.csproj -c Release

dotnet pack ..\src\Blazor\Addons\DrawnUi.Blazor.Xaml\DrawnUi.Blazor.Xaml.csproj -c Release
dotnet pack ..\src\Wpf\Addons\DrawnUi.Wpf.Xaml\DrawnUi.Wpf.Xaml.csproj -c Release
dotnet pack ..\src\WinUI\Addons\DrawnUi.WinUI.Xaml\DrawnUi.WinUI.Xaml.csproj -c Release

dotnet pack ..\src\Blazor\Addons\DrawnUi.Blazor.Add3d\DrawnUi.Blazor.Add3d.csproj -c Release
dotnet pack ..\src\OpenTk\Addons\DrawnUi.OpenTk.Add3d\DrawnUi.OpenTk.Add3d.csproj -c Release
dotnet pack ..\src\Maui\Addons\DrawnUi.Maui.Add3d\DrawnUi.Maui.Add3d.csproj -c Release
dotnet pack ..\src\Wasm\Addons\DrawnUi.Wasm.Add3d\DrawnUi.Wasm.Add3d.csproj -c Release
dotnet pack ..\src\Wpf\Addons\DrawnUi.Wpf.Add3d\DrawnUi.Wpf.Add3d.csproj -c Release
dotnet pack ..\src\WinUI\Addons\DrawnUi.WinUI.Add3d\DrawnUi.WinUI.Add3d.csproj -c Release
dotnet pack ..\src\MacCatalyst\Addons\DrawnUi.MacCatalyst.Add3d\DrawnUi.MacCatalyst.Add3d.csproj -c Release
dotnet pack ..\src\MacOS\Addons\DrawnUi.MacOS.Add3d\DrawnUi.MacOS.Add3d.csproj -c Release
dotnet pack ..\src\iOS\Addons\DrawnUi.iOS.Add3d\DrawnUi.iOS.Add3d.csproj -c Release
dotnet pack ..\src\Android\Addons\DrawnUi.Android.Add3d\DrawnUi.Android.Add3d.csproj -c Release
dotnet pack ..\src\Shared\Addons\DrawnUi.Add3d.Ktx2\DrawnUi.Add3d.Ktx2.csproj -c Release

pause

using DrawnUi;
using DrawnUi.OpenTk;
using DrawnUi.Draw;
using DrawnUi.Views;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using PartsStudio;

Super.UseDrawnUi().Build();
var canvas = new Canvas {
    RenderingMode=RenderingModeType.Accelerated,
    UpdateMode=UpdateModeType.Constant, HorizontalOptions=LayoutOptions.Fill,VerticalOptions=LayoutOptions.Fill
};
var settings = new NativeWindowSettings {
    Title="Parts Studio · OpenTK check",ClientSize=new(820,660),
    APIVersion=OperatingSystem.IsMacOS()?new Version(4,1):new Version(3,3),
    Flags=OperatingSystem.IsMacOS()?ContextFlags.ForwardCompatible:ContextFlags.Default,
    API=ContextAPI.OpenGL,Profile=ContextProfile.Core,StartFocused=false
};
using var window=new DrawnUiWindow(new GameWindowSettings(),settings,canvas);
var check=new HostCheck(view=>canvas.Content=view,window.Close);
window.UpdateFrame+=_=>check.Tick();
window.Run();
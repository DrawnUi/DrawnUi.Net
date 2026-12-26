using DrawnUi;
using DrawnUi.WinUI;
using DrawnUi.Draw;
using Microsoft.UI.Xaml;
namespace PartsStudio;
public partial class App:Application
{
    Window? window;
    public App()=>InitializeComponent();
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Super.UseDrawnUi().Build();
        var host=new DrawnUiElement();
        window=new Window{Title="Parts Studio · WinUI check",Content=new Microsoft.UI.Xaml.Controls.Grid { Children={host} }};
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(820,660));
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(85)};
        var check=new HostCheck(view=>host.Content=view,()=>{timer.Stop();window.Close();});
        timer.Tick+=(_,_)=>{host.Canvas.Update();check.Tick();};
        window.Activate();
        check.Tick(); timer.Start();
    }
}
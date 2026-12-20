using System.Numerics;
using Android.App;
using Android.Content.PM;
using Android.Runtime;
using DrawnUi;
using DrawnUi.Add3d;
using DrawnUi.Draw;
using DrawnUi.Views;
using AppoMobi.Specials;
using Canvas = DrawnUi.Views.Canvas;

namespace WorldSmoke;

[Activity(Name = "net.drawnui.worldsmoke.MainActivity", Theme = "@style/Maui.MainTheme.NoActionBar",
    MainLauncher = true, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity { }

[Application]
public class MainApplication(IntPtr handle,JniHandleOwnership ownership) : MauiApplication(handle,ownership)
{
    protected override MauiApp CreateMauiApp()
    {
        var builder=MauiApp.CreateBuilder().UseMauiApp<SmokeApp>();
        builder.UseDrawnUi(new() { UseVulkan=true });
        return builder.Build();
    }
}

public class SmokeApp : Microsoft.Maui.Controls.Application
{
    protected override Window CreateWindow(IActivationState activationState)
    {
        var scene=new SkiaWorld3D {
            HorizontalOptions=LayoutOptions.Fill, VerticalOptions=LayoutOptions.Fill,
            Camera=new(new(.3f,1.8f,2.2f), Vector3.Zero,45,.05f,100),
            Build=w=>{
                w.Add(Mesh3D.Cylinder(.94f,.1f),new(.08f,.24f,.55f),metallic:.32f,coat:.9f);
                w.Add(Mesh3D.Cuboid(.05f,.09f,.72f),new(.95f,.07f,.01f));
            }
        };
        var ready=scene.WarmUpAsync();
        int frames=0;
        scene.Frame=(s,t)=>{
            // Hold one pose during lighting comparison, then resume motion.
            bool compare = frames >= 540 && frames < 1080;
            s.Transforms[1]=Matrix4x4.CreateTranslation(0,compare ? .20f : .10f,.34f)
                * Matrix4x4.CreateRotationY(compare ? 0 : t);
            if(frames is 540 or 810)
                s.World!.SetLighting(new(-1,.8f,.1f), new(3f), new(.22f), new(.09f), new(.1f,.21f,.35f),
                    shadowSize: frames==540 ? 0 : 512, span: 3);
            if(ready.IsCompletedSuccessfully && s.World.Stats.Batches>0 && ++frames%60==1)
                Android.Util.Log.Info("WorldSmoke",$"frame={frames} {ready.Result} {s.World.Stats} msaa={s.Msaa} size={s.DrawingRect}");
            if(frames==90) s.Msaa=false;
            if(frames==180) s.Msaa=true;
            if(frames==240) MainThread.BeginInvokeOnMainThread(()=>s.Margin=new Thickness(24,60));
            if(frames==420) MainThread.BeginInvokeOnMainThread(()=>s.Margin=new Thickness(0));
            s.Update();
        };
        var canvas=new Canvas { RenderingMode=RenderingModeType.Accelerated, Content=scene };
        return new Window(new ContentPage { Content=new Grid { Children={canvas} } });
    }
}

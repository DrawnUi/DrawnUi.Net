using System.Numerics;
using DrawnUi;
using DrawnUi.Add3d;
using DrawnUi.Draw;
using DrawnUi.Views;
using SkiaSharp;
using Canvas = DrawnUi.Views.Canvas;

namespace WorldSmoke.WinUI;

public partial class App : MauiWinUIApplication
{
    public App() => InitializeComponent();

    protected override MauiApp CreateMauiApp()
    {
        var builder=MauiApp.CreateBuilder().UseMauiApp<SmokeApp>();
        builder.UseDrawnUi(new());
        return builder.Build();
    }
}

public class SmokeApp : Microsoft.Maui.Controls.Application
{
    protected override Window CreateWindow(IActivationState state)
    {
        var scene=new SkiaWorld3D {
            HorizontalOptions=LayoutOptions.Fill, VerticalOptions=LayoutOptions.Fill,
            Camera=new(new(.3f,1.8f,2.2f),Vector3.Zero,45,.05f,100),
            Build=w=>{
                w.Add(Mesh3D.Cylinder(.94f,.1f),new(.02f,.045f,.08f),metallic:.32f,coat:.9f);
                w.Add(Mesh3D.Cuboid(.05f,.09f,.72f),new(.95f,.07f,.01f));
            }
        };
        var canvas=new Canvas { RenderingMode=RenderingModeType.Accelerated, Content=scene };
        var window=new Window(new ContentPage { Content=canvas }) { Width=520, Height=350, X=-16000, Y=-16000 };
        var ready=scene.WarmUpAsync();
        int frames=0;
        float initial=0;
        scene.Frame=(s,t)=>{
            s.Transforms[1]=Matrix4x4.CreateTranslation(0,.10f,.34f)*Matrix4x4.CreateRotationY(t);
            if(ready.IsFaulted) throw ready.Exception!;
            if(ready.IsCompletedSuccessfully && s.World.Stats.Batches>0)
            {
                if(++frames==1)
                {
                    initial=s.DrawingRect.Width;
                    MainThread.BeginInvokeOnMainThread(()=>s.Margin=new Thickness(24));
                }
                if(frames>=12 && s.DrawingRect.Width<initial)
                {
                    var image=s.World.Render(256,256,s.Camera,s.Transforms);
                    using var pixels=new SKBitmap(256,256,SKColorType.Rgba8888,SKAlphaType.Opaque);
                    var ok=image.IsTextureBacked && image.ReadPixels(pixels.Info,pixels.GetPixels(),pixels.RowBytes,0,0);
                    int colors=pixels.Pixels.Distinct().Count();
                    Console.WriteLine($"{ready.Result} {s.World.Stats} colors={colors} width={initial}->{s.DrawingRect.Width}");
                    Environment.ExitCode=ok && colors>10 && s.World.Stats.Triangles==396 ? 0 : 1;
                    MainThread.BeginInvokeOnMainThread(Quit);
                    return;
                }
            }
            s.Update();
        };
        Environment.ExitCode=2;
        _=Task.Delay(25000).ContinueWith(_=>MainThread.BeginInvokeOnMainThread(Quit));
        return window;
    }
}

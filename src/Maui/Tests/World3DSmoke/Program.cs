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
public class MainActivity : MauiAppCompatActivity
{
    internal static bool Reflections, Combined, Lod, Pace, Fallback, Visibility, Adaptive, Weather, Prepare, Specialized, Post;
    protected override void OnCreate(Android.OS.Bundle state)
    {
        Post=Intent?.GetBooleanExtra("post",false)==true;
        Weather=Intent?.GetBooleanExtra("weather",false)==true;
        Prepare=Intent?.GetBooleanExtra("prepare",false)==true;
        Specialized=Intent?.GetBooleanExtra("specialized",false)==true;
        Adaptive=Intent?.GetBooleanExtra("adaptive",false)==true;
        Visibility=Intent?.GetBooleanExtra("visibility",false)==true;
        Fallback=Intent?.GetBooleanExtra("fallback",false)==true;
        Reflections=Intent?.GetBooleanExtra("reflections",false)==true;
        Lod=Intent?.GetBooleanExtra("lod",false)==true;
        Pace=Intent?.GetBooleanExtra("pace",false)==true;
        Combined=Pace || Intent?.GetBooleanExtra("combined",false)==true;
        base.OnCreate(state);
    }
}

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
        if(MainActivity.Post) return new Window(new PostRun());
        bool combined=MainActivity.Combined;
        // Match full-resolution Rust fixture, including its even-pixel layout on BV8800.
        if(combined) Add3dSettings.RenderScale=1;
        bool polished=MainActivity.Reflections;
        var scene=new SkiaWorld3D {
            ScreenReflections=combined || MainActivity.Weather,
            Margin=combined ? new Thickness(0,0,0,1d/3) : new Thickness(0),
            HorizontalOptions=LayoutOptions.Fill, VerticalOptions=LayoutOptions.Fill,
            Camera=MainActivity.Weather ? WeatherScene.Camera : CombinedScene.Camera,
            SpecializedShaders=MainActivity.Specialized,
            Build=w=>{
                if(MainActivity.Weather)
                {
                    WeatherScene.Build(w);
                    return;
                }

                if(combined)
                {
                    CombinedScene.Build(w);
                    return;
                }
                w.Add(Mesh3D.Cylinder(.94f,.1f),polished ? new(.46f,.49f,.52f) : new(.08f,.24f,.55f),
                    metallic:polished ? .94f : .32f,roughness:polished ? .08f : .5f,coat:.9f,reflection:1);
                w.Add(Mesh3D.Cuboid(.05f,.09f,.72f),new(.95f,.07f,.01f));
                if(MainActivity.Lod)
                {
                    int template=w.Add(Mesh3D.Cuboid(1.4f,.1f,1.4f),new(.7f,.31f,.08f));
                    w.SetVisible(template,false);
                    w.SetDistantLod(0,template,3.2f,4);
                }
            }
        };
        scene.AdaptiveResolution=MainActivity.Adaptive;
        var ready=scene.WarmUpAsync();
        // Capture render-thread callback intervals separately from SurfaceFlinger.
        // Record timestamps only during measurement. Sort and log after last sample.
        var ticks = MainActivity.Pace ? new long[361] : null;
        int gen0=0, gen1=0, gen2=0;
        int frames=0;
        var canvas=new Canvas { RenderingMode=RenderingModeType.Accelerated, Content=scene };
        var weather=MainActivity.Weather ? new WeatherRun(MainActivity.Prepare, text=>Android.Util.Log.Info("WorldSmoke", text)) : null;
        int painted=0, afterFallback=0;
        scene.Frame=(s,t)=>{
            // Vulkan fails while the app runs: the canvas comes back with OpenGL ES and the world has to draw on it
            if(MainActivity.Fallback && painted>60 && s.World!=null && (canvas.CanvasView as Microsoft.Maui.Controls.View)?.Handler?.PlatformView is SkiaGLTexture)
                Volatile.Write(ref afterFallback, (int)s.World.Stats.Batches);
            if(MainActivity.Fallback && ++painted==60)
            {
                MainThread.BeginInvokeOnMainThread(async ()=>{
                    // Invoke actual host fallback without invalidating shared GPU resources.
                    var view=(canvas.CanvasView as Microsoft.Maui.Controls.View)?.Handler?.PlatformView;
                    if(view is not SkiaVulkanTextureView vk) throw new InvalidOperationException("Expected Vulkan");
                    var fail=vk.GetType().GetMethod("Fail",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
                    if(fail==null) throw new MissingMethodException("SkiaVulkanTextureView.Fail");
                    fail.Invoke(vk,["WorldSmoke simulated failure"]);
                    await Task.Delay(1500);
                    var next=(canvas.CanvasView as Microsoft.Maui.Controls.View)?.Handler?.PlatformView;
                    if(next is not SkiaGLTexture) throw new InvalidOperationException($"Expected OpenGL after fallback, got {next?.GetType().Name}");
                    var warm=await scene.WarmUpAsync().WaitAsync(TimeSpan.FromSeconds(20));
                    await Task.Delay(500);
                    if(Volatile.Read(ref afterFallback)==0) throw new InvalidOperationException("World3D draws nothing after fallback");
                    Android.Util.Log.Info("WorldSmoke",$"fallback={next.GetType().Name} {warm} batches={afterFallback}");
                });
            }

            if (weather!=null)
            {
                if (ready.IsCompleted)
                    weather.Frame(s,t);
                else
                    WeatherScene.Place(s.Transforms,t);
                s.Update();
                return;
            }

            if (MainActivity.Adaptive)
            {
                if (ready.IsCompletedSuccessfully && ++frames is 20 or 60 or 120)
                    Android.Util.Log.Info("WorldSmoke", $"adaptive={frames} Hz={Super.RefreshRate} scale={s.CurrentScale} {s.World!.Stats}");
                s.Update();
                return;
            }
            if (MainActivity.Visibility)
            {
                if (ready.IsCompletedSuccessfully)
                {
                    frames++;
                    if (frames == 30) s.VisibilityDistance = .4f;
                    if (frames == 60) s.VisibilityDistance = null;
                    if (frames == 90)
                    {
                        s.World!.SetParent(1,0);
                        s.World.SetVisible(0,false);
                    }
                    if (frames == 120) s.World!.SetParent(1,null);
                    if (frames == 150) s.World!.SetVisible(0,true);
                    if (frames is 110 or 140 or 170)
                        Android.Util.Log.Info("WorldSmoke", $"parent={frames} {s.World!.Stats}");
                    if (frames is 20 or 50 or 80)
                        Android.Util.Log.Info("WorldSmoke", $"visibility={frames} cap={s.VisibilityDistance} {s.World!.Stats}");
                }
                s.Update();
                return;
            }
            if(MainActivity.Lod)
            {
                int step=(frames/90)%5;
                float z=step switch { 1 or 3=>3.6f, 2=>4.4f, _=>2.8f };
                s.Camera=new(new(0,z*.6f,z*.8f),Vector3.Zero,45,.05f,100);
                if(ready.IsCompletedSuccessfully && ++frames%90==45)
                    Android.Util.Log.Info("WorldSmoke",$"lod={step} distance={z} {s.World!.Stats}");
                s.Update();
                return;
            }
            if(combined)
            {
                s.SimulationTime=CombinedScene.Time(frames);
                s.Transforms[1]=CombinedScene.Hand(frames);
                if(ready.IsCompletedSuccessfully && ticks != null && frames >= 90 && frames < 90+ticks.Length)
                {
                    int i=frames-90;
                    if(i==0) {gen0=GC.CollectionCount(0); gen1=GC.CollectionCount(1); gen2=GC.CollectionCount(2);}
                    ticks[i]=System.Diagnostics.Stopwatch.GetTimestamp();
                    if(i==ticks.Length-1)
                    {
                        var counts=(GC.CollectionCount(0)-gen0,GC.CollectionCount(1)-gen1,GC.CollectionCount(2)-gen2);
                        double[] intervals=new double[i];
                        for(int j=0;j<i;j++)
                            intervals[j]=System.Diagnostics.Stopwatch.GetElapsedTime(ticks[j],ticks[j+1]).TotalMilliseconds;
                        Array.Sort(intervals);
                        Android.Util.Log.Info("WorldSmoke",$"callback intervals={i} median={intervals[i/2]:F2} p95={intervals[i*95/100]:F2} max={intervals[i-1]:F2} gc={counts}");
                    }
                }
                if(ready.IsCompletedSuccessfully && ++frames%30==1 && ticks==null)
                    Android.Util.Log.Info("WorldSmoke",$"combined={frames} scale={Add3dSettings.RenderScale} {ready.Result} {s.World!.Stats} size={s.DrawingRect}");
                s.Update();
                return;
            }
            if(MainActivity.Reflections && frames==2) frames=540;
            if(MainActivity.Reflections && frames==1020) frames=2520;
            // Hold one pose during lighting comparison, then resume motion.
            bool compare = frames >= 540 && frames < 5040;
            s.Transforms[1]=Matrix4x4.CreateTranslation(0,compare ? .20f : .10f,.34f)
                * Matrix4x4.CreateRotationY(compare ? 0 : t);
            if(frames is 540 or 810)
                s.World!.SetLighting(new(-1,.8f,.1f), new(3f), new(.22f), new(.09f), new(.1f,.21f,.35f),
                    shadowSize: frames==540 ? 0 : 512, span: 3);
            // Keep geometry and lighting fixed while toggling individual passes.
            if(frames is 1080 or 1320 or 1560 or 1800 or 2040 or 2280 or 2520)
            {
                var world=s.World!;
                world.SetVolumetricFog(frames is 1800 or 2040 or 2280
                    ? new VolumetricFog3D(Density:.34f, Start:0, Distance:8, Scale:1.5f,
                        Color:new(.79f,.68f,.52f), Wind:Vector3.Zero, Divisor:3) : null);
                world.SetPostProcessing(frames switch {
                    1080 => new PostProcessing3D(Saturation:0),
                    1320 => new PostProcessing3D(Bloom:1.3f, Threshold:.55f),
                    1560 => new PostProcessing3D(FocusDistance:2.35f, FocusRange:.10f, BlurPixels:18),
                    2040 or 2280 => new PostProcessing3D(Bloom:.7f,Threshold:.65f,FocusDistance:2.4f,FocusRange:.14f,BlurPixels:8),
                    _ => null
                });
                s.Msaa=frames!=2280;
                Android.Util.Log.Info("WorldSmoke",$"phase={frames}");
            }
            if(frames==2760) s.ScreenReflections=true;
            if(frames==3000)
            {
                s.ScreenReflections=false;
                s.World!.SetShutter(.015f,true);
                s.World.SetObjectMotion(1);
            }
            if(frames>=3000 && frames<3840)
            {
                s.SimulationTime=frames/60f;
                // Pairs at identical poses exercise exposure and camera cuts.
                s.Transforms[1]=Matrix4x4.CreateRotationY(.65f)*
                    Matrix4x4.CreateTranslation(frames%2==0 ? 0 : .025f,.2f,.23f);
                if(frames>=3280 && frames<3560) s.World!.ResetMotionHistory();
                if(frames==3560) s.World!.SetShutter(0);
            }
            if(frames==3840)
            {
                s.SimulationTime=null;
                s.ScreenReflections=true;
                s.World!.SetReceiver(0,true);
                s.World.SetPlane([1],.05f,2);
            }
            if(frames==4080)
            {
                s.ScreenReflections=false;
                s.World!.SetPlane([]);
                s.World.SetReceiver(0,false,1);
                s.World.SetSurface(0,reflection:1);
                s.World.SetProbe([1],new(0,.05f,.52f),2,128,2);
            }
            if(frames==4320) s.World!.SetProbe([1],new(0,.05f,.52f),2,64,6);
            if(frames==4560) s.World!.SetProbe([],Vector3.Zero,2);
            if(frames==4800) s.World!.SetSurface(0);
            if(ready.IsCompletedSuccessfully && s.World.Stats.Batches>0 && ++frames%60==1)
                Android.Util.Log.Info("WorldSmoke",$"frame={frames} {ready.Result} {s.World.Stats} msaa={s.Msaa} size={s.DrawingRect}");
            if(frames==90) s.Msaa=false;
            if(frames==180) s.Msaa=true;
            if(frames==240) MainThread.BeginInvokeOnMainThread(()=>s.Margin=new Thickness(24,60));
            if(frames==420) MainThread.BeginInvokeOnMainThread(()=>s.Margin=new Thickness(0));
            s.Update();
        };
        return new Window(new ContentPage { Content=new Grid { Children={canvas} } });
    }
}

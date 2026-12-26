using System.Windows;
using System.Runtime.InteropServices;
using System.Numerics;
using System.Windows.Threading;
using DrawnUi;
using DrawnUi.Add3d;
using DrawnUi.Draw;
using DrawnUi.Views;
using DrawnUi.Wpf;
using SkiaSharp;

class Program
{
    [DllImport("av_libglesv2.dll", EntryPoint="glGetError")]
    static extern uint Error();

    [STAThread]
    static int Main(string[] args)
    {
        // --picture <file.png> <width> <height> <auto|smaa|msaa|none>: one picture to lay beside Rust's worldcheck
        var picture = args.Length == 5 && args[0] == "--picture" ? args : null;
        // --still: nobody asks for a redraw, the shader warm-up has to finish on its own
        var still = args is ["--still"];
        // --weather [prepare]: a street from dry to rain to night, at once or with PrepareState
        if (args is ["--weather", ..])
            return Weather(args.Length > 1 && args[1] == "prepare");

        var app = new Application();
        Super.UseDrawnUi().Build();
        using var host = new DrawnUiElement { RenderingMode=RenderingModeType.Accelerated };
        var window = new Window { Content=host, Left=-16000, Top=-16000, ShowActivated=false,
            ShowInTaskbar=false, Width=460, Height=320 };
        var scene = new SkiaWorld3D { HorizontalOptions=LayoutOptions.Fill, VerticalOptions=LayoutOptions.Fill };
        scene.Build = picture != null ? CombinedScene.Build : w => {
            w.Add(Mesh3D.Cylinder(.94f,.1f),new(.02f,.045f,.08f),metallic:.32f,coat:.9f);
            w.Add(Mesh3D.Cuboid(.05f,.09f,.72f),new(.95f,.07f,.01f));
        };
        scene.Camera=CombinedScene.Camera;
        host.Canvas.Content=scene;
        scene.MsaaSamples=2;
        var ready=scene.WarmUpAsync();
        int frames=0;
        float initialWidth=0;
        scene.Frame=(s,t)=>{
            if (still)
                return;

            if(picture!=null)
            {
                if(!ready.IsCompletedSuccessfully || frames++>0)
                    return;
                int code=1;
                try
                {
                    TakePicture(s.World,picture);
                    code=0;
                }
                catch(Exception ex)
                {
                    Console.Error.WriteLine(ex);
                }
                window.Dispatcher.BeginInvoke(()=>app.Shutdown(code));
                return;
            }
            s.Transforms[1]=Matrix4x4.CreateTranslation(0,.10f,.34f)*Matrix4x4.CreateRotationY(t);
            if(ready.IsCompletedSuccessfully && s.World.Stats.Batches>0){
                if(++frames==1) {
                    if(s.World.MsaaSamples!=2) throw new Exception("MSAA setting not forwarded");
                    initialWidth=s.DrawingRect.Width;
                    window.Dispatcher.BeginInvoke(()=>window.Width+=80);
                }
                if(frames==8){
                    try {
                        // Test only. Never read pixels in normal presentation.
                        var policy = new Density3D(1.65f, 1_300_000);
                        foreach (var (width,height,dpr,expected) in new[]{
                            (1280,720,1f,1f), (1920,1080,1f,.7918f), (2622,1206,3f,.55f), (2800,1260,3.5f,.47143f)})
                        {
                            float start = s.World.SampleDensityResolution(120,0,width,height,dpr,policy);
                            if(Math.Abs(start-expected)>.001f) throw new Exception($"Incorrect density scale {start}");
                            Console.WriteLine($"Density {width}x{height} at {dpr} => {start}");
                        }
                        foreach (float hz in new[]{60f,90f,120f,144f})
                        {
                            float scale = s.World.SampleResolution(hz,0);
                            for(int i=0;i<16;i++) scale=s.World.SampleResolution(hz,2000f/hz);
                            if(scale!=1) throw new Exception("Unexpected Auto downshift at target");
                            for(int i=0;i<Math.Ceiling(hz/2f);i++) scale=s.World.SampleResolution(hz,2800f/hz);
                            if(scale>=1) throw new Exception("Missing Auto downshift");
                            for(int i=0;i<Math.Ceiling(hz*61f);i++) scale=s.World.SampleResolution(hz,1000f/hz);
                            if(scale!=1) throw new Exception("Missing Auto recovery");
                            Console.WriteLine($"Auto {hz}Hz: target {hz*.5f}, downshift and recovery passed");
                        }
                        s.World.SetParent(1,0);
                        s.World.SetVisible(0,false);
                        s.World.Render(256,256,s.Camera,s.Transforms);
                        if(s.World.Stats.Visible!=0) throw new Exception("Child ignored hidden parent");
                        s.World.SetParent(1,null);
                        s.World.Render(256,256,s.Camera,s.Transforms);
                        if(s.World.Stats.Visible!=1) throw new Exception("Detached child still hidden");
                        s.World.SetVisible(0,true);
                        Console.WriteLine("Parent hidden 0, detached 1");
                        CheckPreparedState(s);
                        s.World.VisibilityDistance = .4f;
                        s.World.Render(256,256,s.Camera,s.Transforms,msaa:true); // no SMAA: its own draws count as batches
                        if (s.World.Stats.Batches != 0) throw new Exception("Visibility cap did not cull distant meshes");
                        s.World.VisibilityDistance = null;
                        s.World.MsaaSamples=4;
                        s.World.Render(256,256,s.Camera,s.Transforms,msaa:true);
                        s.World.MsaaSamples=2;
                        s.World.Render(256,256,s.Camera,s.Transforms,msaa:true);
                        var image=s.World.Render(256,256,s.Camera,s.Transforms);
                        using var bitmap=new SKBitmap(256,256,SKColorType.Rgba8888,SKAlphaType.Opaque);
                        if(!image.IsTextureBacked || !image.ReadPixels(bitmap.Info,bitmap.GetPixels(),bitmap.RowBytes,0,0))
                            throw new Exception("GPU readback failed");
                        var colors=bitmap.Pixels.Distinct().Count();
                        var error=Error();
                        Console.WriteLine($"{ready.Result} {s.World.Stats} colors={colors} width={initialWidth}->{s.DrawingRect.Width} GL={error}");
                        int code=colors>10 && s.DrawingRect.Width>initialWidth && error==0 ? 0 : 1;
                        window.Dispatcher.BeginInvoke(()=>app.Shutdown(code));
                    }catch(Exception ex){
                        Console.Error.WriteLine(ex);
                        window.Dispatcher.BeginInvoke(()=>app.Shutdown(1));
                    }
                }
            }
        };
        var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(30) };
        int ticks=0;
        timer.Tick+=(_,_)=>{
            if(ready.IsFaulted || ++ticks>160){
                Console.Error.WriteLine(ready.Exception?.ToString()??$"Timed out after {frames} frames, {ready.Status}, {scene.DrawingRect}, {host.ActualWidth}, {host.Canvas.RenderingMode}");
                app.Shutdown(1);
            }
            else if (!still)
                scene.Update();
            else if (ready.IsCompletedSuccessfully)
            {
                Console.WriteLine($"Still canvas: {ready.Result}");
                app.Shutdown(0);
            }
        };
        timer.Start();
        return app.Run(window);
    }

    static int Weather(bool prepare)
    {
        var app = new Application();
        Super.UseDrawnUi().Build();
        using var host = new DrawnUiElement { RenderingMode = RenderingModeType.Accelerated };
        var window = new Window
        {
            Content = host,
            Left = -16000,
            Top = -16000,
            ShowActivated = false,
            ShowInTaskbar = false,
            Width = 460,
            Height = 320,
        };
        var scene = new SkiaWorld3D
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            ScreenReflections = true,
            Camera = WeatherScene.Camera,
            Build = WeatherScene.Build,
        };
        host.Canvas.Content = scene;
        var ready = scene.WarmUpAsync();
        var run = new WeatherRun(prepare, text =>
        {
            Console.WriteLine(text);
            if (!text.StartsWith("done"))
                return;

            var code = Error() == 0 ? 0 : 1; // here, while the canvas has its context
            window.Dispatcher.BeginInvoke(() => app.Shutdown(code));
        });
        scene.Frame = (s, t) =>
        {
            if (ready.IsCompletedSuccessfully)
                run.Frame(s, t);
            else
                WeatherScene.Place(s.Transforms, t);
        };
        System.Windows.Media.CompositionTarget.Rendering += (_, _) => scene.Update();
        var limit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        limit.Tick += (_, _) =>
        {
            Console.Error.WriteLine($"Timed out, warm-up {ready.Status} {ready.Exception}");
            app.Shutdown(1);
        };
        limit.Start();
        return app.Run(window);
    }

    /// <summary>PrepareState changes a copy: the drawn world, and what C# knows of it, stay as they were.</summary>
    static void CheckPreparedState(SkiaWorld3D scene)
    {
        var world=scene.World;
        void Change(World3DGl w)
        {
            w.SetVisible(1,false);
            w.OrthoHeight=3;
            w.Smaa=false;
            w.DisabledFeatures=WorldFeatures3D.Bloom;
        }

        SKColor[] Pixels()
        {
            var image=world.Render(256,256,scene.Camera,scene.Transforms);
            using var bitmap=new SKBitmap(256,256,SKColorType.Rgba8888,SKAlphaType.Opaque);
            if(!image.ReadPixels(bitmap.Info,bitmap.GetPixels(),bitmap.RowBytes,0,0))
                throw new Exception("GPU readback failed");
            return bitmap.Pixels;
        }

        var before=Pixels();
        var stopped=false;
        try
        {
            world.PrepareState(w=>w.AddGroup());
        }
        catch(InvalidOperationException e) when(e.Message.Contains("PrepareState"))
        {
            stopped=true;
        }

        if(!stopped) throw new Exception("PrepareState let an object in");
        using(var state=world.PrepareState(Change))
        {
            if(world.OrthoHeight!=null || world.Smaa!=null || world.DisabledFeatures!=WorldFeatures3D.None)
                throw new Exception("PrepareState changed the live world's settings");
            if(!Pixels().SequenceEqual(before)) throw new Exception("PrepareState changed the live picture");
            for(var i=0; !world.IsStateReady(state); i++)
            {
                if(i==600) throw new Exception("The prepared state never got ready");
                Pixels();
                Thread.Sleep(5);
            }
        }

        Change(world);
        if(Pixels().SequenceEqual(before)) throw new Exception("The same change on the live world did nothing");
        world.SetVisible(1,true);
        world.OrthoHeight=null;
        world.Smaa=null;
        world.DisabledFeatures=WorldFeatures3D.None;
        if(!Pixels().SequenceEqual(before)) throw new Exception("The live world did not come back");
        Console.WriteLine("Prepared state: live picture and settings unchanged");
    }

    /// <summary>Frame 120 of the combined scene at a fixed size, all frames before it drawn too (motion blur).</summary>
    static void TakePicture(World3DGl world, string[] args)
    {
        int width=int.Parse(args[2]), height=int.Parse(args[3]);
        world.Smaa=args[4] is "auto" or "msaa" ? null : args[4]=="smaa"; // auto, msaa: the app says nothing about SMAA, so there is none
        world.MsaaSamples=4;
        SKImage image=null;
        for(int i=0;i<=120;i++)
            image=world.Render(width,height,CombinedScene.Camera,[Matrix4x4.Identity,CombinedScene.Hand(i)],
                CombinedScene.Time(i),args[4]=="msaa",screenReflections:true);

        using var bitmap=new SKBitmap(width,height,SKColorType.Rgba8888,SKAlphaType.Opaque);
        if(!image.ReadPixels(bitmap.Info,bitmap.GetPixels(),bitmap.RowBytes,0,0))
            throw new Exception("GPU readback failed");
        using var file=System.IO.File.Create(args[1]);
        bitmap.Encode(file,SKEncodedImageFormat.Png,100);
        Console.WriteLine($"{args[4]} {width}x{height} {world.Stats} GL={Error()}");
    }
}

#if WORLD_BRIDGE
using System.Numerics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Add3d;

[Collection("Post GL")]
public class WorldBridgeTests
{
    [System.Runtime.InteropServices.DllImport("opengl32.dll")]
    static extern void glFinish();

    [Fact]
    public void World_draws_instanced_bezel_and_survives_resize()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings {
            StartVisible = false, StartFocused = false, ClientSize = new(512,512),
            API = ContextAPI.OpenGL, APIVersion = new Version(3,3), Profile = ContextProfile.Core });
        window.MakeCurrent();
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);
        var camera = new Camera3D(new Vector3(.3f,1.8f,2.2f),Vector3.Zero,45,.05f,100);
        Assert.Equal(0,world.Add(Mesh3D.Cylinder(.94f,.08f),new(.02f,.045f,.08f),metallic:.32f,coat:.9f));
        Assert.Equal(1,world.Add(Mesh3D.Cuboid(.04f,.09f,.16f),new(.95f,.64f,.32f),12,.7f,.24f));
        Assert.Equal(13,world.Add(Mesh3D.Cuboid(.05f,.05f,.72f),new(.95f,.07f,.01f)));
        Matrix4x4[] transforms = new Matrix4x4[14];
        transforms[0]=Matrix4x4.Identity;
        for (int i=0;i<12;i++) transforms[i+1]=Matrix4x4.CreateTranslation(0,.06f,.8f)*Matrix4x4.CreateRotationY(i*MathF.PI/6);
        transforms[13]=Matrix4x4.CreateTranslation(0,.13f,.34f);
        byte[] Read(int size)
        {
            var image = world.Render(size,size,camera,transforms);
            Assert.True(image.IsTextureBacked);
            using var bitmap = new SKBitmap(size,size,SKColorType.Rgba8888,SKAlphaType.Opaque);
            Assert.True(image.ReadPixels(bitmap.Info,bitmap.GetPixels(),bitmap.RowBytes,0,0));
            return bitmap.Bytes;
        }
        var first=Read(256);
        Assert.True(first.Distinct().Count()>10);
        transforms[13]*=Matrix4x4.CreateRotationY(1.5f);
        Assert.False(first.SequenceEqual(Read(256)));
        Assert.Equal(128*128*4,Read(128).Length);
        transforms[13]=Matrix4x4.CreateTranslation(0,.13f,.34f);
        Assert.True(first.SequenceEqual(Read(256)));
        Assert.Throws<ArgumentException>(()=>world.Render(256,256,camera,transforms.AsSpan(0,2)));
        if (Environment.GetEnvironmentVariable("WORLD3D_TIMINGS") is {Length:>0} file)
        {
            const int n = 300;
            var times = new double[n];
            void Frame(int i)
            {
                transforms[13] = Matrix4x4.CreateTranslation(0,.13f,.34f)*Matrix4x4.CreateRotationY(.01f*i);
                world.Render(1280,720,camera,transforms,i/60f,false);
            }
            for(int i=0;i<60;i++) Frame(i);
            glFinish();
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<n;i++)
            {
                var t = System.Diagnostics.Stopwatch.GetTimestamp();
                Frame(i);
                times[i] = System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMicroseconds;
            }
            glFinish();
            long bytes = GC.GetAllocatedBytesForCurrentThread()-before;
            var total = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Array.Sort(times);
            File.WriteAllText(file,FormattableString.Invariant($"14 objects 1280x720 no MSAA, {n} frames, {total/n:F4} ms/frame incl final GPU drain, submission median {times[n/2]:F2} us, p95 {times[n*95/100]:F2} us, managed allocations {bytes} B total"));
        }
        int floor = world.Add(Mesh3D.Cuboid(8,.1f,8),new(.25f),roughness:.16f,reflection:.9f);
        Assert.Throws<ArgumentException>(() => world.SetWetness(floor,.8f));
        var texture = Texture3D.Decode(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"fixtures","leather.jpg")));
        world.SetMap(floor,World3DGl.Map.Wear,texture);
        world.SetWetness(floor,.85f);
        world.SetReceiver(floor,true);
        world.SetReceiver(0,false,.8f);
        world.SetLighting(new(.4f,1,.4f),Vector3.One,new(.52f),new(.2f),new(.1f),512,6,
            density:.025f,shaftStrength:.25f,shaftSamples:3);
        world.SetPlane([0,1,13],-.25f);
        world.SetProbe([1,2,3,13],Vector3.Zero,6,64,2);
        Assert.Throws<ArgumentException>(()=>world.SetPlane([1000]));
        Matrix4x4[] scene = [..transforms, Matrix4x4.CreateTranslation(0,-.3f,0)];
        world.Render(480,320,camera,scene,screenReflections:true);
        var stats = world.Stats;
        world.SetShutter(.012f,true);
        world.SetObjectMotion(13);
        world.SetPostProcessing(new PostProcessing3D(Bloom:.35f,Threshold:.7f,FocusDistance:2.55f,FocusRange:.25f,BlurPixels:4));
        world.SetVolumetricFog(new VolumetricFog3D(Density:.04f,Start:0,Distance:8,Scale:2,Divisor:3));
        var timer=System.Diagnostics.Stopwatch.StartNew();
        WorldShaderWarmup progress;
        do {
            progress=world.PollShaderWarmup(screenReflections:true);
            Assert.True(timer.Elapsed.TotalSeconds<30,progress.ToString());
            if(!progress.Complete) Thread.Sleep(1);
        } while(!progress.Complete);
        Assert.Equal(progress.Total,progress.Ready);
        for(int i=0;i<3;i++)
        {
            scene[13]=transforms[13]*Matrix4x4.CreateRotationY(i*.08f);
            Assert.True(world.Render(480,320,camera,scene,i/60f,true,true).IsTextureBacked);
        }
        world.ResetMotionHistory();
        world.SetShutter(0);
        world.SetObjectMotion(13,false);
        world.SetPostProcessing(null);
        world.SetVolumetricFog(null);
        Assert.True(stats.ShadowBatches>0 && stats.PlanarBatches>0 && stats.ScreenBatches>0,stats.ToString());
        Assert.True(stats.ProbeFaces>0 && stats.ProbeBatches>0,stats.ToString());
        world.SetMap(floor,World3DGl.Map.Wear,texture);
        world.SetWetness(floor,0);
        world.SetPlane([]);
        world.SetProbe([],Vector3.Zero,0);
        world.Render(480,320,camera,scene,screenReflections:true);
        Assert.Equal(0UL,world.Stats.PlanarBatches);
        Assert.Equal(0UL,world.Stats.ProbeFaces);
        for(int i=1;i<scene.Length;i++) world.SetVisible(i,false);
        Assert.Throws<ArgumentOutOfRangeException>(()=>world.SetVisible(scene.Length,false));
        Assert.Throws<ArgumentOutOfRangeException>(()=>world.SetDistantLod(0,0,3,4));
        Assert.Throws<ArgumentException>(()=>world.SetDistantLod(0,1,4,3));
        world.SetDistantLod(0,1,3.2f,4);
        ulong Dial(float distance)
        {
            var view=new Camera3D(new(0,.6f*distance,.8f*distance),Vector3.Zero,45,.05f,100);
            world.Render(256,256,view,scene);
            Assert.Equal(1UL,world.Stats.Visible);
            return world.Stats.Triangles;
        }
        ulong full=Dial(2.8f);
        Assert.True(full>12);
        Assert.Equal(full,Dial(3.6f));
        Assert.Equal(12UL,Dial(4.4f));
        Assert.Equal(12UL,Dial(3.6f));
        Assert.Equal(full,Dial(2.8f));
        world.ClearDistantLod(0);
        Assert.Equal(full,Dial(4.4f));
        world.Dispose();
        Assert.Throws<ObjectDisposedException>(()=>world.Render(256,256,camera,transforms));
    }
}
#endif

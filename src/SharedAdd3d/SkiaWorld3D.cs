#if OPENTK || BROWSER || WPF || WINDOWS || WORLD3D_METAL || ANDROID
#nullable enable
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using DrawnUi.Draw;
using SkiaSharp;

namespace DrawnUi.Add3d;

/// <summary>World3D hosted in accelerated DrawnUI canvas. Link native World3D before use.
/// Build runs on canvas render thread. Frame updates transforms in registration order before drawing.</summary>
public class SkiaWorld3D : SkiaControl
{
    public Action<World3DGl>? Build { get; set; }
#if ANDROID || IOS || MACCATALYST || (WINDOWS && !OPENTK && !WPF)
    public new Action<SkiaWorld3D, float>? Frame { get; set; }
#else
    public Action<SkiaWorld3D, float>? Frame { get; set; }
#endif
    public Camera3D Camera { get; set; } = new(new(0,0,6), Vector3.Zero, 50, .05f, 500);
    public Matrix4x4[] Transforms { get; private set; } = [];
    /// <summary>Optional simulation clock in seconds, shared by movement and motion blur.</summary>
    public float? SimulationTime { get; set; }
    public bool Msaa { get; set; } = true;
    public bool ScreenReflections { get; set; }
    public World3DGl? World { get; private set; }
#if WORLD3D_METAL && !IOS && !MACCATALYST
    internal GRMtlBackendContext? MetalBackend { get; set; }
#endif
    GRContext? context;
    long start;
    TaskCompletionSource<WorldShaderWarmup>? pending;
    IProgress<WorldShaderWarmup>? observer;
    CancellationTokenRegistration cancellation;

    /// <summary>Call on UI thread before first frame. Keep control visible under splash.
    /// Each paint advances preparation on owning renderer. Concurrent calls share first request.</summary>
    public Task<WorldShaderWarmup> WarmUpAsync(IProgress<WorldShaderWarmup>? progress=null, CancellationToken token=default)
    {
        if(token.IsCancellationRequested)return Task.FromCanceled<WorldShaderWarmup>(token);
        if(pending!=null)return pending.Task;
        var job=new TaskCompletionSource<WorldShaderWarmup>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending=job;
        observer=progress;
        cancellation=token.Register(()=>job.TrySetCanceled(token));
        Update();
        return job.Task;
    }

    void ClearWarmup()
    {
        cancellation.Dispose();
        pending=null;
        observer=null;
    }

    bool Prepared(World3DGl world)
    {
        var job=pending;
        if(job==null)return true;
        if(job.Task.IsCanceled){
            ClearWarmup();
            world.CancelShaderWarmup();
            return true;
        }
        var (width,height) = Add3dSettings.Scaled((int)MathF.Round(DrawingRect.Width),(int)MathF.Round(DrawingRect.Height));
        var status=world.PollShaderWarmup(width,height,Camera,Transforms,SimulationTime??0,Msaa,ScreenReflections);
        observer?.Report(status);
        if(!status.Complete){Update();return false;}
        ClearWarmup();
        job.TrySetResult(status);
        return true;
    }

    protected override void Paint(DrawingContext ctx)
    {
        try { PaintWorld(ctx); }
        catch(Exception error){
            pending?.TrySetException(error);
            ClearWarmup();
            throw;
        }
    }

    void PaintWorld(DrawingContext ctx)
    {
        base.Paint(ctx);
        var d = ctx.Destination;
        int w = (int)MathF.Round(d.Width), h = (int)MathF.Round(d.Height);
        var gr = Superview?.GetGRContext();
        if (gr == null) return;
        var image = RenderWorld(gr, w, h, ctx.Context.FrameTimeNanos);
        if (image != null) Renderer3D.Show(ctx.Context.Canvas,image,d.Left,d.Top,w,h);
    }

    internal SKImage? RenderWorld(GRContext gr, int w, int h, long frameTimeNanos)
    {
        if (w <= 0 || h <= 0 || Build == null) return null;
#if ANDROID
        if ((Superview?.CanvasView as Microsoft.Maui.Controls.View)?.Handler?.PlatformView is not DrawnUi.Views.SkiaVulkanTextureView view)
            throw new PlatformNotSupportedException("World3D requires accelerated Vulkan canvas on Android.");
        if (World == null || gr != context || !World.Owns(view))
#else
        if (World == null || gr != context)
#endif
        {
            World?.Abandon();
            World = null;
#if ANDROID
            var next = new World3DGl(view);
#elif IOS || MACCATALYST
            if ((Superview?.CanvasView as Microsoft.Maui.Controls.View)?.Handler?.PlatformView
                is not DrawnUi.Views.SKMetalViewRetained metal || metal.Device == null || metal.Queue == null) return null;
            var next = new World3DGl(gr, metal.Device.Handle, metal.Queue.Handle);
#elif WORLD3D_METAL
            if (MetalBackend == null) return null;
            var next = new World3DGl(gr, MetalBackend.DeviceHandle, MetalBackend.QueueHandle);
#else
            var next = new World3DGl(gr);
#endif
            try
            {
                Build(next);
                Transforms = new Matrix4x4[next.Count];
                Array.Fill(Transforms, Matrix4x4.Identity);
            }
            catch { next.Dispose(); throw; }
            World = next;
            context = gr;
            start = frameTimeNanos;
        }
        float seconds = (frameTimeNanos - start) * 1e-9f;
        Frame?.Invoke(this, seconds);
        if(!Prepared(World))return null;
        var (rw,rh) = Add3dSettings.Scaled(w,h);
        return World.Render(rw,rh,Camera,Transforms,SimulationTime??seconds,Msaa,ScreenReflections);
    }

    DrawnUi.Views.DrawnView? watched;
    public override void SuperViewChanged()
    {
        base.SuperViewChanged();
        if (watched != null) watched.PropertyChanged -= CanvasChanged;
        watched = Superview;
        if (watched != null) watched.PropertyChanged += CanvasChanged;
    }

    void CanvasChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DrawnUi.Views.DrawnView.CanvasView) && watched?.CanvasView == null)
            Release();
    }

    void Release()
    {
        pending?.TrySetCanceled();
        ClearWarmup();
        if (context?.IsAbandoned == true) World?.Abandon();
        else World?.Dispose();
        context = null;
        World = null;
    }

    public override void OnDisposing()
    {
        if (watched != null) watched.PropertyChanged -= CanvasChanged;
        watched = null;
        Release();
        base.OnDisposing();
    }
}
#endif

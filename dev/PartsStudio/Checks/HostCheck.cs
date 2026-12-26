using System.IO;
using DrawnUi.Add3d;
namespace PartsStudio;

// Invoke from host update tick, never while Build is running.
internal sealed class HostCheck(Action<SkiaWorld3D> mount, Action close)
{
    readonly string log = Path.Combine(AppContext.BaseDirectory,"host-check.txt");
    Product? current;
    string? rejection;
    int stage, ticks;
    long last, triangles;
    readonly object gate=new();
    void Report(string result){ lock(gate) File.AppendAllText(log,result+Environment.NewLine); }

    void Load(Product product)
    {
        current=product;
        product.Error=message=>rejection=message;
        Interlocked.Exchange(ref triangles,0);
        // Stats requires current graphics context. Read last submission on render thread.
        var frame=product.View.Frame!;
        product.View.Frame=(view,time)=>{
            frame(view,time);
            if(current==product) Interlocked.Exchange(ref triangles,checked((long)view.World!.Stats.Triangles));
        };
        mount(product.View);
        if(Environment.GetEnvironmentVariable("STUDIO_WARMUP")!="0") _ = product.View.WarmUpAsync().ContinueWith(t=>Report("Warm-up "+t.Status+" "+t.Exception?.GetBaseException().Message));
        Report("Mounted "+product.Name);
    }

    public void Tick()
    {
        long now=Environment.TickCount64;
        if(now-last<80)return;
        last=now;
        if(++ticks>250) {Report("Timeout at "+stage);close();return;}
        if(current==null) {
            File.WriteAllText(log,"");
            Load(Samples.Open(true));return;
        }
        var item=current;
        item.View.Update(); if(ticks==20 || ticks==70) Report($"View {item.View.DrawingRect} world {item.View.World!=null} parts {item.Parts.Length} tri {Interlocked.Read(ref triangles)}");
        if(stage==4) {
            if(rejection==null)return;
            if(!rejection.Contains("opaque"))throw new InvalidDataException(rejection);
            Report("Rejected "+rejection);
            Load(Samples.Open(false));stage++;return;
        }
        if(Interlocked.Read(ref triangles)<=0 || item.Parts.Length==0)return;
        if(stage is 0 or 2 or 5) {
            if(item.Parts.Length!=(stage==0?9:1))throw new InvalidDataException("Unexpected part count");
            var r=item.View.DrawingRect;
            if(r.Width<=0||r.Height<=0)return;
            item.Pick(.5f,.5f,(float)(r.Width/r.Height));stage++;return;
        }
        if(item.Selected<0)return;
        Report($"{item.Name}: {item.Parts.First(x=>x.Index==item.Selected).Material}, triangles {Interlocked.Read(ref triangles)}");
        if(stage==1) {Load(Samples.Open(false));stage++;}
        else if(stage==3) {
            using var s=typeof(HostCheck).Assembly.GetManifestResourceStream("rejected.glb")!;
            using var bytes=new MemoryStream();
            s.CopyTo(bytes);
            Load(new Product("transparent fixture",bytes.ToArray()));stage++;
        } else if(stage==6) {stage++;Report("PASS");close();}
    }
}
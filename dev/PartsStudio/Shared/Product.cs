using System.IO;
using DrawnUi.Views;
using DrawnUi.Add3d;
using DrawnUi.Draw;
using System.Numerics;
using static System.Numerics.Matrix4x4;

namespace PartsStudio;

internal sealed class Product
{
    public readonly string Name;
    public readonly bool Catalog;
    public readonly Inspection Bounds;
    public readonly SkiaWorld3D View;
    public readonly byte[] Data;
    public ImportedPart3D[] Parts {get; private set;} = [];
    public IReadOnlyList<string> Warnings {get;private set;} = [];
    public int Selected {get;private set;} = -1;
    public float Angle {get;private set;}
    public float Zoom {get; private set;} = 1;
    public bool Warm {get;private set;}
    public string Price => Warm ? "$350" : "$325";
    public string Summary => $"{Parts.Length} parts · {Data.Length/1024:N0} KiB · {Bounds.TextureBytes/1048576.0:0.#} MiB RGBA";
    public string Size {
        get { var size=Bounds.Max-Bounds.Min; return $"{size.X:G3} × {size.Y:G3} × {size.Z:G3} model units"; }
    }
    public Action? Changed { get; set; }
    public Action<string>? Error;
    private ImportedModel3D model=null!;
    private int floor;
    private bool dirty=true, notify;
    private (float x,float y,float aspect)? pending;
    private float aspect=1;

    public Product(string name, byte[] data, bool catalog=false)
    {
        Name=name; Data=data; Catalog=catalog; Bounds=Inspection.Read(data);
        Angle=catalog?-18:0;
        View=new SkiaWorld3D {
            HorizontalOptions=LayoutOptions.Fill, VerticalOptions=LayoutOptions.Fill,
            Camera=new(new(0,1.7f,7.1f),Vector3.Zero,34,.05f,50),
            Build=Build, Frame=Frame
        };
    }

    void Build(World3DGl w)
    {
        try { model=w.ImportGlb(Data); }
        catch(InvalidDataException ex) {
            // Report to host, which remounts previous accepted product outside render callback.
            Error?.Invoke(ex.Message);
            w.Add(Mesh3D.Cuboid(.01f,.01f,.01f), new(.85f,.9f,.93f));
            return;
        }
        Parts=model.Parts.Where(p=>p.Material!=null).ToArray();
        Warnings=model.Warnings;
        floor=w.Add(Mesh3D.Cuboid(140,.1f,140),new(.53f,.61f,.67f));
        w.SetLighting(Vector3.Normalize(new Vector3(-.5f,1,.75f)),new(2.4f),new(.88f,.95f,1),new(.47f),new(.85f,.9f,.93f),1024,7);
        dirty=notify=true;
    }

    public void Resize(float ratio)
    {
        if(float.IsFinite(ratio) && ratio>0 && aspect!=ratio){ aspect=ratio; View.Update(); }
    }
    public void Pick(float x,float y,float ratio)
    {
        Resize(ratio); pending=(x,y,aspect); View.Update();
    }
    public void Select(int slot) { Selected=slot;dirty=true;View.Update(); }
    public void Turn(float degrees) { Angle=degrees;View.Update(); }
    public void Magnify(float scale) { Zoom=Math.Clamp(scale,.55f,2.5f);View.Update(); }
    public void Finish(bool warm) { Warm=warm;dirty=true;View.Update(); }
    void Frame(SkiaWorld3D v,float time)
    {
        if(model==null)return;
        var world=v.World!;
        var size=Bounds.Max-Bounds.Min;
        float scale=3.7f/size.Length()*MathF.Min(1,aspect)*Zoom;
        v.Transforms[model.Root]=CreateTranslation(-(Bounds.Min+size*.5f))*CreateScale(scale)*CreateRotationY(Angle*MathF.PI/180);
        v.Transforms[floor]=CreateTranslation(0,-size.Y*.5f*scale-.055f,0);
        if(pending is {} p) {
            pending=null;
            var hit=world.Pick(p.x,p.y,p.aspect);
            Selected=Parts.FirstOrDefault(part=>part.Index==hit?.Index)?.Index??-1;
            dirty=notify=true;
        }
        if(dirty) {
            foreach(var part in Parts) {
                var tint=Warm && (!Catalog||part.Material=="Satin") ? new Vector4(1.25f,.76f,.32f,1) : Vector4.One;
                if(part.Index==Selected)tint*=new Vector4(2.5f,1.7f,.5f,1);
                else if(Selected>=0)tint*=new Vector4(.65f,.68f,.74f,1);
                world.SetTint(part.Index,tint);
            }
            dirty=false;
        }
        if(notify){notify=false; Changed?.Invoke();}
    }
}
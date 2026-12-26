using static System.MathF;
using System.Numerics;
namespace Atelier;

internal static partial class Watch
{
    internal static readonly Color Gold=Color.FromRgb(232,180,122), Ink=Color.FromRgb(19,39,49),
        Slate=Color.FromRgb(93,106,114), Black=Color.FromRgb(9,15,21), Ivory=Color.FromRgb(246,240,221),
        Orange=Color.FromRgb(255,82,24), Steel=Color.FromRgb(164,176,186);
    internal static byte[] Asset(string file)
    {
        using var s=typeof(Watch).Assembly.GetManifestResourceStream("Atelier."+file)
            ?? throw new InvalidOperationException(file);
        using var bytes=new MemoryStream();
        s.CopyTo(bytes);
        return bytes.ToArray();
    }

    // Dial artwork stays sharp in macro mode. Register centers match 3D hand pivots.
    internal static Texture3D Dial()
    {
        using var b=new SKBitmap(1536,1536);
        using var c=new SKCanvas(b);
        using var p=new SKPaint { IsAntialias=true };
        using var type=SKTypeface.FromData(SKData.CreateCopy(Asset("OpenSans-Semibold.ttf")));
        SKColor ink=new(19,39,49), ivory=new(246,240,221), gold=new(232,180,122), slate=new(93,106,114);
        c.Clear(ink); c.Translate(768,768); c.Scale(1536*1.18f/(1024*1.714f)); c.Translate(-512,-512);
        void Text(string s,float x,float y,float size,SKColor color)
        {
            using var font=new SKFont(type,size);
            p.Style=SKPaintStyle.Fill;p.Color=color;
            c.DrawText(s,x,y,SKTextAlign.Center,font,p);
        }
        void Marks(float x,float y,int count,float outer,float longR,float shortR)
        {
            for(int i=0;i<count;i++){
                var (sn,cs)=SinCos(i*Tau/count);
                bool major=i%(count==240?4:5)==0;
                float r=major?longR:shortR;
                p.Color=major||count==60?ivory:slate;
                p.StrokeWidth=count==60?(major?4:2):(major?2.6f:1.5f);
                c.DrawLine(x+sn*r,y+cs*r,x+sn*outer,y+cs*outer,p);
            }
        }
        Marks(512,512,240,731,713,722);
        Text("A T E L I E R",512,146,51,ivory);
        Text("AUTOMATIC",512,196,25,gold);
        foreach(var (x,y,n) in new[]{(225,510,30),(799,510,12),(512,792,60)}){
            foreach(var (r,col) in new[]{(180,gold),(176,new SKColor(9,15,21)),(164,slate),(161,ink)}){
                p.Color=col;c.DrawCircle(x,y,r,p);
            }
            p.Style=SKPaintStyle.Stroke;p.StrokeWidth=1.6f;p.Color=new SKColor(39,59,68);
            for(int i=0;i<24;i++) c.DrawCircle(x,y,7+i*5,p);
            Marks(x,y,60,156,135,148);
            for(int i=1;i<=4;i++) {
                var (sn,cs)=SinCos(i*Tau/4);
                Text((i*n/4).ToString(),x+sn*99,y-cs*99+13,34,ivory);
            }
        }
        using var image=SKImage.FromBitmap(b);
        return Texture3D.FromImage(image);
    }
    internal static Model3D Body()=>new Model3D().Part("body",Mesh3D.Lathe([
        (0,-.19f),(.91f,-.19f),(.98f,-.15f),(1,-.11f),(1,.08f),(.97f,.11f),
        (.875f,.11f),(.852f,.084f),(.852f,-.12f),(0,-.12f)],128),Gold).Turned(90,0,0).Surface(1,.26f);
    internal static Model3D Rim()=>new Model3D().Part("rim",Mesh3D.Lathe([
        (.86f,0),(.97f,0),(.99f,.02f),(.99f,.07f),(.95f,.1f),(.87f,.1f),(.85f,.08f),(.85f,0),(.86f,0)],160),Gold)
        .Turned(90,0,0).Surface(1,.18f);
    internal static Model3D Face()
    {
        using var path=new SKPath();path.AddCircle(0,0,857);
        var m=new Model3D().Part("chapter",Mesh3D.Cylinder(.855f,.035f),Ink).Turned(90,0,0).At(0,0,.13f).Surface(0,.52f)
            .Part("face",Mesh3D.Extrude(path,5),Color.FromRgb(255,255,255)).Scaled(.001f,.001f,.001f).At(0,0,.15f).Surface(0,.52f);
        for(int i=0;i<60;i++){
            var major=i%5==0;
            var (w,h,r)=major?(.041f,.134f,.747f):(.009f,.045f,.795f);
            var (x,y)=SinCos(i*Tau/60);
            m.Part($"index{i}",Mesh3D.Cuboid(w,h,.018f),major?Gold:Ivory).At(x*r,y*r,.157f).Turned(0,0,-6*i).Surface(major?.87f:0,.24f);
            if(major)m.Part($"lume{i}",Mesh3D.Cuboid(.023f,.094f,.004f),Ivory).At(x*r,y*r,.169f).Turned(0,0,-6*i).Emissive(Ivory,.23f);
        }
        foreach(var (x,y,a) in new[]{(-.331f,0,36f),(.331f,0,-65f)}){
            var (sn,cs)=SinCos(a*PI/180);
            m.Part("pivot"+a,Mesh3D.Cylinder(.019f,.012f),Gold).At(x,y,.163f).Turned(90,0,0)
             .Part("pointer"+a,Mesh3D.Cuboid(.011f,.15f,.009f),Orange).At(x-sn*.055f,y+cs*.055f,.171f).Turned(0,0,a);
        }
        return m;
    }
    internal static Model3D Hand(string id,float length,float width,bool accent=false)
    {
        Color c=accent?Orange:Gold;
        var m=new Model3D().Part(id,Mesh3D.Sphere(id=="sub"?.012f:.032f),c)
            .Part(id+"-blade",Mesh3D.Cuboid(width,length+(id=="sub"?.04f:.13f),.012f),c)
            .At(0,length/2-(id=="sub"?.02f:.065f),0).Surface(.6f,.24f);
        if(!accent)m.Part(id+"-inlay",Mesh3D.Cuboid(width*.53f,length-.13f,.004f),Ivory)
            .At(0,length/2+.035f,.009f).Emissive(Ivory,.28f);
        return m;
    }
    internal static Model3D Crystal()
    {
        Mesh3D Dome(bool top)=>Mesh3D.LatheSmooth(Enumerable.Range(0,37).Select(i=>{
            float t=(top?36-i:i)/36f; return (.859f*t,.066f*(1-t*t)+(top?.036f:0));
        }).ToArray(),192);
        return new Model3D().Part("underside",Dome(false),Color.FromRgba(255,255,255,7)).Surface(0,.025f)
            .Part("sapphire",Dome(true),Color.FromRgba(255,255,255,22)).Surface(0,.025f)
            .Part("edge",Mesh3D.Lathe([(.859f,0),(.864f,.002f),(.867f,.006f),(.867f,.028f),(.865f,.033f),(.859f,.036f)],192),
                Color.FromRgba(224,235,240,115)).Surface(0,.085f);
    }
}

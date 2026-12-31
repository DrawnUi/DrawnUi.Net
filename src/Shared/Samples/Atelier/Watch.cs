using static System.MathF;
using System.Numerics;
namespace Atelier;

internal static partial class Watch
{
    internal static readonly Color Gold=Color.FromRgb(232,180,122), Ink=Color.FromRgb(19,39,49),
        Slate=Color.FromRgb(93,106,114), Black=Color.FromRgb(9,15,21), Ivory=Color.FromRgb(246,240,221),
        Orange=Color.FromRgb(255,82,24), Steel=Color.FromRgb(164,176,186),
        Dial=Color.FromRgb(22,50,74), Register=Color.FromRgb(18,40,58);
    internal static byte[] Asset(string file)
    {
        using var s=typeof(Watch).Assembly.GetManifestResourceStream("Atelier."+file)
            ?? throw new InvalidOperationException(file);
        using var bytes=new MemoryStream();
        s.CopyTo(bytes);
        return bytes.ToArray();
    }

    // Dial design units: 1024 across, center 512, y down. Paths below hold thousandths of a case radius.
    const float Unit=1.18f/1.024f;

    internal static readonly (string Name,float X,float Y,int Turn,float Angle)[] Registers=
    [
        ("left",225,512,30,36), ("right",799,512,12,-65), ("low",512,792.4f,60,0)
    ];

    /// <summary>A flat path pushed <paramref name="height"/> thousandths out of the dial at z, where the path says.</summary>
    static Model3D Raise(this Model3D m,string name,SKPath path,float z,float height,Color color,float metal,float rough)
    {
        var b=path.Bounds;
        return m.Part(name,Mesh3D.Extrude(path,height),color).Scaled(.001f,.001f,.001f)
            .At(b.MidX*.001f,-b.MidY*.001f,z).Surface(metal,rough);
    }

    /// <summary>
    /// A bar cut from solid metal: straight walls, then a facet all around, then a flat top. The outline is convex and
    /// counter-clockwise; every face keeps its own flat normal, so each catches the light at its own moment.
    /// </summary>
    static Mesh3D Facet(float walls,float rise,float inset,params Vector2[] outline)
    {
        int n=outline.Length;
        var top=new Vector2[n];
        for(int i=0;i<n;i++){
            var a=Vector2.Normalize(outline[i]-outline[(i+n-1)%n]);
            var b=Vector2.Normalize(outline[(i+1)%n]-outline[i]);
            Vector2 na=new(-a.Y,a.X),nb=new(-b.Y,b.X);
            top[i]=outline[i]+(na+nb)*(inset/(1+Vector2.Dot(na,nb)));
        }
        List<Vector3> points=[],normals=[];
        List<uint> indices=[];
        void Face(params Vector3[] p)
        {
            var normal=Vector3.Normalize(Vector3.Cross(p[1]-p[0],p[2]-p[0]));
            var at=(uint)points.Count;
            foreach(var v in p){points.Add(v);normals.Add(normal);}
            for(uint i=2;i<p.Length;i++)indices.AddRange([at,at+i-1,at+i]);
        }
        Vector3 At(Vector2 p,float z)=>new(p,z);
        for(int i=0;i<n;i++){
            int k=(i+1)%n;
            Face(At(outline[i],0),At(outline[k],0),At(outline[k],walls),At(outline[i],walls));
            Face(At(outline[i],walls),At(outline[k],walls),At(top[k],walls+rise),At(top[i],walls+rise));
        }
        Face(top.Select(p=>At(p,walls+rise)).ToArray());
        return Mesh3D.FromIndexed(points.ToArray(),normals.ToArray(),indices.ToArray());
    }

    static Vector2[] Box(float w,float h)=>[new(-w/2,-h/2),new(w/2,-h/2),new(w/2,h/2),new(-w/2,h/2)];

    /// <summary>The print stands on the dial as pad-printed ink does: real relief, sharp at any distance.</summary>
    static void Print(Model3D m)
    {
        using var data=SKData.CreateCopy(Asset("OpenSans-Semibold.ttf"));
        using var type=SKTypeface.FromData(data);
        SKPath white=new(),gold=new(),fine=new(),small=new();
        void Text(SKPath to,string s,float x,float y,float size)
        {
            using var font=new SKFont(type,size*Unit);
            using var path=font.GetTextPath(s,new SKPoint((x-512)*Unit-font.MeasureText(s)/2,(y-512)*Unit));
            to.AddPath(path);
        }
        void Marks(SKPath to,float x,float y,int count,int skip,float inner,float outer,float width)
        {
            for(int i=0;i<count;i++){
                if(skip>0&&i%skip==0)continue;
                var (sn,cs)=SinCos(i*Tau/count);
                SKPoint P(float r,float side)=>new((x-512+sn*r+cs*side)*Unit,(y-512-cs*r+sn*side)*Unit);
                to.MoveTo(P(inner,-width/2));to.LineTo(P(outer,-width/2));
                to.LineTo(P(outer,width/2));to.LineTo(P(inner,width/2));to.Close();
            }
        }
        Text(white,"A T E L I E R",512,146+38,51);
        Text(gold,"AUTOMATIC",512,196+38,25);
        Marks(fine,512,512,240,4,712,730,2.2f);
        foreach(var (_,x,y,n,_) in Registers){
            Marks(small,x,y,12,0,136,155,4.2f);
            Marks(small,x,y,60,5,146,155,2);
            for(int i=1;i<=4;i++){
                var (sn,cs)=SinCos(i*Tau/4);
                Text(small,(i*n/4).ToString(),x+sn*103,y-cs*103+12,33);
            }
        }
        m.Raise("print",white,.1534f,1.6f,Ivory,0,.55f).Raise("print-gold",gold,.1534f,1.6f,Gold,0,.5f)
         .Raise("print-fine",fine,.1532f,1.2f,Slate,0,.6f).Raise("print-small",small,.1562f,1.2f,Ivory,0,.55f);
        foreach(var path in new[]{white,gold,fine,small})path.Dispose();
    }
    internal static Model3D Body()=>new Model3D().Part("body",Mesh3D.Lathe([
        (0,-.19f),(.91f,-.19f),(.98f,-.15f),(1,-.11f),(1,.08f),(.97f,.11f),
        (.875f,.11f),(.852f,.084f),(.852f,-.12f),(0,-.12f)],128),Gold).Turned(90,0,0).Surface(1,.26f);
    internal static Model3D Rim()
    {
        // A polished dome that rolls light over its whole width, and a crisp inner chamfer down to the crystal.
        // Skirt and chamfer run on a little under the dome: no light shows through the seams.
        var dome=Enumerable.Range(0,19).Select(i=>{
            var (sn,cs)=SinCos(i/18f*PI/2);return (.886f+.106f*cs,.034f+.07f*sn);
        });
        return new Model3D()
            .Part("rim",Mesh3D.LatheSmooth(dome.ToArray(),192),Gold).Turned(90,0,0).Surface(1,.09f)
            .Part("skirt",Mesh3D.Lathe([(.86f,0),(.978f,0),(.992f,.012f),(.992f,.034f),(.985f,.045f)],192),Gold).Turned(90,0,0).Surface(1,.24f)
            .Part("chamfer",Mesh3D.Lathe([(.9f,.1025f),(.886f,.104f),(.868f,.092f),(.868f,0)],192),Gold).Turned(90,0,0).Surface(1,.12f);
    }

    internal static Model3D Face()
    {
        // The plate is turned metal under clear lacquer: brushed from the center out it shows a sunburst.
        var m=new Model3D()
            .Part("chapter",Mesh3D.Lathe([(.857f,.024f),(.857f,.05f),(.838f,.026f),(.838f,.02f)],192),Ink).Turned(90,0,0).At(0,0,.13f).Surface(.4f,.36f)
            .Part("face",Mesh3D.Lathe([(.857f,.02f),(.3f,.0225f),(.0f,.0226f)],192),Dial).Turned(90,0,0).At(0,0,.13f).Surface(.62f,.34f);
        foreach(var (name,x,y,_,angle) in Registers){
            float wx=(x-512)*Unit*.001f,wy=(512-y)*Unit*.001f;
            // Fine turned rings, as a register is cut on a lathe.
            var rings=new List<(float,float)>{(.186f,0),(.186f,.0024f)};
            for(int i=0;i<9;i++){float r=.118f*(1-i/9f);rings.Add((r,.0024f));rings.Add((r-.0012f,.0018f));rings.Add((r-.0024f,.0024f));}
            rings.Add((0,.0024f));
            m.Part("register-"+name,Mesh3D.Lathe(rings,96),Register).Turned(90,0,0).At(wx,wy,.1524f).Surface(.66f,.36f)
             .Part("ring-"+name,Mesh3D.LatheSmooth(Enumerable.Range(0,9).Select(i=>{
                 var (sn,cs)=SinCos(i/8f*PI);return (.194f+.0085f*cs,.0062f*sn);}).ToArray(),128),Gold).Turned(90,0,0).At(wx,wy,.152f).Surface(1,.12f);
            if(name=="low")continue;
            Pointer(m,name,wx,wy,.158f,angle);
        }
        Print(m);
        for(int i=0;i<60;i++){
            bool major=i%5==0;
            var (x,y)=SinCos(i*Tau/60);
            float r=major?.742f:.795f;
            if(!major){
                m.Part($"index{i}",Facet(.004f,.004f,.002f,Box(.0085f,.042f)),Ivory).At(x*r,y*r,.152f).Turned(0,0,-6*i).Surface(0,.4f);
                continue;
            }
            float w=i==0?.074f:.047f;
            m.Part($"index{i}",Facet(.014f,.011f,.0095f,Box(w,.142f)),Gold).At(x*r,y*r,.152f).Turned(0,0,-6*i).Surface(1,.11f)
             .Part($"lume{i}",Facet(.0012f,.0016f,.0015f,Box(w-.0205f,.121f)),Ivory).At(x*r,y*r,.1768f).Turned(0,0,-6*i)
             .Surface(0,.62f).Emissive(Ivory,.1f);
        }
        return m;
    }

    static void Pointer(Model3D m,string name,float x,float y,float z,float angle)
        => m.Part("pointer-"+name,Facet(.002f,.003f,.0022f,new Vector2(-.0045f,-.034f),new Vector2(.0045f,-.034f),new Vector2(.0062f,.03f),new Vector2(0,.137f),new Vector2(-.0062f,.03f)),Orange)
            .At(x,y,z).Turned(0,0,angle).Surface(0,.3f)
            .Part("pivot-"+name,Cap(.0165f,.0085f),Gold).Turned(90,0,0).At(x,y,z).Surface(1,.12f);

    static Mesh3D Cap(float r,float h)=>Mesh3D.LatheSmooth([(r,0),(r,h*.55f),(r*.94f,h*.8f),(r*.78f,h*.95f),(r*.5f,h),(0,h)],48);

    internal static Model3D Hand(string id,float length,float width,bool accent=false)
    {
        var m=new Model3D();
        if(id=="sub"){
            Pointer(m,id,0,0,-.013f,0);
            return m;
        }
        if(accent){
            // Seconds: a needle with a counterweight, lacquered.
            m.Part(id,Cap(.034f,.017f),Gold).Turned(90,0,0).At(0,0,-.004f).Surface(1,.1f)
             .Part(id+"-blade",Facet(.0035f,.0045f,.0042f,new Vector2(-.0062f,-.2f),new Vector2(.0062f,-.2f),new Vector2(.0024f,length),new Vector2(-.0024f,length)),Orange).Surface(0,.25f)
             .Part(id+"-weight",Mesh3D.LatheSmooth([(.017f,0),(.029f,0),(.0305f,.004f),(.029f,.008f),(.0245f,.0095f),(.018f,.008f),(.017f,.004f),(.017f,0)],64),Orange)
             .Turned(90,0,0).At(0,-.226f,0).Surface(0,.25f);
            return m;
        }
        // Sword shape: slim at the hub, widest near the end, polished facets on both sides of the lume.
        Vector2[] Sword(float cut,float tail,float tip)=>[
            new(-width*.33f+cut,-tail),new(width*.33f-cut,-tail),new(width*.52f-cut,length*.8f),new(0,length-tip),new(-width*.52f+cut,length*.8f)];
        m.Part(id,Cap(.046f,.013f),Gold).Turned(90,0,0).At(0,0,-.002f).Surface(1,.1f)
         .Part(id+"-blade",Facet(.005f,.0085f,width*.16f,Sword(0,.13f,0)),Gold).At(0,0,-.005f).Surface(1,.1f)
         .Part(id+"-inlay",Facet(.0015f,.0012f,.0012f,Sword(width*.17f,-.12f,.05f)),Ivory).At(0,0,.0082f)
         .Surface(0,.62f).Emissive(Ivory,.1f);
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

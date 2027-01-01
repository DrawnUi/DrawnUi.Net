using System.Numerics;
using static System.MathF;
using M = System.Numerics.Matrix4x4;
using V = System.Numerics.Vector3;

namespace Isles;

public sealed partial class IslesPage
{
    // Parameterized patches share vertices along each strip for continuous highlights.
    static Mesh3D Patch(int nx,int ny,Func<float,float,V> at,bool reverse=false,
        Func<V,Vector2> texture=null)
    {
        int pitch=nx+1;
        V[] p=new V[pitch*(ny+1)], n=new V[p.Length];
        Vector2[] uv=new Vector2[p.Length];
        uint[] indices=new uint[nx*ny*6];
        int k=0;
        for(int j=0;j<=ny;j++)
        for(int i=0;i<=nx;i++){
            int id=i+j*pitch;
            float u=i/(float)nx,v=j/(float)ny;
            p[id]=at(u,v);
            uv[id]=texture?.Invoke(p[id])??new(u,1-v);
            if(i==nx||j==ny)continue;
            uint a=(uint)id,b=a+1,c=a+(uint)pitch,d=c+1;
            if(reverse)(b,c)=(c,b);
            indices[k++]=a;indices[k++]=b;indices[k++]=c;
            indices[k++]=b;indices[k++]=d;indices[k++]=c;
        }
        for(int j=0;j<=ny;j++)
        for(int i=0;i<=nx;i++){
            int a=i+j*pitch;
            V du=p[i==nx?a:a+1]-p[i==0?a:a-1];
            V dv=p[j==ny?a:a+pitch]-p[j==0?a:a-pitch];
            n[a]=V.Cross(du,dv)*(reverse?-1:1);
        }
        return Mesh3D.FromIndexed(p,n,indices,uv);
    }

    static Texture3D Mahogany()
    {
        using var bitmap=new SKBitmap(512,512);
        var rng=new Random(73);
        var grain=new float[512];
        for(int i=0;i<512;i++)grain[i]=rng.NextSingle()-.5f;
        for(int y=0;y<512;y++){
            float t=y*Tau/512;
            for(int i=0;i<512;i++){
                float u=i+1.6f*Sin(2*t+i*.085f)+.85f*Sin(4*t+i*.12f);
                float f=grain[(int)(u+512)%512]*23+10*Sin(u*.44f+Sin(t))+10*Cos(i/32*31)+4*Sin(u*2+t);
                var col=new SKColor((byte)(164+f),(byte)(74+.72f*f),(byte)(28+.38f*f));
                bitmap.SetPixel(i,y,i%32==0?new(245,201,132):i%32==1?new(95,44,20):col);
            }
        }
        using var image=SKImage.FromBitmap(bitmap);
        return Texture3D.FromImage(image);
    }

    void Runabout(World3DGl world)
    {
        var wood=Mahogany();
        V enamel=new(.008f,.05f,.085f),trim=new(.6f,.71f,.75f),skin=new(.77f,.65f,.46f),
          leather=new(.009f,.24f,.26f),glass=new(.1f,.36f,.4f);
        void Part(Mesh3D mesh,V color,M placement,float coat=.65f,float metal=0,Texture3D map=null){
            int id=world.Add(mesh,color,roughness:metal>0?.21f:.32f,metallic:metal,coat:coat,coatRoughness:.15f);
            world.SetSurface(id,metal>0?.96f:coat*.54f,.48f);
            local.Add(placement);
            if(map!=null)world.SetMap(id,World3DGl.Map.Base,map);
        }
        static Vector2 Planks(V p)=>new(.5f+p.X*.48f,p.Z*.24f);
        static V Hull(float u,float t,float h){
            float a=Abs(u);
            float beam=1.22f*(.87f+.21f*Sin(PI*t)-.86f*Pow(t,3.6f));
            float crown=.68f+.24f*t*t+.055f*(1-u*u);
            return new(u*beam*(1-.37f*Pow(1-h,3)),crown-(1-h)*(1.13f-.36f*a*a),
                2.61f-6.05f*t-.33f*Pow(a,5)*(1-t)+.14f*(1-h));
        }
        void Band(float bottom,float top,V color,float metal=0,bool timber=false){
            foreach(int sign in new[]{-1,1})
                Part(Patch(56,6,(t,v)=>Hull(sign,t,bottom+(top-bottom)*v),sign<0),color,M.Identity,.85f,metal,timber?wood:null);
            Part(Patch(60,8,(u,v)=>Hull(2*u-1,0,bottom+(top-bottom)*v)),color,M.Identity,.85f,metal,timber?wood:null);
        }
        Band(0,.34f,enamel);
        Band(.34f,.43f,Cream);
        Band(.43f,.49f,leather);
        Band(.49f,.53f,trim,.55f);
        Band(.53f,.946f,new(.31f,.16f,.095f),0,true);
        Band(.946f,.981f,trim,.64f);
        Band(.981f,1,enamel);
        void Deck(float lo,float hi,float start,float end){
            Part(Patch(36,26,(u,t)=>Hull(lo+u*(hi-lo),start+t*(end-start),1),false,Planks),
                new(.54f,.315f,.19f),M.Identity,.92f,0,wood);
        }
        Deck(-1,1,0,.266f);Deck(-1,1,.614f,1);
        Deck(-1,-.79f,.266f,.614f);Deck(.79f,1,.266f,.614f);
        Part(Patch(16,3,(u,v)=>Hull(2*u-1,1,v),true),enamel,M.Identity);
        var cushion=Mesh3D.RoundedCuboid(1,1,1,.25f);
        var sphere=Mesh3D.Sphere(1);
        void Oval(V center,V size,V color,float metallic=0)=>Part(sphere,color,M.CreateScale(size)*M.CreateTranslation(center),.5f,metallic);
        void Pipe(Func<float,V> path,float radius,V color,int segments=32){
            Part(Patch(segments,10,(u,v)=>{
                var tangent=V.Normalize(path(Min(1,u+.001f))-path(Max(0,u-.001f)));
                var a=V.Normalize(V.Cross(tangent,Abs(tangent.Y)>.98f?V.UnitZ:V.UnitY));
                var b=V.Cross(a,tangent);
                return path(u)+radius*(a*Cos(v*Tau)+b*Sin(v*Tau));
            }),color,M.Identity,.6f,.6f);
        }
        Part(cushion,enamel,At(0,.41f,-.09f,2.04f,.47f,2.3f));
        Part(cushion,leather,At(0,.79f,.86f,1.94f,.38f,.27f));
        Part(cushion,skin,At(0,.97f,.87f,1.94f,.062f,.255f));
        // Curved windscreen sweeps back around both sides of cockpit.
        static V Screen(float u,float h){
            float a=(2*u-1)*1.49f;
            return new(1.035f*Sin(a)*(1-h*.055f),.706f+.48f*h*(1-.39f*a*a),
                -.21f-1.09f*Cos(a)+.29f*h);
        }
        // Thin tinted glass: bow and water show through, sky and sun shine on it.
        int pane=world.Add(Patch(64,8,Screen),glass,roughness:.04f);
        world.SetMaterial(pane,new Vector4(glass,.24f));
        world.SetSurface(pane,reflection:1,exposure:.48f,doubleSided:true,castsShadow:false,alphaBlend:true);
        world.SetGlass(pane);
        local.Add(M.Identity);
        Pipe(u=>Screen(u,0),.033f,trim);
        Pipe(u=>Screen(u,1),.018f,trim);
        Pipe(u=>Screen(.5f,u),.016f,trim,3);
        foreach(int s in new[]{-1,1}){
            float x0=s*.455f;
            Part(cushion,skin,At(x0,.69f,.05f,.76f,.19f,.63f));
            Part(cushion,leather,M.CreateScale(.79f,.47f,.22f)*M.CreateRotationX(.19f)*M.CreateTranslation(x0,.91f,.26f));
            Part(cushion,skin,At(x0,1.117f,.297f,.75f,.075f,.205f));
            Pipe(t=>Hull(s*.95f,t,1)+V.UnitY*.009f,.014f,trim,50);
            Pipe(t=>Hull(s*.82f,.04f+.21f*t,1)+V.UnitY*(.026f+.078f*Sin(PI*t)),.021f,trim);
            Oval(new(s*.78f,.74f,2.18f),new(.072f,.041f,.166f),trim,.56f);
            Oval(new(s*.66f,.74f,1.53f),new(.13f,.076f,.27f),trim,.52f);
            for(int j=0;j<5;j++)Oval(new(s*.66f,.805f,1.457f+.042f*j),new(.092f,.014f,.011f),enamel);
            var axis=M.CreateRotationX(PI/2);
            Part(Mesh3D.Cylinder(.1f,.19f),trim,axis*M.CreateTranslation(s*.72f,.22f,2.64f),.85f,.5f);
            Part(Mesh3D.Cylinder(.077f,.01f),new(.005f),axis*M.CreateTranslation(s*.72f,.22f,2.738f));
        }
        Oval(DeckLamp-new V(0,0,.029f),new(.068f,.033f,.02f),trim,.57f);
        // Inlaid centre strip, teak bathing step and polished stern rail.
        Part(Patch(3,30,(u,v)=>Hull((u-.5f)*.09f,.614f+.38f*v,1)+V.UnitY*.003f),Cream,M.Identity);
        Part(cushion,enamel,At(0,.128f,2.77f,1.22f,.097f,.41f));
        for(int j=0;j<4;j++)Part(cushion,new(.39f,.13f,.028f),At(0,.18f,2.63f+.09f*j,1.21f,.045f,.08f));
        Pipe(t=>Hull(2*t-1,0,.964f)+V.UnitZ*.017f,.021f,trim);
        // Raised brass lettering, strokes normalized to 1 x 1.
        string[] glyphs=["0300123033","03102033 0121","00033330","0030 1013 0333"];
        for(int i=0;i<4;i++){
            foreach(string line in glyphs[i].Split(' ')){
                V Point(int j)=>new((i-1.5f)*.175f+(line[j]-'0'-1.5f)*.042f,.51f-(line[j+1]-'0')*.043f,2.669f);
                for(int j=2;j<line.Length;j+=2){
                    var a=Point(j-2);var b=Point(j);
                    if(a!=b)Pipe(t=>V.Lerp(a,b,t),.01f,new(1,.74f,.29f),2);
                }
            }
        }
    }
}
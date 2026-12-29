using System.Numerics;
using static System.MathF;
using M = System.Numerics.Matrix4x4;
using V = System.Numerics.Vector3;
namespace Isles;

public sealed partial class IslesPage
{
    static byte[] Asset(string name)
    {
        using var resource=typeof(IslesPage).Assembly.GetManifestResourceStream("Isles."+name)
            ?? throw new FileNotFoundException(name);
        var data=new byte[resource.Length];
        resource.ReadExactly(data);
        return data;
    }
    static Mesh3D Scan(string name)=>Scan(name,out _);
    static Mesh3D Scan(string name,out V[] vertices)
    {
        using var input=new BinaryReader(new MemoryStream(Asset(name)));
        int count=input.ReadUInt16();
        float Read()=>input.ReadInt16()/16384f;
        var p=new V[count];var n=new V[count];var uv=new Vector2[count];
        for(int i=0;i<count;i++){
            p[i]=new(Read(),Read(),Read());n[i]=new(Read(),Read(),Read());uv[i]=new(Read(),Read());
        }
        var index=new uint[(input.BaseStream.Length-input.BaseStream.Position)/2];
        for(int i=0;i<index.Length;i++)index[i]=input.ReadUInt16();
        vertices=p;
        return Mesh3D.FromIndexed(p,n,index,uv);
    }

    static Mesh3D Headland(float seed,int columns=84,int rows=38)
    {
        return Patch(columns,rows,(u,v)=>{
            float a=u*Tau;
            float ridge=Sin(5*a+seed+v)+.41f*Cos(13*a+3*v)+.22f*Cos(24*a-v*8);
            float r=(.013f+Pow(1-v,.77f))*(1+.123f*ridge+.022f*Cos(9*a+v*29));
            return new V(Cos(a)*r+.18f*v,v*(1+.14f*Sin(a*3)*r),Sin(a)*r);
        },true,p=>new((Atan2(p.Z,p.X-p.Y*.18f)+PI)*1.6f,p.Y*2));
    }

    static Mesh3D Ridge()
    {
        return Patch(232,45,(u,v)=>{
            float a=u*Tau;
            float ridge=.51f+.18f*Sin(3*a+.5f)+.11f*Cos(7*a)+.043f*Cos(22*a)+.012f*Sin(72*a);
            float fold=Sin(a*11+v*1.4f)+.4f*Sin(a*39-2*v)+.21f*Cos(a*73+v);
            return new V(330*u-165, v*ridge*43-4,-117-54*v+fold*(4+4*v));
        },false,p=>new(p.X/26,p.Z/23));
    }

    static Mesh3D Bush()
    {
        var rng=new Random(115);
        var pos=new List<V>();var norm=new List<V>();var uv=new List<Vector2>();var indices=new List<uint>();
        for(int j=0;j<62;j++){
            float a=2.4f*j, h=rng.NextSingle();
            V d=new(Cos(a),0,Sin(a)),side=new(-d.Z,0,d.X);
            V center=d*(.54f*Sqrt(1-h*h))+V.UnitY*(h*.75f);
            float roll=(rng.NextSingle()-.5f)*2.1f;
            V up=(V.UnitY*Cos(roll)+side*Sin(roll))*.56f;
            V across=(side*Cos(roll)-V.UnitY*Sin(roll))*.25f;
            V start=center-up*.35f,top=center+up*.65f+d*.23f;
            uint k=(uint)pos.Count;
            pos.AddRange([start-across,start+across,top+across,top-across]);
            for(int i=0;i<4;i++)norm.Add(V.Normalize(d*.67f+V.UnitY+side*(i==0||i==3?-.45f:.45f)));
            uv.AddRange([new(.001f,.998f),new(.469f,.998f),new(.469f,.002f),new(.001f,.002f)]);
            indices.AddRange([k,k+2,k+1,k,k+3,k+2]);
        }
        return Mesh3D.FromIndexed(pos.ToArray(),norm.ToArray(),indices.ToArray(),uv.ToArray());
    }

    // Thin irregular growth scars, baked once. No extra rings in shadow or mirror pass.
    static Texture3D Bark()
    {
        var rng=new Random(31);
        using var bitmap=new SKBitmap(128,256);
        for(int row=0;row<256;row++)
        for(int col=0;col<128;col++){
            float a=Tau*col/128;
            float t=row/32f+.058f*Sin(a*2+Tau*row/256)+.026f*Sin(a*7);
            float f=t-Floor(t);
            float value=.58f+.15f*f+.075f*Cos(a*28)+.17f*rng.NextSingle();
            value*=1-.47f*Exp(-f*22)+.16f*Exp(-Abs(f-.88f)*30);
            bitmap.SetPixel(col,row,new((byte)(226*value),(byte)(218*value),(byte)(199*value)));
        }
        using var image=SKImage.FromBitmap(bitmap);
        return Texture3D.FromImage(image);
    }

    static Texture3D Ripples()
    {
        const int N=256;
        var random=new Random(96);
        var height=new float[N*N];
        for(int j=0;j<32;j++){
            int fx=random.Next(-12,13),fy=random.Next(3,41);
            float phase=random.NextSingle()*Tau;
            var lut=new float[N];
            for(int k=0;k<N;k++)lut[k]=Sin(k*Tau/N+phase)/(fy+2);
            for(int y=0;y<N;y++)for(int x=0;x<N;x++)height[y*N+x]+=lut[(x*fx+y*fy)&255];
        }
        using var bitmap=new SKBitmap(N,N);
        for(int y=0;y<N;y++)for(int x=0;x<N;x++){
            float dx=height[y*N+((x+1)&255)]-height[y*N+((x-1)&255)];
            float dz=height[((y+1)&255)*N+x]-height[((y-1)&255)*N+x];
            bitmap.SetPixel(x,y,new((byte)Math.Clamp(127+dx*86,0,255),(byte)Math.Clamp(127+dz*76,0,255),254));
        }
        using var image=SKImage.FromBitmap(bitmap);
        return Texture3D.FromImage(image);
    }
    // Repeating ribbon tiles advect with travelled distance. Coverage falls off across edges.
    static Texture3D Spindrift()
    {
        const int N=256;
        var noise=new float[N*N];
        var rng=new Random(7);
        for(int grid=4;grid<=128;grid*=2){
            var v=new float[grid*grid];
            for(int i=0;i<v.Length;i++)v[i]=rng.NextSingle();
            float Sample(int i,int j)=>v[(i%grid)+grid*(j%grid)];
            for(int j=0;j<N;j++)for(int i=0;i<N;i++){
                float u=i*grid/(float)N,t=j*grid/(float)N;
                int a=(int)u,b=(int)t;
                u-=a;t-=b;
                noise[j*N+i]+=((1-t)*(Sample(a,b)*(1-u)+Sample(a+1,b)*u)+
                    t*(Sample(a,b+1)*(1-u)+Sample(a+1,b+1)*u))*.165f;
            }
        }
        using var bitmap=new SKBitmap(N,N);
        for(int j=0;j<N;j++)for(int i=0;i<N;i++){
            float f=noise[j*N+i];
            float edge=Abs(i/127.5f-1);
            float a=Math.Clamp((f-.31f)*3.1f-edge*edge,0,1);
            float lace=Math.Clamp(1-Abs(f-.5f)*19,0,1);
            byte coverage=(byte)(253*(.64f*a+.36f*lace)*(1-edge*edge)*Min(1,Min(j,N-1-j)*.024f));
            bitmap.SetPixel(i,j,new SKColor(184,235,241,coverage));
        }
        using var image=SKImage.FromBitmap(bitmap);
        return Texture3D.FromImage(image);
    }

    const int TrailCount=30;
    int wake;
    void BuildWake(World3DGl w)
    {
        var spray=Patch(6,12,(u,v)=>new V((u-.5f)*(1+.37f*v),.014f*Sin(u*PI),1-v));
        wake=w.Add(spray,new(.76f,.98f,1),TrailCount);
        w.SetMap(wake,World3DGl.Map.Base,Spindrift());
        w.SetSurface(wake,unlit:true,receivesShadow:false,castsShadow:false,alphaBlend:true);
    }

    readonly float[] trailX=new float[32];
    int head;
    float sampleAt;
    void RecordWake()
    {
        if(distance<sampleAt){head=0;sampleAt=0;Array.Clear(trailX);}
        while(distance>=sampleAt){
            head=(head+1)%trailX.Length;
            trailX[head]=x;
            sampleAt+=.55f;
        }
    }

    float Trace(float z)
    {
        float ago=Max(0,(z-(distance-sampleAt+.55f))/.55f);
        int n=(int)ago;
        return float.Lerp(trailX[(head-n)&31],trailX[(head-n-1)&31],ago-n);
    }

    void WakePose(M[] m)
    {
        for(int i=0;i<TrailCount;i++){
            int side=(i%3)-1;
            float f=(i/3+distance*.66f%1)/10;
            float z=f*12;
            float fade=Min(1,f*10)*(1-f);
            float span=(side==0?1.7f:1.0f)*(.22f+fade*1.32f);
            float lateral=side*(1.05f+.34f*z);
            float yaw=Atan2(Trace(z+1)-Trace(z)+.34f*side,1);
            m[wake+i]=M.CreateScale(span,1,2.04f)*M.CreateRotationY(yaw)*
                M.CreateTranslation(Trace(z)+lateral,.018f,1.34f+z+(side==0?1.12f:0));
        }
    }
}

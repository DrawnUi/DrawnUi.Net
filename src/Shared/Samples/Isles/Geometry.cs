using System.Numerics;
using static System.MathF;
using M = System.Numerics.Matrix4x4;
using V = System.Numerics.Vector3;
namespace Isles;
public sealed partial class IslesPage
{
    // Flat faces keep facets readable when catching sunlight.
    sealed class Surface
    {
        readonly List<V> vertices=[], normals=[];
        readonly List<uint> indices=[];
        public void Tri(V a,V b,V c,bool both=false)
        {
            var n=V.Cross(b-a,c-a);
            if(n.LengthSquared()<1e-12f)return;
            uint k=(uint)vertices.Count;
            vertices.Add(a);vertices.Add(b);vertices.Add(c);
            normals.Add(n);normals.Add(n);normals.Add(n);
            indices.Add(k);indices.Add(k+1);indices.Add(k+2);
            if(both)Tri(c,b,a);
        }
        public void Quad(V a,V b,V c,V d,bool both=false){Tri(a,b,c,both);Tri(a,c,d,both);}
        public Mesh3D Finish()=>Mesh3D.FromIndexed(vertices.ToArray(),normals.ToArray(),indices.ToArray());
    }

    // Separate older drooping leaves from younger upright growth. Each leaflet folds
    // around midrib and trails in wind. Both layers rotate about same trunk tip.
    // Coarse: one wide leaflet for that many narrow ones, same outline and cover from far.
    static Mesh3D Palm(bool young,int coarse=1){
        var mesh=new Surface();
        var random=new Random(young?177:86);
        float Rand()=>random.NextSingle();
        for(int i=0;i<(young?8:11);i++){
            float a=i*2.4f+(young?.84f:0)+.18f*Rand();
            var f=new V(Cos(a),0,Sin(a));var r=new V(-f.Z,0,f.X);
            float length=1.82f+Rand()*.84f,arch=(young?3.4f:1.78f)+Rand()*1.23f;
            float bend=3.26f+Rand()*.52f,twist=Rand()-.5f;
            V Stem(float t)=>f*(t*length)+r*(twist*t*t)+V.UnitY*(arch*t-bend*t*t);
            int stem=coarse>1?4:16;
            for(int j=0;j<stem;j++){
                float t=j/(float)stem,end=t+1f/stem;
                V edge=r*(.023f-.016f*t);
                mesh.Quad(Stem(t)-edge,Stem(t)+edge,Stem(end)+edge,Stem(end)-edge);
            }
            for(int j=0;j<24;j++){
                float t=.085f+j*.037f;
                for(int d=-1;d<=1;d+=2){
                    if(Rand()<.038f)continue;
                    float w=(.029f+.009f*Rand()),span=Pow(Sin(t*PI),.66f)*(.32f+Rand()*.22f);
                    float sweep=.06f+Rand()*.05f;
                    V Tip(float u)=>Stem(u+sweep)+r*(span*d)-V.UnitY*span*(.39f+twist*d*.58f);
                    if(j%coarse!=0)continue;
                    w*=coarse;
                    mesh.Quad(Stem(t),Stem(t+w),Tip(t+w*.4f),Tip(t));
                }
            }
        }
        return mesh.Finish();
    }

    static Mesh3D PalmTrunk()=>Patch(9,8,(u,t)=>{
        float a=Tau*u;
        float radius=.105f+.096f*Pow(1-t,5)+.019f*Sin(PI*t);
        return new V(radius*Cos(a)+.17f*Sin(PI*t),t-.5f,radius*Sin(a));
    },true,p=>new(.5f+Atan2(p.Z,p.X-.17f*Cos(PI*p.Y))/Tau,3*p.Y));
}

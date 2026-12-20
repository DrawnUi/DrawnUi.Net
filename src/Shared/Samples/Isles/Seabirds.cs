using System.Numerics;
using static System.MathF;
using M = System.Numerics.Matrix4x4;
using V = System.Numerics.Vector3;
namespace Isles;
public sealed partial class IslesPage
{
    const int Birds=8;
    int gull;
    void BuildBirds(World3DGl w)
    {
        gull=w.Count;
        var white=new V(.89f,.88f,.81f);
        void Add(Mesh3D part,V color,int copies){
            int id=w.Add(part,color,copies,roughness:.85f);
            w.SetSurface(id,doubleSided:true,castsShadow:false);
        }
        // Slender white seabirds with forked tails, tapered primaries and dark caps.
        var body=new Surface();
        V Ring(float z,float a){
            float r=.074f*Pow(Max(0,1-z*z),.58f);
            return new(r*Cos(a),r*Sin(a)+.049f*z*z,.29f*z);
        }
        for(int j=0;j<8;j++)for(int k=0;k<10;k++){
            float a=j*Tau/8,b=a+Tau/8,z=k*.2f-1;
            body.Quad(Ring(z,a),Ring(z,b),Ring(z+.2f,b),Ring(z+.2f,a));
        }
        foreach(int d in new[]{-1,1})
            body.Quad(new(0,.02f,.11f),new(d*.055f,.02f,.14f),new(d*.14f,.095f,.49f),new(0,.035f,.31f));
        Add(body.Finish(),white,Birds);
        var bill=new Surface();
        bill.Tri(new(0,.077f,-.24f),new(0,.023f,-.24f),new(0,.026f,-.39f));
        bill.Quad(new(-.05f,.055f,-.18f),new(0,.082f,-.12f),new(.05f,.055f,-.18f),new(0,.069f,-.29f));
        Add(bill.Finish(),Dark,Birds);
        var arm=new Surface();
        arm.Quad(new(0,0,-.12f),new(.21f,.052f,-.165f),new(.23f,.019f,.09f),new(0,0,.095f));
        arm.Quad(new(.21f,.052f,-.165f),new(.43f,.084f,-.19f),new(.43f,.084f,.016f),new(.23f,.019f,.09f));
        Add(arm.Finish(),new(.62f,.68f,.71f),Birds*2);
        var hand=new Surface();
        hand.Quad(new(0,0,-.19f),new(.28f,-.055f,-.046f),new(.24f,-.057f,.056f),new(0,0,.016f));
        Add(hand.Finish(),white,Birds*2);
        var tips=new Surface();
        for(int j=0;j<4;j++)
            tips.Tri(new(.28f-.01f*j,-.055f,-.046f+j*.0255f),new(.27f-.01f*j,-.055f,-.0205f+j*.0255f),
                new(.52f-.045f*j,-.094f+.004f*j,.158f-.014f*j));
        Add(tips.Finish(),new(.026f,.04f,.06f),Birds*2);
    }

    void Fly(M[] m)
    {
        for(int i=0;i<Birds;i++){
            float phase=i*2.39996f;
            bool near=i<3;
            float a=time*(near?.41f:.23f)+(near?i*.38f-1.25f:i*.45f-1.56f);
            float r=near?16+i*2:29+i;
            float px=r*Sin(a),pz=(near?-24:-53)+(near?12:22)*Cos(a);
            float y=(near?5.9f:10.3f)+1.32f*Sin(2*a+phase)+.53f*Sin(.84f*time+phase);
            float flap=Pow(Max(0,Sin(time*1.31f+phase)),2),beat=time*13+phase;
            var pose=M.CreateRotationZ(.22f*Cos(a)+.095f*Sin(phase+time))*
                M.CreateRotationX(.096f*Cos(2*a+phase))*M.CreateRotationY(Atan2(-r*Cos(a),(near?12:22)*Sin(a)))*
                M.CreateTranslation(px,y,pz);
            m[gull+i]=m[gull+Birds+i]=pose;
            for(int j=0;j<2;j++){
                int k=gull+2*Birds+2*i+j;
                var wing=M.CreateRotationZ(.08f+.62f*flap*Sin(beat))*M.CreateScale(j==0?-1:1,1,1)*pose;
                m[k]=wing;
                m[k+2*Birds]=m[k+4*Birds]=M.CreateRotationZ(.055f+.53f*flap*Sin(beat-.97f))*
                    M.CreateTranslation(.43f,.084f,0)*wing;
            }
        }
    }
}

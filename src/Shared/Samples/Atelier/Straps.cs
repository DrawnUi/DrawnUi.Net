using static System.MathF;
namespace Atelier;
internal static partial class Watch
{
    public static Model3D Hardware()
    {
        var m=new Model3D();
        for(int side=-1;side<=1;side+=2)
            foreach(float x in new[]{-.535f,.535f})
                m.Part($"lug{x}/{side}",Mesh3D.RoundedCuboid(.155f,.49f,.22f,.048f),Gold)
                    .At(x,.913f*side,-.054f).Turned(-11*side,0,x*side*8).Surface(1,.27f);
        for(int i=0;i<3;i++){
            float r=i==1?.106f:.072f;
            m.Part($"crown{i}",Mesh3D.Lathe([(0,-.11f),(r*.72f,-.11f),(r*.72f,-.02f),
                (r,-.01f),(r,.076f),(r*.85f,.09f),(0,.09f)],48),Gold)
                .At(i==1?1.047f:.988f,(i-1)*.365f,0).Turned(0,0,-90).Surface(1,.22f);
        }
        for(int j=0;j<30;j++){
            var (s,c)=SinCos(j*Tau/30);
            m.Part($"flute{j}",Mesh3D.Cuboid(.078f,.01f,.01f),Gold)
                .At(1.082f,.106f*c,.106f*s).Surface(1,.25f);
        }
        return m;
    }

    public static Model3D Bracelet()
    {
        var m=new Model3D();
        foreach(int side in new[]{-1,1})
        for(int i=0;i<7;i++)
        for(int k=-2;k<=2;k++){
            bool edge=Abs(k)==2;
            float w=edge?.224f:k==0?.292f:.058f;
            m.Part($"link{side}/{i}/{k}",Mesh3D.RoundedCuboid(w,.211f,.145f,.025f),edge||k==0?Slate:Gold)
             .At(k*(edge?.174f:.18f),side*(1.045f+i*.215f),-.077f-.012f*i*i+(k==0?.018f:0))
             .Turned(-side*i*5.8f,0,0).Surface(.94f,edge?.38f:.21f);
        }
        return m;
    }

    public static Model3D Leather()
    {
        var m=new Model3D();
        foreach(int side in new[]{-1,1}){
            m.Part($"hide{side}",Mesh3D.RoundedCuboid(.90f,1.73f,.157f,.068f),Color.FromRgb(95,48,27))
                .At(0,side*1.81f,-.19f).Turned(-side*9,0,0).Surface(0,.7f);
            foreach(int edge in new[]{-1,1})
            for(int j=0;j<16;j++){
                var y=1.09f+j*.096f;
                m.Part($"seam{side}_{edge}_{j}",Mesh3D.Lathe([(0,-.038f),(.005f,-.034f),(.006f,-.024f),
                    (.006f,.024f),(.005f,.034f),(0,.038f)],8),Color.FromRgb(197,146,99))
                    .At(edge*.372f,side*y,-.111f-(y-1.81f)*.1584f)
                    .Turned(-side*9,0,edge*(8+Sin(j*3.73f))).Surface(0,.73f);
            }
        }
        return m;
    }
    public static Model3D Pad()=>new Model3D()
        .Part("grain",Mesh3D.RoundedCuboid(.655f,1.58f,.071f,.034f),Color.FromRgb(198,126,82)).Surface(0,.62f);
}

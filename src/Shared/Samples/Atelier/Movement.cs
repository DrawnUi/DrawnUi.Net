using static System.MathF;
namespace Atelier;

internal static partial class Watch
{
    public static readonly (string name,float x,float y,int teeth,float phase,float direction)[] Train =
    [
        ("center",0,0,32,0,1), ("idler",.338f,0,20,9,-1), ("barrel",.338f,.39f,40,0,1),
        ("drive",.338f,-.351f,34,180f/34,1), ("pinion",-.429f,0,34,180f/34,-1)
    ];

    // Milliscale paths preserve tooth flanks and cut-through spoke windows during tessellation.
    static Mesh3D Wheel(int teeth)
    {
        float radius=6.5f*teeth;
        using var path=new SKPath {FillType=SKPathFillType.EvenOdd};
        for(int i=0;i<teeth;i++)
            foreach(var (shift,delta) in new[]{(-.33f,-11),(-.15f,10),(.15f,10),(.33f,-11)}){
                var a=(i+shift)*Tau/teeth;
                var pt=new SKPoint((radius+delta)*Cos(a),(radius+delta)*Sin(a));
                if(i==0&&shift==-.33f)path.MoveTo(pt);else path.LineTo(pt);
            }
        path.Close();
        for(int i=0;i<6;i++){
            for(int j=0;j<=25;j++){
                var outer=j<=12;
                var r=outer?radius-33:radius*.32f;
                var margin=outer?.07f:.17f;
                var a=(i+margin+(1-2*margin)*(outer?j:25-j)/12)*Tau/6;
                var pt=new SKPoint(r*Cos(a),r*Sin(a));
                if(j==0)path.MoveTo(pt);else path.LineTo(pt);
            }
            path.Close();
        }
        return Mesh3D.Extrude(path,22);
    }

    public static Model3D Movement()
    {
        var graphite=Color.FromRgb(55,67,78);
        var brass=Color.FromRgb(225,166,74);
        var ruby=Color.FromRgb(155,14,46);
        var m=new Model3D();
        void Disk(string name,float x,float y,float z,float r,float h,Color color)
            => m.Part(name,Mesh3D.Lathe([(0,-h),(r,-h),(r,-.004f),(r-.004f,0),(0,0)],48),color)
                .Turned(90,0,0).At(x,y,z).Surface(.92f,.19f);
        Disk("plate",0,0,-.077f,.844f,.042f,graphite);
        m.Part("retainer",Mesh3D.Lathe([(.792f,-.082f),(.842f,-.082f),(.842f,.048f),(.824f,.059f),
            (.802f,.059f),(.792f,.039f),(.792f,-.082f)],128),Steel).Turned(90,0,0).Surface(.96f,.16f);
        foreach(var (name,x,y,teeth,_,_) in Train){
            var r=teeth*.0065f;
            Disk("well-"+name,x,y,-.069f,r-.008f,.008f,Steel);
            var rings=new List<(float,float)>{(0,-.005f)};
            for(int j=1;j<=12;j++){
                float e=r*j/12;rings.Add((e-.004f,0));rings.Add((e,-.003f));
            }
            rings.Reverse();
            m.Part("turning-"+name,Mesh3D.Lathe(rings,72),Color.FromRgb(122,133,144))
              .At(x,y,-.062f).Turned(90,0,0).Surface(.88f,.34f)
              .Part(name,Wheel(teeth),name=="idler"?Steel:brass)
              .Scaled(.001f,.001f,.001f).At(x,y,-.026f).Surface(.96f,.105f);
            Disk("axle-"+name,x,y,.025f,.041f,.101f,Steel);
            Disk("bearing-"+name,x,y,.053f,.049f,.055f,brass);
            Disk("jewel-"+name,x,y,.058f,.027f,.009f,ruby);
            Disk("pin-"+name,x,y,.063f,.013f,.007f,Steel);
        }
        void Bridge(int index,float x,float y,params float[] points){
            using var path=new SKPath();path.MoveTo(x,-y);
            for(int j=0;j<points.Length;j+=4)
                path.QuadTo(points[j],-points[j+1],points[j+2],-points[j+3]);
            path.Close();
            var b=path.Bounds;
            foreach(var (suffix,s,z,h,c) in new[]{("rim",.001f,.015f,46,Steel),("cap",.000966f,.04f,5,Color.FromRgb(108,123,135))})
                m.Part($"bridge{index}-{suffix}",Mesh3D.Extrude(path,h),c)
                 .Scaled(s,s,.001f).At(b.MidX*.001f,-b.MidY*.001f,z).Surface(.93f,suffix=="rim"?.085f:.137f);
        }
        Bridge(0,-500,0,-505,350,-280,622,-100,742,164,660,280,600,393,435,425,298,281,347,-100,527,-252,215,-309,118,-355,-15,-438,-123,-500,0);
        Bridge(1,-318,-591,-383,-367,-160,-57,-28,125,62,46,112,-34,-40,-113,-217,-310,-119,-593,-188,-737,-318,-591);
        Bridge(2,306,-286,487,-235,609,-229,732,-243,623,-399,531,-549,463,-475,419,-387,326,-417,227,-372,306,-286);
        int i=0;
        foreach(var (x,y) in new[]{(-.21f,.557f),(-.211f,-.56f),(.566f,-.341f),(.07f,.568f)}){
            Disk($"anchor{i}",x,y,.047f,.048f,.12f,graphite);
            Disk($"screw{i}",x,y,.052f,.037f,.009f,Steel);
            m.Part($"groove{i}",Mesh3D.Cuboid(.058f,.009f,.002f),Black).At(x,y,.052f).Turned(0,0,28+i*61);
            i++;
        }
        for(i=0;i<8;i++){
            float a=(i+.5f)*Tau/8,x=.814f*Cos(a),y=.814f*Sin(a);
            Disk($"seat{i}",x,y,.060f,.022f,.008f,Black);
            Disk($"bolt{i}",x,y,.064f,.018f,.007f,Steel);
            m.Part($"slot{i}",Mesh3D.Cuboid(.028f,.005f,.002f),Black).At(x,y,.064f).Turned(0,0,a*180/PI+i*47);
        }
        return m;
    }
}

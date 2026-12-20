using System.Numerics;

namespace Isles;

public sealed partial class IslesPage
{
    static readonly Vector3 Port=new(1,.035f,.012f), Starboard=new(.017f,1,.41f),
        Stern=new(.76f,.91f,1), Beacon=new(1,.53f,.11f);
    static readonly Vector3 DeckLamp=new(0,.602f,2.69f), BuoyLamp=new(0,.80f,0);
    static Vector3 RailLamp(int side)=>new(side*.78f,.79f,2.18f);
    readonly Vector4[] tints=new Vector4[15];
    readonly PointLight3D[] points=new PointLight3D[12];
    readonly SkiaLabel lampCaption=Caption("Lights on",14);
    int firstGlow;
    bool lamps=true, hidden;

    void ToggleLights()
    {
        lamps=!lamps;
        lampCaption.Text=lamps?"Lights on":"Lights off";
        view.Update();
    }

    void InstallLights(World3DGl w)
    {
        // First hull mesh carries complete boat pose. Every glow follows its parent in Rust.
        firstGlow=w.AddGlow(RailLamp(-1),new Glow3D(Port,Size:.93f,MinPixels:11),boat);
        w.AddGlow(RailLamp(1),new Glow3D(Starboard,Size:.93f,MinPixels:11),boat);
        w.AddGlow(DeckLamp,new Glow3D(Stern,Size:.78f,MinPixels:10,
            Direction:Vector3.UnitZ,Power:1.4f),boat);
        for(int i=0;i<12;i++)
            w.AddGlow(BuoyLamp,new Glow3D(Beacon,Size:2.1f,MinPixels:26,
                FadeStart:95,MaxDistance:160),marker+i);
        hidden=false;
    }

    void UpdateLights(World3DGl w,Matrix4x4[] pose)
    {
        if(!lamps){
            if(hidden)return;
            Array.Clear(tints);
            w.SetGlowTints(firstGlow,tints);
            w.SetPointLights([]);
            hidden=true;
            return;
        }
        hidden=false;
        var hull=pose[boat];
        tints[0]=new(Port,.93f);
        tints[1]=new(Starboard,.78f);
        tints[2]=new(Stern,.78f);
        points[0]=new(Vector3.Transform(RailLamp(-1)+Vector3.UnitY*.07f,hull),Port,2.3f,.59f);
        points[1]=new(Vector3.Transform(RailLamp(1)+Vector3.UnitY*.07f,hull),Starboard,1.7f,.59f);
        points[2]=new(Vector3.Transform(DeckLamp+new Vector3(0,-.12f,.16f),hull),Stern,1.15f,.83f);
        int count=3;
        for(int i=0;i<12;i++){
            var position=Vector3.Transform(BuoyLamp,pose[marker+i]);
            float flash=.27f+.73f*MathF.Pow(.5f+.5f*MathF.Cos(time*4.2f),8);
            if(lastLight/Weather.Length is 2 or 3)flash=.47f+1.18f*flash;
            tints[3+i]=new(Beacon,flash*1.62f);
            float reach=Math.Clamp((56-MathF.Abs(position.Z))*.075f,0,1);
            if(reach>0 && count<points.Length)
                points[count++]=new(position+Vector3.UnitY*.16f,Beacon,flash*2.7f*reach,3.8f);
        }
        w.SetPointLights(points.AsSpan(0,count));
        w.SetGlowTints(firstGlow,tints);
    }
}
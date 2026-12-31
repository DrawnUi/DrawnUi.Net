using static System.MathF;

namespace Isles;

public sealed partial class IslesPage
{
    // Coordinates match Pose: forward is -Z. Circle chain follows tapered bow and stern.
    static readonly (float z,float r)[] HullSections=[
        (-3.08f,.34f),(-2.53f,.68f),(-1.92f,.94f),(-1.25f,1.12f),
        (-.54f,1.22f),(.21f,1.25f),(.95f,1.2f),(1.64f,1.09f),(2.15f,.6f)];
    struct Mooring
    {
        public int GateId;
        public float Offset,Velocity,Lean,Side;
    }
    // Score only once stern has cleared. Preserve displacement as visible gate slots shift.
    readonly Mooring[] moorings=new Mooring[4];
    float drift,bank;
    bool struck;
    static float GateZ(int g,float travelled)=>travelled-25-g*GateSpacing;
    static float MarkerX(int g,int j)=>Lane(g)+j*8-4;
    static int Slot(int g,int j)=>(g&1)*2+j;
    float HullYaw=>-steer*.27f;
    const float Limit=10;

    void ResetContacts()
    {
        Array.Clear(moorings);
        drift=bank=0;
        struck=false;
        // The wake starts over with the run.
        Array.Clear(trailX);
        sampleAt=head=0;
    }

    void Advance(float seconds)
    {
        int steps=Math.Max(1,(int)Ceiling(seconds*120));
        float dt=seconds/steps;
        for(int i=0;i<steps;i++){
            time+=dt;
            speed+=((slow?4:gas?21:12)-speed)*(1-Exp(-2*dt));
            distance+=speed*dt;
            float input=(right?1:0)-(left?1:0);
            if(auto)target=Lane(gate);
            else if(input!=0)target=Math.Clamp(x+input*1.9f,-Limit,Limit);
            steer+=(Math.Clamp((target-x)*.72f,-1,1)-steer)*(1-Exp(-10*dt));
            drift*=Exp(-4.5f*dt);
            bank*=Exp(-6*dt);
            x=Math.Clamp(x+(steer*8+drift)*dt,-Limit,Limit);
            float yaw=HullYaw,s=Sin(yaw),c=Cos(yaw);
            ResolveShore(s,c);
            for(int g=Math.Max(0,gate-1);g<=gate;g++){
                float z=GateZ(g,distance);
                if(z < -4 || z > 35)continue;
                for(int j=0;j<2;j++){
                    ref var b=ref moorings[Slot(g,j)];
                    if(b.GateId!=g)b=new(){GateId=g};
                    b.Velocity+=(-19*b.Offset-5*b.Velocity)*dt;
                    b.Offset+=b.Velocity*dt;
                    b.Lean*=Exp(-4*dt);
                    if(g!=gate)continue;
                    float dx=MarkerX(g,j)-x;
                    foreach(var (center,r) in HullSections){
                        float dz=z-center*c, reach=r+.434f;
                        if(Abs(dz)>=reach)continue;
                        float width=Sqrt(reach*reach-dz*dz);
                        float gap=dx+b.Offset-center*s;
                        if(b.Side==0){
                            if(Abs(gap)>=width)continue;
                            b.Side=gap==0?(j==0?-1:1):Sign(gap);
                            float direct=Clamp01(-dz/reach);
                            float force=(.08f+.24f*direct*direct)*speed;
                            speed-=force;
                            drift-=b.Side*force*.68f;
                            bank=-b.Side*Min(.13f,force*.034f);
                            b.Velocity=b.Side*Min(6,force*1.6f);
                            b.Lean=b.Side*Min(.54f,force*.16f);
                            struck=true;
                        }
                        // Keep buoy on original side until entire hull has passed.
                        float overlap=width-gap*b.Side;
                        if(overlap>0){
                            b.Offset+=b.Side*overlap;
                            if(b.Velocity*b.Side<0)b.Velocity=0;
                        }
                    }
                }
            }
            if(GateZ(gate,distance)>=3.3f){
                if(gate%8==0)passed=0;
                if(!struck && Abs(Lane(gate)-x)<4)passed++;
                gate++;struck=false;Score();
            }
            RecordWake();
        }
    }
    static float Clamp01(float value)=>Math.Clamp(value,0,1);

    // Sample exposed parts of shore rocks during placement. Ignore distant rocks entirely.
    readonly List<(int island,float x,float z)> shore=new();
    static float IslandZ(int island,float travelled)=>40-((island*23+50-travelled%230+230)%230);
    void ResolveShore(float s,float c)
    {
        if(Abs(x)<8)return;
        float push=0;
        foreach(var p in shore){
            if(Abs(p.x-x)>2.2f)continue;
            float z=p.z+IslandZ(p.island,distance);
            if(Abs(z)>4)continue;
            foreach(var (center,r) in HullSections){
                float dz=z-center*c;
                if(Abs(dz)>=r)continue;
                push=Max(push,Sqrt(r*r-dz*dz)-(p.x-x-center*s)*Sign(x));
            }
        }
        if(push<=0)return;
        int side=Sign(x);
        x-=side*push;
        if(drift*side> -1){
            speed*=.75f;
            drift=-side*5;
            bank=-side*.13f;
            target=x-side*1.3f;
        }
    }
}

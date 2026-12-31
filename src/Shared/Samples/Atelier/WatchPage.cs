using System.Diagnostics;
using System.Numerics;
using System.Text;
using static System.MathF;
using static Atelier.Watch;
namespace Atelier;

public sealed partial class WatchPage : SkiaLayer
{
    readonly SkiaScene3D scene=new() {
        HorizontalOptions=LayoutOptions.Fill, VerticalOptions=LayoutOptions.Fill,
        ToneMapping=ToneMapping.AcesFilmic, GroundShadow=0,
        Shadows=true, ShadowQuality=ShadowQuality3D.Maps, ShadowSoftness=.45f,
        Bloom=new Bloom(.07f,.3f,2.2f),
        AccessibilityLabel="Atelier chronograph. Tap to separate parts."
    };
    readonly Stopwatch clock=new();
    readonly EnvironmentImage studio=EnvironmentImage.FromHdr(Asset("studio.hdr"),1024,
    [
        // Light strips as in a watch photo: one long and cool, a thin twin beside it, a warm one across.
        new(139,-17,3.5f,43,new(2.4f,2.7f,3.1f),24,1.7f),
        new(145,-17,1.7f,49,new(1.2f,1.5f,1.9f),24,.65f),
        new(158,-23,4.6f,46,new(2.1f,2,1.8f),34,2.2f)
    ]);
    readonly PostChain3D scanPasses=new(
        new("edges", Shader("edges")), new("horizontal", Shader("horizontal"),2),
        new("vertical", Shader("vertical"),2),new("finish",Shader("scan"),Input:"edges"));
    readonly string scratches=Shader("brushed");
    static string Shader(string name)=>Encoding.UTF8.GetString(Asset(name+".sksl"));
    bool steel, lacquer, brushed=true, leather, crystal=true, macro, exploded, scan, pressed;
    float previous,separation,zoom,reveal,strapView,pressure;
    int inspection=-1;
    public WatchPage()
    {
        VerticalOptions=LayoutOptions.Fill;
        FillGradient=new SkiaGradient {StartXRatio=0,StartYRatio=0,EndXRatio=.88f,EndYRatio=.75f,
            Colors=new List<Color>{Color.FromRgb(50,66,76),Black}};
        void Mount(string name,Model3D model,string parent=null)
        {
            scene.Model(name,model);
            if(!scene.AddXyz(name,name,Vector3.Zero) || parent!=null&&!scene.Attach(name,parent))
                throw new InvalidOperationException("Cannot place "+name);
        }
        Mount("case",Face());
        Mount("body",Watch.Body(),"case");
        Mount("hardware",Hardware(),"body");
        Mount("movement",Movement(),"body");
        Mount("bracelet",Bracelet(),"body");
        Mount("leather",Leather(),"body");
#if CODEC_BRIDGE
        scene.ModelFromGltf("inserts",Asset("khr.gltf"),uri => uri switch {
            "khr.bin" or "leather.ktx2" => Asset(uri),
#else
        scene.ModelFromGltf("inserts",Asset("strap.gltf"),uri => uri switch {
            "strap.bin" or "leather.jpg" => Asset(uri),
#endif
            _ => throw new InvalidDataException(uri)
        });
        if(!scene.AddXyz("grain","inserts",Vector3.Zero) || !scene.Attach("grain","leather"))
            throw new InvalidOperationException("Cannot attach strap inserts");
        Mount("rim",Rim(),"case"); Mount("glass",Crystal(),"case");
        Mount("hour",Hand("hour",.44f,.063f),"case");
        Mount("minute",Hand("minute",.645f,.045f),"case");
        Mount("second",Hand("second",.74f,.012f,true),"case");
        Mount("sub",Hand("sub",.11f,.011f,true),"case");
        // Brushed from the center out, the dial shows a sunburst; its registers are turned in rings.
        scene.SetMaterialAnisotropy("case","face",(.86f,PI/2));
        foreach(var register in Registers) scene.SetMaterialAnisotropy("case","register-"+register.Name,(.7f,0));
        scene.SetMaterialNormalShader("case","face",Shader("sunburst"));
        foreach(string part in new[]{"sapphire","underside","edge"})
            scene.SetMaterialTransmission("glass",part,part=="edge" ? (.98f,1.77f,.0414f) : (1f,1.77f,.036f));
        scene.SetMaterialNormalShader("grain","leather",Shader("leather"));
        scene.Tapped3D+=(_,hit)=>{
            if(!exploded){Toggle(7);return;}
            int index=hit.Object switch {
                "body"=>2,"rim"=>0,"movement"=>3,"hardware"=>4,"hour"=>5,"minute"=>6,"second"=>7,
                "glass"=>8,"leather" or "grain"=>9,_=>1
            };
            inspection=inspection==index?-1:index;
            if(index==9&&inspection<0)pressed=false;
            Refresh();
        };
        Children.Add(scene);
        BuildUi();
        Refresh();
        Frame(0,1.35f);
    }

    /// <summary>Runs the watch; <paramref name="still"/> sets the time of each frame instead of the clock (a picture that repeats).</summary>
    public void Start(Canvas canvas,Func<float> still=null)
    {
        clock.Start();
        canvas.WasDrawn+=(_,_)=>{
            float aspect=(float)(scene.Width/Max(1,(float)scene.Height));
            if(aspect>0) Frame(still?.Invoke()??(float)clock.Elapsed.TotalSeconds,aspect);
        };
    }

    void Frame(float t,float aspect)
    {
        float follow=1-Exp(-8*Math.Clamp(t-previous,0,.06f));
        previous=t;
        void Ease(ref float a,bool target)=>a+=((target?1:0)-a)*follow;
        Ease(ref separation,exploded);Ease(ref zoom,macro);
        Ease(ref reveal,inspection==3);Ease(ref strapView,inspection==9);Ease(ref pressure,pressed);
        bool wide=aspect>1.1f;
        LayoutControls(wide);
        float e=separation,close=reveal*reveal;
        float slide=reveal*(3.15f+Max(0,aspect-1.35f)*1.45f);
        void Place(string name,float x,float y,float z,float rx=0,float rz=0)
            =>scene.SetTransform(name,new(x,y,z),new(rx,0,rz),Vector3.One);
        Place("case",(wide?.4f:0)-slide,0,0,0,-7);
        Place("body",Cos(7*PI/180)*slide,Sin(7*PI/180)*slide,-.72f*e);
        Place("glass",0,0,.21f+1.26f*e,90);
        Place("rim",0,0,.11f+.88f*e);
        Place("sub",0,-.323f,.171f,0,160-6*t);
        Place("hour",0,0,.18f+.3f*e,0,55-t/120);
        Place("minute",0,0,.198f+.426f*e,0,-60-.1f*t);
        Place("second",0,0,.218f+.566f*e,0,-156-6*t);
        scene.SetVisible("movement",e>.002f);
        if(e>.002f)foreach(var (name,_,_,teeth,phase,dir) in Train)
            scene.SetNodePose("movement",name,null,new(0,0,phase-dir*t*192/teeth));
        if(leather && inspection==9) scene.PoseAt("grain","Flex",.42f+.54f*pressure);
        float yaw=.29f+.17f*Sin(t*.48f)+.62f*e;
        yaw+=(.32f+.09f*Sin(t*.48f)-yaw)*close;
        float pitch=.25f+.17f*e-.23f*close;
        float distance=((wide?5.05f:5.55f)-1.8f*zoom+.7f*e-(2.48f-.86f*Math.Clamp((1.15f-aspect)/.43f,0,1))*close)
            *Max(1,.72f/Max(aspect,.12f));
        var eye=new Vector3(Sin(yaw)*distance,pitch*distance,Cos(yaw)*distance);
        var aim=new Vector3(0,0,.1f+.24f*e-1.06f*close);
        if(strapView>.001f&&scene.NodeWorldTransform("grain","upper") is {} strap){
            var center=strap.Translation+new Vector3(wide?-.17f:0,-.19f,0);
            aim=Vector3.Lerp(aim,center,strapView);
            eye=Vector3.Lerp(eye,center+new Vector3(.54f,.44f,1.98f)*Max(1,.63f/aspect),strapView);
        }
        scene.Camera=new Camera3D(eye,aim,36,.05f,60);
        // A lamp from the upper left, its cone kept on the case: hands and markers throw fine shadows on the dial.
        // Lights count x right, y toward the viewer, z up.
        Vector3 lamp=new(-2.3f,3.2f,2.6f);
        scene.Lights=[Light.Spot(new Vector3(-slide+(wide?.4f:0),0,0)+lamp,-lamp,Color.FromRgb(255,247,234),1.7f,0,8,17)];
        // Contact shade reaches 0.09 of a case radius; the setting counts in parts of the control's diagonal.
        scene.AmbientOcclusion=new AmbientOcclusion(.09f/Sqrt((float)(scene.Width*scene.Width+scene.Height*scene.Height)+1),1.3f);
        // The studio light swings slowly; with the parts apart it turns to where they catch it best.
        float light=25+Sin(t*.38f)*32;
        float opened=Atan2(Sin(yaw)*distance-(wide?.4f:0),Cos(yaw)*distance+.72f)*180/PI-49+5.6f*Sin(t*.71f);
        scene.Environment=new Environment3D(studio,.85f,light+e*(opened-light));
        if(scan)scene.SetShaderUniform("uSweep",1.36f*Sin(t*.83f));
        if(inspection>=0){
            var (obj,node,_,_)=Parts[inspection];
            var pos=scene.NodeWorldTransform(obj,node)?.Translation??aim;
            scene.DepthOfField=new DepthOfField(Vector3.Distance(eye,pos)-.05f,.4f,.062f,.017f);
        }
    }
}

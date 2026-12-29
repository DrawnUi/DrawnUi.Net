using System.Numerics;
using static System.MathF;
using V = System.Numerics.Vector3;
namespace Isles;
public sealed partial class IslesPage
{
    static readonly string[] Times=["Midday","Sundown","Night","Midnight","Local","Sunrise"];
    static readonly string[] Weather=["Dry","Rain","Fog"];
    int hourMode,weather,camera;
    bool motion,resetMotion=true;
    readonly SkiaLabel motionText=Caption("Motion off",14);
    bool auto,compact,bloom=true,focus,grade=true;
    readonly SkiaLabel clockText=Caption("Midday",13),weatherText=Caption("Dry",13),
        cameraText=Caption("Camera A",13),autoText=Caption("Autopilot off",13),
        bloomText=Caption("Bloom on",14),focusText=Caption("Focus off",14),gradeText=Caption("Grade on",14);
    readonly SkiaStack options=new(){IsVisible=false,Spacing=5,HorizontalOptions=LayoutOptions.End,
        VerticalOptions=LayoutOptions.Start,Margin=new Thickness(0,102,16,0)};
    readonly SkiaRow controls=new(){Spacing=6,HorizontalOptions=LayoutOptions.Center,
        VerticalOptions=LayoutOptions.End,Margin=new Thickness(0,0,0,16)};
    readonly List<SkiaShape> buttons=[];
    void UpdateLabels(){
        autoText.Text=(compact?"Auto":"Autopilot")+(auto?" on":" off");
        cameraText.Text=(compact?"Cam ":"Camera ")+(char)('A'+camera);
        weatherText.Text=Weather[weather];clockText.Text=Times[hourMode];
        motionText.Text=motion?"Motion on":"Motion off";
        focusText.Text=focus?"Focus on":"Focus off";
        bloomText.Text=bloom?"Bloom on":"Bloom off";
        gradeText.Text=grade?"Grade on":"Grade off";
        view.Update();
    }
    void Manual(){
        if(!auto)return;
        auto=false;camera=1;resetMotion=true;target=x;UpdateLabels();
    }
    void TogglePilot(){
        if(auto){Manual();return;}
        auto=true;target=x;UpdateLabels();
    }
    void NextCamera(){resetMotion=true;camera=(camera+1)%4;UpdateLabels();}
    void NextWeather(){weather=(weather+1)%Weather.Length;UpdateLabels();}
    void NextTime(){hourMode=(hourMode+1)%6;UpdateLabels();}
    void SetControls(){
        void Add(SkiaLabel text,int width,Action tap){
            text.TextColor=Color.FromRgb(219,232,247).WithAlpha(.89f);
            var button=new SkiaShape{HeightRequest=38,WidthRequest=width,CornerRadius=19,
                BackgroundColor=Color.FromRgb(9,22,36).WithAlpha(.66f),Children={text}};
            buttons.Add(button);controls.Children.Add(button.OnTapped(_=>tap()));
        }
        Add(autoText,112,TogglePilot);Add(cameraText,100,NextCamera);
        Add(weatherText,86,NextWeather);Add(clockText,94,NextTime);
        Children.Add(controls);
        void Option(SkiaLabel label,Action tap){
            options.Children.Add(new SkiaShape{WidthRequest=132,HeightRequest=34,CornerRadius=12,
                BackgroundColor=Navy,Children={label}}.OnTapped(_=>{tap();UpdateLabels();}));
        }
        Option(lampCaption,ToggleLights);
        Option(motionText,()=>{motion=!motion;resetMotion=true;});
        Option(bloomText,()=>bloom=!bloom);
        Option(focusText,()=>focus=!focus);
        Option(gradeText,()=>grade=!grade);
        Option(Caption("Restart",14),()=>{options.IsVisible=false;Restart();});
        Children.Add(options);
    }

    void ResizeControls(double width){
        bool small=width<590;
        if(buttons.Count!=4||small==compact)return;
        compact=small;
        int[] sizes=small?[76,62,52,74]:[112,100,86,94];
        for(int i=0;i<4;i++)buttons[i].WidthRequest=sizes[i];
        controls.Spacing=small?4:6;
        UpdateLabels();
    }

    void SetCamera(SkiaWorld3D scene){
        bool portrait=scene.Width<scene.Height;
        var eye=new V(x*.92f+1.74f,3.31f,9.16f);
        var aim=new V(x*.81f-.38f,1.29f,-3.4f);
        float fov=portrait?70:53;
        switch(camera){
            case 1:
                eye=new(x-steer*1.25f,2.54f,8.3f);
                aim=new(x+steer*1.8f,1.14f,-6);break;
            case 2:
                eye=new(x,6.8f,12);
                aim=new(x,.62f,-3.4f);break;
            case 3:
                var hull=scene.Transforms[boat];
                eye=V.Transform(new(0,1.58f,-.82f),hull);
                aim=eye+new V(-Sin(HullYaw)*13,-1.47f,-Cos(HullYaw)*13);
                fov=portrait?85:68;break;
        }
        scene.Camera=new(eye,aim,fov,.15f,500);
    }

    static readonly V RainCenter=new(0,0,-9);
    int rain,sprayLeft,sprayRight,lastLight=-1;
    void InstallSpray(World3DGl w){
        lastLight=-1;
        int Spray(int side)=>w.AddParticles(new(side*1.08f,.04f,1.4f),
            new ParticleSystem3D(320,new(.12f,.04f,.57f),new(side*3.25f,1.75f,8.4f),
                new(1.33f,1.21f,2.23f),new(0,-9.8f,0),.61f,.023f,.073f,
                new(.81f,.96f,1,.71f),Seed:(uint)(32+side)),boat);
        sprayLeft=Spray(-1);sprayRight=Spray(1);
        rain=w.AddRain(RainCenter,new Rain3D(Count:Phone?2700:8200,HalfWidth:21,HalfDepth:24,
            Wind:new(2.2f,.48f),FallSpeed:12.8f,Shutter:.017f,Width:.014f,RippleRadius:.17f,
            Color:new(.81f,.9f,1,.48f)));
    }

    static int LocalTime(int h)=>h switch{>=5 and <=7=>5,>=8 and <=16=>0,>=17 and <=19=>1,20 or 21 or 22 or 4=>2,_=>3};
    void Conditions(World3DGl w){
        int mode=hourMode==4?LocalTime(DateTime.Now.Hour):hourMode;
        bool storm=weather==1,fog=weather==2;
        (V sun,V color,V skyTint,float light,float exposure)=mode switch{
            1=>(new V(-.78f,.28f,-.56f),new V(1,.49f,.21f),new V(1.7f,.58f,.26f),.74f,-.25f),
            2=>(new V(-.57f,.57f,.58f),new V(.35f,.55f,1),new V(.065f,.085f,.18f),.265f,-.43f),
            3=>(new V(.28f,.78f,-.56f),new V(.23f,.45f,.95f),new V(.022f,.034f,.074f),.147f,-.74f),
            5=>(new V(.72f,.29f,-.63f),new V(1,.69f,.43f),new V(1.56f,.78f,.67f),.78f,-.14f),
            _=>(new V(-.45f,.82f,.37f),new V(1,.924f,.81f),V.One,1f,0f)};
        float direct=storm?.29f:fog?.19f:1;
        float ambient=light*(storm?.65f:1);
        if(lastLight!=mode*Weather.Length+weather){
            lastLight=mode*Weather.Length+weather;
            w.SetLighting(sun,color*(2.1f*direct*light),new V(.33f,.425f,.55f)*ambient,
                new V(.11f,.16f,.2f)*ambient,new V(.17f,.64f,.93f)*ambient,1024,42,new(0,0,-10),
                fog?(Phone?.016f:.0036f):storm?.013f:.0028f,.104f);
            V haze=fog?new(.41f,.5f,.57f):storm?new(.25f,.33f,.4f):new(.34f,.46f,.62f);
            w.SetEnvironmentLight(ambient,haze*(.35f*ambient+.65f*Sqrt(ambient)),color*(.59f*direct*light));
            for(int i=0;i<TrailCount;i++)w.SetTint(wake+i,new Vector4(1,1,1,.23f+.77f*ambient));
            w.SetTint(sky,new Vector4(skyTint*(storm?.4f:1),1));
            w.SetSurface(water,storm?.97f:.84f,.72f*Sqrt(light),castsShadow:false);
        }
        // Course scrolls toward camera. Undo that offset so wind drifts over islands.
        V mist=mode switch{
            1=>new(.54f,.39f,.29f),5=>new(.54f,.42f,.4f),
            2=>new(.039f,.072f,.13f),3=>new(.013f,.029f,.058f),_=>new(.38f,.51f,.59f)};
        w.SetVolumetricFog(fog&&!Phone?new VolumetricFog3D(
            Density:.036f,BaseHeight:.42f,HeightFalloff:.39f,Start:6,Color:mist,
            SunColor:color*(light*.36f),Offset:new(0,0,-distance),Wind:new(1.65f,0,.32f),
            Scale:19,Variation:.94f,Distance:135,Steps:16,Divisor:2,LightScatter:.83f):null);
        w.SetRainState(rain,RainCenter,time,storm?.46f+.54f*ambient:0,distance,speed);
        float foamAlpha=Math.Clamp((speed-2)/12,.03f,1)*(.22f+.78f*ambient);
        w.SetParticleState(sprayLeft,new(-1.08f,.04f,1.4f),time,foamAlpha);
        w.SetParticleState(sprayRight,new(1.08f,.04f,1.4f),time,foamAlpha);
        float contrast=grade?(light<.3f?.963f:1.05f):1,saturation=grade?(storm?.52f:fog?.68f:1.1f):1;
        // Phones color the materials while they draw. The finishing pass runs only for bloom and focus.
        if(Phone)w.SetColorLook(new(exposure,contrast,saturation));
        w.SetPostProcessing(Phone&&!bloom&&!focus?null:new PostProcessing3D(Bloom:bloom?(light<.3f?.67f:.23f):0,
            Threshold:light<.3f?.62f:.86f,FocusDistance:camera switch{2=>14,3=>26,_=>9},
            FocusRange:camera==3?12:4,BlurPixels:focus?5:0,Exposure:exposure,
            Contrast:contrast,Saturation:saturation));
    }
}

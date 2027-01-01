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

    /// <summary>Seconds a change of weather or hour takes.</summary>
    const float FadeSeconds = 4;

    static readonly V RainCenter = new(0, 0, -9);
    int rain;
    Mood from, to, mood;
    int shown = -1;
    float fade = 1;
    PreparedState3D middleState, endState;

    void InstallRain(World3DGl w)
    {
        shown = -1;
        rain = w.AddRain(RainCenter, new Rain3D(Count: Phone ? 2700 : 8200, HalfWidth: 21, HalfDepth: 24,
            Wind: new(2.2f, .48f), FallSpeed: 12.8f, Shutter: .017f, Width: .014f, RippleRadius: .17f,
            Color: new(.81f, .9f, 1, .48f)));
    }

    static int LocalTime(int h) => h switch { >= 5 and <= 7 => 5, >= 8 and <= 16 => 0, >= 17 and <= 19 => 1, 20 or 21 or 22 or 4 => 2, _ => 3 };

    /// <summary>
    /// Fades to the chosen weather and hour. What the new state draws with (rain, fog) is made ready in the background
    /// first, so the boat keeps going at full speed through the change.
    /// </summary>
    void Conditions(World3DGl w, float seconds)
    {
        int hour = hourMode == 4 ? LocalTime(DateTime.Now.Hour) : hourMode;
        int wanted = hour * Weather.Length + weather;
        if (shown != wanted)
        {
            var next = Mood.Of(hour, weather, Phone);
            DropStates();

            // The first picture and a paused game show the new state at once.
            if (shown < 0 || IsPaused)
            {
                mood = to = next;
                fade = 1;
            }
            else
            {
                from = mood;
                to = next;
                fade = 0;
                var middle = Mood.Lerp(from, to, .5f);
                middleState = view.PrepareState(world => Apply(world, middle));
            }

            shown = wanted;
            Apply(w, mood);
        }
        else if (fade < 1 && !IsPaused)
        {
            if (middleState != null && endState == null)
            {
                endState = view.PrepareState(world => Apply(world, to));
            }
            else if (view.IsStateReady(middleState) && view.IsStateReady(endState))
            {
                fade = Math.Min(1, fade + Math.Clamp(seconds - lastSeconds, 0, .1f) / FadeSeconds);
            }

            mood = Mood.Lerp(from, to, fade * fade * (3 - 2 * fade));
            Apply(w, mood);
            if (fade >= 1)
                DropStates();
        }

        lastSeconds = seconds;
        ApplyMoving(w, mood);
        UpdateSpray(w);
    }

    float lastSeconds;

    void DropStates()
    {
        middleState?.Dispose();
        endState?.Dispose();
        middleState = endState = null;
    }

    /// <summary>Light, air, sky and water: set when the mood changes.</summary>
    void Apply(World3DGl w, Mood m)
    {
        w.SetLighting(m.Sun, m.SunColor * (2.1f * m.Direct * m.Light), new V(.33f, .425f, .55f) * m.Ambient,
            new V(.11f, .16f, .2f) * m.Ambient, new V(.17f, .64f, .93f) * m.Ambient, 1024, 42, new(0, 0, -10), m.AirDensity, .104f);
        w.SetEnvironmentLight(m.Ambient, m.Haze * (.35f * m.Ambient + .65f * Sqrt(m.Ambient)), m.SunColor * (.59f * m.Direct * m.Light));

        for (int i = 0; i < TrailCount; i++)
            w.SetTint(wake + i, new Vector4(1, 1, 1, .23f + .77f * m.Ambient));

        w.SetTint(sky, new Vector4(m.SkyTint, 1));
        w.SetSurface(water, m.WaterReflection, .72f * Sqrt(m.Light), castsShadow: false);
        ApplyMoving(w, m);
    }

    /// <summary>Rain, fog and picture finish: they follow the boat, the camera and the switches, so every frame.</summary>
    void ApplyMoving(World3DGl w, Mood m)
    {
        // Course scrolls toward camera. Undo that offset so wind drifts over islands.
        w.SetVolumetricFog(m.Fog > 0 && !Phone ? new VolumetricFog3D(
            Density: .036f, BaseHeight: .42f, HeightFalloff: .39f, Start: 6, Strength: m.Fog, Color: m.Mist,
            SunColor: m.SunColor * (m.Light * .36f), Offset: new(0, 0, -distance), Wind: new(1.65f, 0, .32f),
            Scale: 19, Variation: .94f, Distance: 135, Steps: 16, Divisor: 2, LightScatter: .83f) : null);
        w.SetRainState(rain, RainCenter, time, m.Rain * (.46f + .54f * m.Ambient), distance, speed);

        float contrast = grade ? m.Contrast : 1, saturation = grade ? m.Saturation : 1;

        // Phones color the materials while they draw. The finishing pass runs only for bloom and focus.
        if (Phone)
            w.SetColorLook(new(m.Exposure, contrast, saturation));

        w.SetPostProcessing(Phone && !bloom && !focus ? null : new PostProcessing3D(
            Bloom: bloom ? m.Bloom : 0, Threshold: m.Threshold,
            FocusDistance: camera switch { 2 => 14, 3 => 26, _ => 9 }, FocusRange: camera == 3 ? 12 : 4, BlurPixels: focus ? 5 : 0,
            Exposure: m.Exposure, Contrast: contrast, Saturation: saturation));
    }
}

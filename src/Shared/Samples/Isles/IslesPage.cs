using DrawnUi.Gaming;

using static System.MathF;

using M = System.Numerics.Matrix4x4;

using V = System.Numerics.Vector3;

namespace Isles;



public sealed partial class IslesPage : DrawnGame

{

    readonly SkiaWorld3D view = new() { AdaptiveResolution=true, Density=new Density3D(1.65f, 1_300_000), MinimumScale=.25f, VisibilityDistance=260, HorizontalOptions=LayoutOptions.Fill, VerticalOptions=LayoutOptions.Fill,

        Msaa=true, ScreenReflections=true, AccessibilityLabel="Island slalom. Steer with arrow keys or tap sides." };

    static readonly Color Navy=Color.FromRgb(5,24,34).WithAlpha(.73f), White=Color.FromRgb(255,252,238);

    static SkiaLabel Caption(string text,int size)=>new(text){FontFamily="FontTextTitle",FontSize=size,

        TextColor=White,VerticalOptions=LayoutOptions.Center,HorizontalOptions=LayoutOptions.Center};

    readonly SkiaLabel score=Caption("0 / 8",17), knots=Caption("24 kn",15), play=Caption("Pause",14);

    bool left,right,gas,slow;

    int passed,gate;

    float distance,x,steer,speed=12,time,target;

    const float GateSpacing=40;

    static float Lane(int gate)=>5*Sin(gate*PI*.75f);

    readonly SkiaLabelFps fps=new(){

        FontSize=12,FontFamily="FontTextTitle",TextColor=Color.FromRgb(219,232,247).WithAlpha(.85f),

        BackgroundColor=Color.FromRgb(9,22,36).WithAlpha(.49f),Padding=new Thickness(8,4),

        HorizontalOptions=LayoutOptions.End,VerticalOptions=LayoutOptions.End,Margin=new Thickness(0,0,16,14)};

    protected override void OnLayoutChanged()

    {

        base.OnLayoutChanged();

        ResizeControls(MeasuredSize.Units.Width);

        bool narrow=MeasuredSize.Units.Width<590;

        fps.VerticalOptions=narrow?LayoutOptions.Start:LayoutOptions.End;

        fps.Margin=new Thickness(0,narrow?62:0,16,14);

    }



    public IslesPage()

    {

        HorizontalOptions=VerticalOptions=LayoutOptions.Fill;

        if (Phone)
            SetPhoneQuality();

        view.Build=Build;

        view.Frame=RenderPose;

        Children.Add(view);

        Children.Add(fps);

        Children.Add(new SteeringSurface(this) {

            HorizontalOptions=LayoutOptions.Fill, VerticalOptions=LayoutOptions.Fill

        });

        SkiaShape Pill(SkiaLabel text,int width)=>new(){WidthRequest=width,HeightRequest=38,CornerRadius=10,

            BackgroundColor=Navy,Children={text}};

        var home=new SkiaRow {Spacing=7,Margin=new Thickness(16,16,0,0),HorizontalOptions=LayoutOptions.Start,

            VerticalOptions=LayoutOptions.Start,Children={Pill(Caption("M A U I",14),68),Pill(score,59)}};

        Children.Add(home);

        var panel=new SkiaRow {Spacing=7,Margin=new Thickness(0,16,16,0),HorizontalOptions=LayoutOptions.End,

            VerticalOptions=LayoutOptions.Start,Children={Pill(knots,54),Pill(play,61).OnTapped(_=>TogglePause()),Pill(Caption("•••",16),39).OnTapped(_=>options.IsVisible=!options.IsVisible)}};

        Children.Add(panel);

        SetControls();

    }

    // Full-size hit surface below HUD, including after portrait or landscape resize.

    sealed class SteeringSurface(IslesPage game) : SkiaShape

    {

        public override ISkiaGestureListener ProcessGestures(SkiaGesturesParameters args, GestureEventProcessingInfo info)

        {

            if(args.Type!=TouchActionResult.Tapped)

                return base.ProcessGestures(args,info);

            if(game.options.IsVisible){game.options.IsVisible=false;return this;}

            if(!game.IsPaused)

            {

                game.Manual();

                int direction=args.Event.Location.X<DrawingRect.MidX ? -1 : 1;

                game.target=Math.Clamp(game.target+direction*3,-10,10);

            }

            return this;

        }

    }



    void TogglePause()

    {

        if (IsPaused) Resume();

        else Pause();

    }



    protected override void OnPaused()

    {

        StopLoop();

        left=right=gas=slow=false;

        play.Text="Resume";

        view.Update();

    }



    protected override void OnResumed()

    {

        play.Text="Pause";

        StartLoop();

        view.Update();

    }



    void Restart()

    {

        resetMotion=true;
        distance=x=steer=target=time=0;

        ResetContacts();

        RecordWake();

        speed=12;

        passed=gate=0;

        if(IsPaused) Resume();

        Score();

        view.Update();

    }



    void Score()=>score.Text=gate==0?"0 / 8":$"{passed} / {1+(gate-1)%8}";



    public override void OnKeyDown(InputKey key)=>Key(key,true);

    public override void OnKeyUp(InputKey key)=>Key(key,false);

    void Key(InputKey k,bool down)

    {

        if(down && k is InputKey.KeyA or InputKey.KeyD or InputKey.KeyW or InputKey.KeyS or InputKey.ArrowLeft or InputKey.ArrowRight or InputKey.ArrowUp or InputKey.ArrowDown)Manual();

        switch(k){

            case InputKey.ArrowLeft:case InputKey.KeyA:left=down;break;

            case InputKey.ArrowRight:case InputKey.KeyD:right=down;break;

            case InputKey.ArrowUp:case InputKey.KeyW:gas=down;break;

            case InputKey.ArrowDown:case InputKey.KeyS:slow=down;break;

            case InputKey.KeyL:if(!down)ToggleLights();break;

            case InputKey.KeyP:if(!down)TogglePause();break;

            case InputKey.KeyR:if(!down)Restart();break;

            case InputKey.KeyC:if(!down)NextCamera();break;

            case InputKey.KeyM:if(!down){motion=!motion;resetMotion=true;UpdateLabels();}break;
            case InputKey.KeyT:if(!down)NextTime();break;

            case InputKey.KeyY:if(!down)NextWeather();break;

            case InputKey.KeyF:if(!down){focus=!focus;UpdateLabels();}break;

            case InputKey.KeyB:if(!down){bloom=!bloom;UpdateLabels();}break;

            case InputKey.KeyG:if(!down){grade=!grade;UpdateLabels();}break;

        }

        view.Update();

    }

    public override void OnDisposing(){

        StopLoop();

        base.OnDisposing();

    }



    public override void GameLoop(float deltaSeconds)

    {

        if(IsPaused) return;

        Advance(Math.Clamp(deltaSeconds,0,.1f));

        int k=(int)Round(speed*1.944f);

        if(k!=prev){knots.Text=k+" kn";prev=k;}

        view.Update();

    }



    // Paint may run on resize or during pause. Only GameLoop advances simulation.

    void RenderPose(SkiaWorld3D scene,float seconds)

    {

        scene.SimulationTime=time;
        scene.World.SetShutter(motion&&!IsPaused?1f/90:0,resetMotion||IsPaused);
        resetMotion=false;
        Pose(scene.Transforms);

        SetCamera(scene);

        Conditions(scene.World,seconds);

        UpdateLights(scene.World,scene.Transforms);

    }

    int prev;

}
using static Atelier.Watch;
namespace Atelier;

public sealed partial class WatchPage
{
    static readonly (string Object,string Node,string Title,string Detail)[] Parts=[
        ("rim","rim","Bezel","Polished inner chamfer"), ("case","face","Dial","3 registers"),
        ("body","body","Case","42 mm"), ("movement","center","Movement","5 wheels"),
        ("hardware","crown1","Crown","30 flutes"), ("hour","hour","Hour hand","Inlaid lume"),
        ("minute","minute","Minute hand","Inlaid lume"), ("second","second","Seconds","60 s per turn"),
        ("glass","sapphire","Crystal","0.76 mm sapphire"), ("upper","grain","Leather","Rolled edges")
    ];
    readonly SkiaLabel title=Label("Chronograph",31), subtitle=Label("42 mm    /    Automatic",13);
    readonly SkiaStack controls=new(){Spacing=9,VerticalOptions=LayoutOptions.End,HorizontalOptions=LayoutOptions.Start};
    readonly SkiaShape[] chips=new SkiaShape[10];
    readonly SkiaLabel[] captions=new SkiaLabel[10];
    static readonly string[] Choices=["Champagne","Steel","Lacquer","Brushed","Leather","Crystal","Macro","Explode","Inspect","Scan"];
    static SkiaLabel Label(string text,int size)=>new(text) {
        FontSize=size,TextColor=Ivory,FontFamily="FontText",HorizontalOptions=LayoutOptions.Start
    };
    void BuildUi()
    {
        Children.Add(new SkiaStack {
            Padding=new Thickness(24,21),Spacing=4,HorizontalOptions=LayoutOptions.Start,VerticalOptions=LayoutOptions.Start,
            Children={new SkiaLabel("A T E L I E R    /    0 1"){FontFamily="FontTextTitle",FontSize=13,TextColor=Gold},title,subtitle}
        });
        for(int i=0;i<10;i++){
            int key=i;
            captions[i]=new SkiaLabel(Choices[i]){FontSize=13,FontFamily="FontTextTitle",HorizontalOptions=LayoutOptions.Center,
                VerticalOptions=LayoutOptions.Center,AccessibilityRole=Aria.RolePresentation};
            chips[i]=new SkiaShape {
                HeightRequest=41,WidthRequest=101,CornerRadius=24,AccessibilityLabel=Choices[i],
                AccessibilityRole=Aria.RoleButton,AccessibilityCanInteract=true,Children={captions[i]}
            }.OnTapped(_=>Toggle(key));
        }
        chips[9].HorizontalOptions=LayoutOptions.End;
        chips[9].VerticalOptions=LayoutOptions.Start;
        chips[9].Margin=new Thickness(0,21,18,0);
        Children.Add(chips[9]);
        for(int i=0;i<9;i+=3)
            controls.Children.Add(new SkiaRow{Spacing=7,HorizontalOptions=LayoutOptions.Center,
                Children={chips[i],chips[i+1],chips[i+2]}});
        controls.Margin=new Thickness(0,0,0,19);
        Children.Add(controls);
    }
    int lastSize;
    void LayoutControls(bool wide)
    {
        int width=Math.Clamp((int)((Width-36)/3),70,101);
        int size=width*(wide?1:-1);
        if(size==lastSize)return;
        lastSize=size;
        title.FontSize=wide?31:20;
        controls.HorizontalOptions=wide?LayoutOptions.Start:LayoutOptions.Center;
        controls.Margin=new Thickness(wide?18:0,0,0,19);
        for(int i=0;i<10;i++){
            chips[i].WidthRequest=width;
            captions[i].FontSize=width<92?11:13;
        }
    }
    internal void Toggle(int i)
    {
        switch(i){
            case 0: case 1: steel=i==1;break;
            case 2: lacquer=!lacquer;break;
            case 3: brushed=!brushed;break;
            case 4: leather=!leather;if(inspection==9)inspection=-1;pressed=false;break;
            case 5: crystal=!crystal;if(inspection==8)inspection=-1;break;
            case 6: macro=!macro;exploded=false;inspection=-1;break;
            case 7: exploded=!exploded;macro=false;inspection=-1;break;
            case 8:
                if(inspection==9){pressed=!pressed;break;}
                exploded=true;macro=false;
                inspection++;
                if(inspection==8&&!crystal)inspection++;
                if(inspection==9&&!leather)inspection=-1;
                break;
            case 9: scan=!scan;break;
        }
        Refresh();
    }
    void Refresh()
    {
        bool[] selected=[!steel,steel,lacquer,brushed,leather,crystal,macro,exploded,inspection==9?pressed:inspection>=0,scan];
        for(int i=0;i<10;i++){
            chips[i].BackgroundColor=selected[i]?Ivory:Color.FromRgb(24,34,43).WithAlpha(.86f);
            captions[i].TextColor=selected[i]?Black:Ivory;
        }
        captions[8].Text=inspection==9?(pressed?"Release":"Press"):"Inspect";
        chips[8].AccessibilityLabel=captions[8].Text;
        title.Text=inspection<0?"Chronograph":Parts[inspection].Title;
        subtitle.Text=inspection<0?"42 mm    /    Automatic":Parts[inspection].Detail;
        if(inspection<0)scene.DepthOfField=null;
        scene.SetVisible("glass",crystal);
        scene.SetVisible("bracelet",!leather);
        foreach(string name in new[]{"leather","upper","lower"})scene.SetVisible(name,leather);
        scene.PostChain=scan?scanPasses:null;
        var metal=steel?Color.FromRgb(179,194,209):Gold;
        scene.SetMaterialColor("body","body",metal);
        scene.SetMaterialColor("rim","rim",metal);
        foreach(int side in new[]{-1,1}){
            foreach(float x in new[]{-.535f,.535f})scene.SetMaterialColor("hardware",$"lug{x}/{side}",metal);
            for(int i=0;i<7;i++)foreach(int k in new[]{-1,1})scene.SetMaterialColor("bracelet",$"link{side}/{i}/{k}",metal);
        }
        for(int i=0;i<30;i++)scene.SetMaterialColor("hardware","flute"+i,metal);
        for(int i=0;i<3;i++)scene.SetMaterialColor("hardware","crown"+i,metal);
        scene.SetMaterialGlowShader("case","face",lacquer?Lacquer:null);
        scene.SetMaterialNormalShader("rim","rim",brushed?Brush:null);
        scene.SetMaterialNormalShader("body","body",brushed?Brush:null);
        scene.SetMaterialNormalShader("case","face",brushed?Brush:null);
    }

    // Material-slot approximations while C# lacks physical clearcoat and anisotropy.
    const string Lacquer="""
uniform float3 iViewDirection;
uniform float3 iNormal;
half4 main(float2 fragCoord) {
    float3 v = reflect(-normalize(iViewDirection), normalize(iNormal));
    float gloss = pow(max(0.0, dot(v, normalize(float3(-0.72,-0.31,0.84)))), 24.0);
    return half4(float3(0.09,0.12,0.15)*gloss,1.0);
}
""";
    const string Brush="""
uniform float2 iResolution;
half4 main(float2 fragCoord) {
    float2 uv = fragCoord / iResolution;
    float band = sin(uv.y*310.0 + sin(uv.y*157.0)*1.2);
    return half4(0.5, 0.5+band*0.014, 1.0, 1.0);
}
""";
}

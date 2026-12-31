using static Atelier.Watch;
using static System.MathF;
namespace Atelier;

public sealed partial class WatchPage
{
    static readonly (string Object,string Node,string Title,string Detail)[] Parts=[
        ("rim","rim","Bezel","Polished inner chamfer"), ("case","face","Dial","3 registers"),
        ("body","body","Case","42 mm"), ("movement","center","Movement","5 wheels"),
        ("hardware","crown1","Crown","30 flutes"), ("hour","hour","Hour hand","Inlaid lume"),
        ("minute","minute","Minute hand","Inlaid lume"), ("second","second","Seconds","60 s per turn"),
        ("glass","sapphire","Crystal","0.76 mm sapphire"), ("grain","upper","Leather","Rolled edges")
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
        scene.SetVisible("leather",leather);
        scene.SetVisible("grain",leather);
        if(leather && inspection!=9)scene.Hold("grain","Fit");
        scene.PostChain=scan?scanPasses:null;
        var metal=steel?Color.FromRgb(179,194,209):Gold;
        scene.SetMaterialColor("body","body",metal);
        foreach(string part in new[]{"rim","skirt","chamfer"})scene.SetMaterialColor("rim",part,metal);
        for(int i=0;i<60;i+=5)scene.SetMaterialColor("case","index"+i,metal);
        foreach(var register in Registers){
            scene.SetMaterialColor("case","ring-"+register.Name,metal);
            if(register.Name!="low")scene.SetMaterialColor("case","pivot-"+register.Name,metal);
        }
        scene.SetMaterialColor("sub","pivot-sub",metal);
        foreach(string hand in new[]{"hour","minute","second"}){
            scene.SetMaterialColor(hand,hand,metal);
            if(hand!="second")scene.SetMaterialColor(hand,hand+"-blade",metal);
        }
        foreach(int side in new[]{-1,1}){
            foreach(float x in new[]{-.535f,.535f})scene.SetMaterialColor("hardware",$"lug{x}/{side}",metal);
            for(int i=0;i<7;i++)foreach(int k in new[]{-1,1})scene.SetMaterialColor("bracelet",$"link{side}/{i}/{k}",metal);
        }
        for(int i=0;i<30;i++)scene.SetMaterialColor("hardware","flute"+i,metal);
        for(int i=0;i<3;i++)scene.SetMaterialColor("hardware","crown"+i,metal);
        (float,float)? coat = lacquer ? (1f,.12f) : null;
        (float,float)? brush = brushed ? (.8f,0f) : null;
        foreach (string part in new[]{"face","chapter"})
            scene.SetMaterialClearcoat("case",part,coat);
        foreach (string part in new[]{"body","rim"}) scene.SetMaterialClearcoat(part,part,coat);
        // Brushed case and outer links, polished bezel and center: the contrast real watches live from.
        scene.SetMaterialAnisotropy("body","body",brush);
        scene.SetMaterialAnisotropy("rim","skirt",brush);
        foreach (int side in new[]{-1,1}) {
            foreach(float x in new[]{-.535f,.535f})
                scene.SetMaterialAnisotropy("hardware",$"lug{x}/{side}",brushed ? (.7f,PI/2) : null);
            for(int j=0;j<7;j++) foreach(int k in new[]{-2,2}) {
                scene.SetMaterialAnisotropy("bracelet",$"link{side}/{j}/{k}",brushed ? (.7f,PI/2) : null);
                scene.SetMaterialNormalShader("bracelet",$"link{side}/{j}/{k}",brushed ? scratches : null);
            }
        }
    }
}

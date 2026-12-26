using DrawnUi.Draw;
using WorldCanvas=DrawnUi.Views.Canvas;
namespace PartsStudio;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder=MauiApp.CreateBuilder().UseMauiApp<App>();
        builder.UseDrawnUi(new(){
#if ANDROID
            UseVulkan=true,
#endif
            DesktopWindow=new(){Width=840,Height=660}
        });
        return builder.Build();
    }
}
public class App:Microsoft.Maui.Controls.Application
{
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var canvas=new WorldCanvas { RenderingMode=RenderingModeType.Accelerated };
        var page=new ContentPage();
#if WINDOWS
        canvas.UpdateMode=UpdateModeType.Constant;
        page.Content=new Grid{Children={canvas}};
#endif
        var window=new Window(page);
#if WINDOWS
        var timer=Dispatcher.CreateTimer();
        timer.Interval=TimeSpan.FromMilliseconds(90);
        var check=new HostCheck(view=>{canvas.Content=view;},()=>{timer.Stop();CloseWindow(window);});
        timer.Tick+=(_,_)=>{try {check.Tick();canvas.Update();}catch(Exception ex){File.AppendAllText(Path.Combine(AppContext.BaseDirectory,"crash.txt"),ex.ToString());timer.Stop();CloseWindow(window);}};
        canvas.Loaded+=(_,_)=>timer.Start();
#else
        var info=new Label { Text="Tap camera to select a part",Padding=12,TextColor=Colors.White,BackgroundColor=Color.FromArgb("#0B1220") };
        var controls=new HorizontalStackLayout{Spacing=8,Padding=8,HorizontalOptions=LayoutOptions.Center};
        var grid=new Grid{RowDefinitions={new RowDefinition(GridLength.Star),new RowDefinition(GridLength.Auto),new RowDefinition(GridLength.Auto)}};
        page.Content=null;
        grid.Add(canvas);grid.Add(info,0,1);grid.Add(controls,0,2);page.Content=grid;
        Product current=null!;
        void Fit(){
            if(current!=null && canvas.Width>0 && canvas.Height>0)
                current.Resize((float)(canvas.Width/canvas.Height));
        }
        canvas.SizeChanged+=(_,_)=>Fit();
        void Show(Product p, string? notice=null){
            current=p;
            info.Text=notice ?? (p.Name+" · tap a part");
            p.Changed=()=>Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(12),()=>{
                if(p==current && (notice==null || p.Selected>=0))info.Text=p.Name+" · "+(p.Parts.FirstOrDefault(a=>a.Index==p.Selected)?.Material??"tap a part");
            });
            p.Error=msg=>Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(12),()=>{
                if(p!=current)return;
                Show(Samples.Open(false),msg+" · vase restored");
            });
            canvas.Content=p.View;
            Fit();
        }
        void Button(string text,Action click){
            var button=new Button{Text=text,TextColor=Colors.White,BackgroundColor=Color.FromArgb("#344962")};
            button.Clicked+=(_,_)=>click();controls.Add(button);
        }
        Button("Camera",()=>Show(Samples.Open(true)));
        Button("Vase",()=>Show(Samples.Open(false)));
        Button("Reject",()=>{
            using var file=typeof(App).Assembly.GetManifestResourceStream("rejected.glb")!;
            using var data=new MemoryStream();file.CopyTo(data);
            Show(new Product("Invalid",data.ToArray()));
        });
        var tap=new TapGestureRecognizer();
        tap.Tapped+=(_,e)=>{
            if(e.GetPosition(canvas) is {} pt && canvas.Width>0 && canvas.Height>0)
                current.Pick((float)(pt.X/canvas.Width),(float)(pt.Y/canvas.Height),(float)(canvas.Width/canvas.Height));
        };
        canvas.GestureRecognizers.Add(tap);
        Show(Samples.Open(true));
#endif
        return window;
    }
}
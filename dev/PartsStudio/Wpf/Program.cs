using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using Microsoft.Win32;
using DrawnUi;
using DrawnUi.Draw;
using DrawnUi.Views;
using DrawnUi.Wpf;
using DrawnUi.Add3d;

namespace PartsStudio;
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        var app = new Application();
        Super.UseDrawnUi().Build();
        bool check=args.Contains("--check");
        var window = new Window { Title="Parts Studio", Width=1040, Height=720, MinWidth=690,MinHeight=510,AllowDrop=true,ShowActivated=!check,ShowInTaskbar=!check };
        var main = new DockPanel {Background=Brushes.White};
        var panel = new StackPanel {Margin=new System.Windows.Thickness(20)};
        var sidebar=new ScrollViewer { Content=panel,Width=320,VerticalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto };
        DockPanel.SetDock(sidebar,Dock.Right);
        main.Children.Add(sidebar);
        var stage=new Border();
        main.Children.Add(stage);
        window.Content=main;
        TextBlock Label(string text,double size=14) {
            var t=new TextBlock{Text=text,FontSize=size,Foreground=Brushes.MidnightBlue,TextWrapping=TextWrapping.Wrap,Margin=new System.Windows.Thickness(0,6,0,8)};
            panel.Children.Add(t);return t;
        }
        Label("PARTS   /   STUDIO");
        var title=Label("",28);
        var meta=Label("");
        var tools=new StackPanel{Orientation=Orientation.Horizontal};
        panel.Children.Add(tools);
        void Button(string caption,Action act) {
            var button=new Button{Content=caption,Padding=new System.Windows.Thickness(9,6,9,6),Margin=new System.Windows.Thickness(0,0,6,0)};
            button.Click+=(_,_)=>act(); tools.Children.Add(button);
        }
        var notice=Label("Drop GLB here or choose Open.");
        var list=new ListBox{MaxHeight=215,FontSize=15};
        panel.Children.Add(list);
        var finish=new CheckBox {Margin=new System.Windows.Thickness(0,15,0,0),FontSize=15};
        panel.Children.Add(finish);
        var price=Label("",21);
        Slider Slider(string name,double min,double max) {
            Label(name);
            var slider=new Slider{Minimum=min,Maximum=max};
            AutomationProperties.SetName(slider,name);
            panel.Children.Add(slider); return slider;
        }
        var orbit=Slider("Orbit",-180,180);
        var zoom=Slider("Zoom",55,250);
        AutomationProperties.SetName(list,"Product parts");
        Product item=null!;
        Product? accepted=null;
        DrawnUiElement? host=null;
        bool syncing=false;
        void Sync() {
            syncing=true;
            title.Text=item.Name;
            meta.Text=item.Summary+"\n"+item.Size;
            list.ItemsSource=item.Parts.Select(p=>p.Material+"   ·   "+p.Name).ToArray();
            list.SelectedIndex=Array.FindIndex(item.Parts,p=>p.Index==item.Selected);
            finish.IsChecked=item.Warm;
            finish.Content=item.Catalog?"Warm finish   + $25":"Warm tint";
            price.Text=item.Catalog?item.Price:"";
            orbit.Value=item.Angle;zoom.Value=item.Zoom*100;
            syncing=false;
        }
        void Mount(Product next,string error="") {
            stage.Child=null;
            host?.Dispose();
            item=next;
            host=new DrawnUiElement{RenderingMode=RenderingModeType.Accelerated};
            notice.Text=error;
            Sync();
            next.Changed=()=>app.Dispatcher.InvokeAsync(()=>{
                if(item!=next)return;
                accepted=next; Sync();
                notice.Text=string.Join("\n",new[]{error}.Concat(next.Warnings)).Trim();
            });
            next.Error=reason=>app.Dispatcher.InvokeAsync(()=>{
                if(item!=next)return;
                if(accepted is {} prior && prior!=next) {
                    var restored=new Product(prior.Name,prior.Data,prior.Catalog);
                    restored.Turn(prior.Angle);restored.Magnify(prior.Zoom);restored.Finish(prior.Warm);restored.Select(prior.Selected);
                    Mount(restored,reason);
                }else notice.Text=reason;
            });
            host.SizeChanged+=(_,e)=>next.Resize((float)(e.NewSize.Width/e.NewSize.Height));
            host.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent,new System.Windows.Input.MouseButtonEventHandler((_,e)=>{
                var pt=e.GetPosition(host);
                next.Pick((float)(pt.X/host.ActualWidth),(float)(pt.Y/host.ActualHeight),(float)(host.ActualWidth/host.ActualHeight));
            }),true);
            host.Content=next.View;stage.Child=host;
        }
        void Open(string path) {
            try {
                if(new FileInfo(path).Length>Inspection.MaxFile)throw new InvalidDataException("Choose GLB up to 32 MiB.");
                Mount(new Product(Path.GetFileName(path),File.ReadAllBytes(path)));
            }catch(Exception ex){notice.Text=ex.Message;}
        }
        Button("Camera",()=>Mount(Samples.Open(true)));
        Button("Vase",()=>Mount(Samples.Open(false)));
        Button("Open GLB",()=>{var picker=new OpenFileDialog{Filter="Binary glTF|*.glb"};if(picker.ShowDialog()==true)Open(picker.FileName);});
        window.Drop+=(_,e)=>{if(e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length>0)Open(paths[0]);};
        list.SelectionChanged+=(_,_)=>{if(!syncing)item.Select(list.SelectedIndex<0?-1:item.Parts[list.SelectedIndex].Index);};
        finish.Click+=(_,_)=>{item.Finish(finish.IsChecked==true);price.Text=item.Catalog?item.Price:"";};
        orbit.ValueChanged+=(_,_)=>{if(!syncing)item.Turn((float)orbit.Value);};
        zoom.ValueChanged+=(_,_)=>{if(!syncing)item.Magnify((float)zoom.Value/100);};
        Mount(Samples.Open(true));
        if(check) {
            int frame=0,step=0;
            var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(60)};
            timer.Tick+=(_,_)=>{
                if(++frame>200){app.Shutdown(2);return;}
                host!.Canvas.Update();
                if(item!=accepted || item.View.World?.Stats.Triangles is not >0)return;
                if(step==0 && item.Parts.Length==9){item.Pick(.5f,.5f,(float)(host.ActualWidth/host.ActualHeight));step++;}
                else if(step==1 && item.Selected>=0){
                    item.Finish(true);Console.WriteLine(item.Price);
                    File.WriteAllText("studio-check.txt",$"camera {item.Selected} {item.Price} {item.View.World.Stats.Triangles}\n");
                    Mount(Samples.Open(false));step++;
                }
                else if(step==2 && item.Parts.Length>0) {
                    File.AppendAllText("studio-check.txt",$"vase {item.Summary} {item.View.World.Stats.Triangles}\n");
                    step++;item.Pick(.5f,.5f,(float)(host.ActualWidth/host.ActualHeight));
                }
                else if(step==3 && item.Selected>=0){
                    File.AppendAllText("studio-check.txt","vase picked\n");
                    if(args.Length>1) {Open(args[1]);step++;} else app.Shutdown(0);
                }
                else if(step==4 && notice.Text.Length>0) {
                    File.AppendAllText("studio-check.txt",notice.Text);
                    app.Shutdown(item.Name=="Brass vase" && item.Selected>=0?0:4);
                }
            };
            timer.Start();
        }
        return app.Run(window);
    }
}
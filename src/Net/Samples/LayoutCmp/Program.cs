using DrawnUi.Draw; using DrawnUi.Testing; using DrawnUi.Views;
var scale = float.Parse(args.Length > 0 ? args[0] : "1");
SkiaShape S(double w = -1, double h = -1, LayoutOptions? ho = null, LayoutOptions? vo = null)
{ var s = new SkiaShape { WidthRequest = w, HeightRequest = h, BackgroundColor = Colors.Red }; if (ho != null) s.HorizontalOptions = ho.Value; if (vo != null) s.VerticalOptions = vo.Value; return s; }
SkiaLabel T(string t, double fs = 16) => new SkiaLabel { Text = t, FontSize = fs, FontFamily = "T" };
SkiaControl Fx(SkiaControl c) { c.HorizontalOptions = LayoutOptions.Fill; return c; }
const string LONG = "This is a long text that will wrap across several lines in a narrow column of the layout";
var cases = new List<(string, Func<SkiaLayout>)>();
void C(string n, Func<SkiaLayout> f) => cases.Add((n, f));
C("30", () => new SkiaStack { HorizontalOptions = LayoutOptions.Start, Spacing = 0, Children = { T(LONG), S(-1,1,LayoutOptions.Fill) } });
C("31", () => new SkiaRow { HorizontalOptions = LayoutOptions.Fill, Spacing = 0, Children = { T("Left"), S(-1,10,LayoutOptions.Fill), T("Right") } });
C("32", () => new SkiaStack { HorizontalOptions = LayoutOptions.Start, Spacing = 0, Children = { S(300,10), new SkiaStack { HorizontalOptions = LayoutOptions.Fill, Spacing = 0, Children = { T(LONG) } } } });
C("33", () => new SkiaRow { HorizontalOptions = LayoutOptions.Fill, Spacing = 0, Children = { S(100,20), Fx(T(LONG)) } });
C("34", () => new SkiaRow { HorizontalOptions = LayoutOptions.Start, Spacing = 8, Children = { T("Short"), S(2,-1,null,LayoutOptions.Fill), T("Other") } });
C("35", () => new SkiaStack { WidthRequest = 200, Spacing = 0, Children = { T(LONG) } });
C("36", () => new SkiaStack { HorizontalOptions = LayoutOptions.Start, MaximumWidthRequest = 200, Spacing = 0, Children = { T(LONG), S(-1,1,LayoutOptions.Fill) } });
C("37", () => new SkiaRow { HorizontalOptions = LayoutOptions.Start, Spacing = 0, Children = { T("World"), T("Tab"), T("Hello") } });
C("38", () => new SkiaRow { HorizontalOptions = LayoutOptions.Start, Spacing = 0, Children = { T("Hello", 15) } });
C("39", () => new SkiaStack { HorizontalOptions = LayoutOptions.Start, Spacing = 0, Children = { T(LONG, 15) } });
C("40", () => new SkiaStack { HorizontalOptions = LayoutOptions.Start, MaximumWidthRequest = 250, Spacing = 0, Children = { T(LONG), S(-1,5,LayoutOptions.Fill) } });
{ using var h0 = new HeadlessCanvasHost(10,10,1f); SkiaFontManager.Instance.RegisterFont("T", @"C:\Dev\Cases\GitHub\DrawnUi-reactcmp\src\Net\Tests\DrawnUi.Net.Tests\Resources\Fonts\OpenSans-Regular.ttf"); SkiaFontManager.Instance.Initialize(); }
foreach (var (name, make) in cases)
{
    using var host = new HeadlessCanvasHost((int)(400*scale), (int)(600*scale), scale);
    var root = make();
    host.Canvas.Content = new SkiaLayer { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill, Children = { root } };
    host.AdvanceFrames(3);
    string R(SkiaControl c) { var r = c.DrawingRect; return $"{r.Left:0},{r.Top:0},{r.Width:0}x{r.Height:0}"; }
    Console.WriteLine($"{name} | root {R(root)} | " + string.Join(" ; ", root.Views.Select(v => R(v) + (v is SkiaLayout l ? "[" + string.Join(" ", l.Views.Select(R)) + "]" : ""))));
}

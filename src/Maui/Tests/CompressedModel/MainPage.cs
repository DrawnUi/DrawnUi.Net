using System.Text;
using System.Text.Json.Nodes;
using DrawnUi;
using DrawnUi.Add3d;
using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Views;

namespace CompressedModel;

/// <summary>A compressed strap whose only picture is KTX2: without the decoder the page shows the error instead.</summary>
public class MainPage : DrawnUiBasePage
{
    static byte[] File(string name)
    {
        using var s = FileSystem.OpenAppPackageFileAsync(name).GetAwaiter().GetResult();
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    public MainPage()
    {
        SkiaControl view;
        string text;
        try
        {
            var doc = JsonNode.Parse(File("packed.gltf"));
            var required = doc["extensionsRequired"].AsArray();
            if (!required.Any(x => (string)x == "KHR_texture_basisu"))
                required.Add("KHR_texture_basisu");
            var asked = new List<string>();
            var model = SkiaModel3D.FromGltf(Encoding.UTF8.GetBytes(doc.ToJsonString()), name =>
            {
                asked.Add(name);
                return File(name);
            });
            model.HorizontalOptions = LayoutOptions.Fill;
            model.VerticalOptions = LayoutOptions.Fill;
            view = model;
            text = $"Meshopt + KTX2, read {string.Join(", ", asked)}";
        }
        catch (Exception e)
        {
            view = new SkiaLayer();
            text = e.Message;
        }
        Console.WriteLine($"[ktx2] {text}");
        BackgroundColor = Colors.DimGray;
        Content = new Grid
        {
            Children =
            {
                new Canvas
                {
                    RenderingMode = RenderingModeType.Accelerated,
                    Gestures = GesturesMode.Enabled,
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill,
                    BackgroundColor = Colors.DimGray,
                    Content = new SkiaLayer
                    {
                        VerticalOptions = LayoutOptions.Fill,
                        Children =
                        {
                            view,
                            new SkiaLabel(text) { FontSize = 14, TextColor = Colors.White, Margin = new Thickness(20, 70, 20, 0) },
                        }
                    }
                }
            }
        };
    }
}

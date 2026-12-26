using DrawnUi.Add3d;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests.Add3d;

/// <summary>
/// ShadowQuality3D (port of DrawnUI for Rust drawnui-add3d layer.rs tests): the app's level, a layer's own level and
/// per-object blob shadows; the blob discs' strip.
/// </summary>
[Collection("Add3dSettings")]
public class ShadowQualityTests
{
    [Fact]
    public void Default_is_blob_on_phones_and_maps_elsewhere()
    {
        var phone = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();
        Assert.Equal(phone ? ShadowQuality3D.Blob : ShadowQuality3D.Maps, Add3dSettings.Shadows);
    }

    [Fact]
    public void Shadows_follow_the_app_level_a_layer_choice_and_blob_objects()
    {
        var was = Add3dSettings.Shadows;
        using var host = new HeadlessCanvasHost(600, 400, 1f, Colors.Black);
        SkiaScene3D app, own;
        host.Canvas.Content = new SkiaLayer
        {
            VerticalOptions = LayoutOptions.Fill,
            Children =
            {
                new SkiaScene3D { WidthRequest = 300, HeightRequest = 400, Shadows = true }.Model("dragon", Add3dAssets.Dragon).Assign(out app),
                new SkiaScene3D { WidthRequest = 300, HeightRequest = 400, TranslationX = 300, Shadows = true, ShadowQuality = ShadowQuality3D.Blob }
                    .Model("dragon", Add3dAssets.Dragon).Assign(out own),
            }
        };
        foreach (var layer in new[] { app, own })
        {
            layer.Add("a", "dragon", 80, 300, 60);
            layer.Add("b", "dragon", 200, 300, 60);
        }
        Assert.True(app.SetBlobShadow("b", true));
        Assert.False(app.SetBlobShadow("none", true));
        try
        {
            Add3dSettings.Shadows = ShadowQuality3D.Maps;
            Assert.Equal(ShadowQuality3D.Maps, app.Quality);
            Assert.Equal(new[] { false, true }, app.BlobbedObjects()); // only b, set so
            Assert.Equal(ShadowQuality3D.Blob, own.Quality); // its own level wins
            Assert.Equal(new[] { true, true }, own.BlobbedObjects());

            // A switch redraws both layers at once and changes the kind.
            host.RenderFrame(16.7);
            Assert.False(app.NeedUpdate, "drawn");
            Add3dSettings.Shadows = ShadowQuality3D.Blob;
            Assert.True(app.NeedUpdate, "redrawn on the switch");
            Assert.Equal(ShadowQuality3D.Blob, app.Quality);
            Assert.Equal(new[] { true, true }, app.BlobbedObjects());

            Add3dSettings.Shadows = ShadowQuality3D.Off;
            Assert.Equal(ShadowQuality3D.Off, app.Quality);
            Assert.Equal(new[] { false, false }, app.BlobbedObjects());
            Assert.Equal(ShadowQuality3D.Blob, own.Quality);

            // Without Shadows nothing at all, whatever the level.
            own.Shadows = false;
            Assert.Equal(ShadowQuality3D.Off, own.Quality);
            host.RenderFrame(16.7);
        }
        finally
        {
            Add3dSettings.Shadows = was;
        }
    }

    [Fact]
    public void Blob_discs_join_into_one_strip()
    {
        var b = new Blobs3D();
        b.Push(10, 20, 5, 0.5f);
        Assert.Equal(4, b.Corners);
        // corner 0: (x - r, y - r), corner 3: (x + r, y + r), darkness packed past the corner number
        Assert.Equal(new[] { 5f, 15f, 0.4995f }, b.Strip.Take(3));
        Assert.Equal(new[] { 15f, 25f, 3.4995f }, b.Strip.Skip(9).Take(3));
        b.Push(100, 0, 2, 2f); // darkness clamped to 1
        // two repeated corners join the discs, then four more
        Assert.Equal(10, b.Corners);
        Assert.Equal(b.Strip.Skip(9).Take(3), b.Strip.Skip(12).Take(3));
        Assert.Equal(new[] { 98f, -2f, 0.999f }, b.Strip.Skip(15).Take(3));
        Assert.Equal(new[] { 98f, -2f, 0.999f }, b.Strip.Skip(18).Take(3));
    }
}

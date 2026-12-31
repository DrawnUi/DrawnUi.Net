using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A shader effect keeps the picture it read, a GPU texture on a GPU canvas. The picture is released with the control on
/// the drawing thread, never left to the garbage collector, and the effect can be used again on another control.
/// </summary>
public class ShaderEffectReleaseTests
{
    private const string Invert = """
uniform float2 iResolution;
uniform float2 iImageResolution;
uniform float2 iOffset;
uniform shader iImage1;

half4 main(float2 fragCoord)
{
    half4 c = iImage1.eval(fragCoord - iOffset);
    return half4(1.0 - c.rgb, 1.0);
}
""";

    class ProbeEffect : SkiaShaderEffect
    {
        public SKShader? Texture;

        public SKImage? Taken;

        protected override SKImage CreateSnapshot(SkiaDrawingContext ctx, SKRect destination)
        {
            return Taken = base.CreateSnapshot(ctx, destination);
        }

        protected override SKRuntimeEffectChildren CreateTexturesUniforms(SkiaDrawingContext ctx, SKRect destination, SKShader primaryTexture)
        {
            Texture = primaryTexture;
            return base.CreateTexturesUniforms(ctx, destination, primaryTexture);
        }
    }

    static SkiaLayer RedLayer(IList<SkiaEffect>? effects = null)
    {
        var layer = new SkiaLayer
        {
            BackgroundColor = Colors.Red,
            UseCache = SkiaCacheType.Image,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
        };

        if (effects != null)
            layer.VisualEffects = effects;

        return layer;
    }

    static void AssertInverted(HeadlessCanvasHost host)
    {
        using var image = host.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        var pixel = bitmap.GetPixel(50, 50);
        Assert.True(pixel.Red < 60 && pixel.Green > 200 && pixel.Blue > 200, $"{pixel}");
    }

    static void WaitReleased(HeadlessCanvasHost host, SKShader texture)
    {
        for (var i = 0; i < 100 && texture.Handle != IntPtr.Zero; i++)
        {
            host.AdvanceFrames(3);
            Thread.Sleep(10);
        }

        Assert.Equal(IntPtr.Zero, texture.Handle);
    }

    [Theory]
    [InlineData("own collection")]
    [InlineData("list")]
    [InlineData("array")]
    public void DisposedControl_ReleasesThePictureOfItsEffect_AndTheEffectDrawsAgain(string kind)
    {
        using var host = new HeadlessCanvasHost(100, 100, 1f, Colors.Black);
        var effect = new ProbeEffect { ShaderCode = Invert };
        var first = kind switch
        {
            "list" => RedLayer(new List<SkiaEffect> { effect }),
            "array" => RedLayer(new SkiaEffect[] { effect }),
            _ => RedLayer(),
        };

        if (kind == "own collection")
            first.VisualEffects.Add(effect);

        host.Canvas.Content = first;
        host.AdvanceFrames(10);
        AssertInverted(host);
        var texture = effect.Texture!;
        Assert.NotEqual(IntPtr.Zero, texture.Handle);

        var second = RedLayer();
        host.Canvas.Content = second;
        first.Dispose();
        WaitReleased(host, texture);

        second.VisualEffects.Add(effect);
        host.AdvanceFrames(10);
        AssertInverted(host);
    }

    [Fact]
    public void DisposedControl_ReleasesTheFrozenPictureItsEffectTook()
    {
        using var host = new HeadlessCanvasHost(100, 100, 1f, Colors.Black);
        var effect = new ProbeEffect { ShaderCode = Invert, UseBackground = PostRendererEffectUseBackgroud.Once };
        var first = RedLayer();
        first.UseCache = SkiaCacheType.None;
        first.VisualEffects.Add(effect);
        host.Canvas.Content = first;
        host.AdvanceFrames(10);
        AssertInverted(host);
        var taken = effect.Taken!;
        Assert.NotEqual(IntPtr.Zero, taken.Handle);

        var second = RedLayer();
        second.UseCache = SkiaCacheType.None;
        host.Canvas.Content = second;
        first.Dispose();

        for (var i = 0; i < 100 && taken.Handle != IntPtr.Zero; i++)
        {
            host.AdvanceFrames(3);
            Thread.Sleep(10);
        }

        Assert.Equal(IntPtr.Zero, taken.Handle);

        second.VisualEffects.Add(effect);
        host.AdvanceFrames(10);
        AssertInverted(host);
    }

    [Fact]
    public void EffectMovedToAnotherControl_StaysThereWhenTheFirstIsDisposed()
    {
        using var host = new HeadlessCanvasHost(100, 100, 1f, Colors.Black);
        var effect = new ProbeEffect { ShaderCode = Invert };
        var first = RedLayer();
        first.VisualEffects.Add(effect);
        host.Canvas.Content = first;
        host.AdvanceFrames(10);

        var second = RedLayer();
        second.VisualEffects.Add(effect);
        host.Canvas.Content = second;
        first.Dispose();

        for (var i = 0; i < 50; i++)
        {
            host.AdvanceFrames(3);
            Thread.Sleep(10);
        }

        Assert.Same(second, effect.Parent);
        AssertInverted(host);
    }

    [Fact]
    public void RemovedEffect_ReleasesItsPicture()
    {
        using var host = new HeadlessCanvasHost(100, 100, 1f, Colors.Black);
        var effect = new ProbeEffect { ShaderCode = Invert };
        var layer = RedLayer();
        layer.VisualEffects.Add(effect);
        host.Canvas.Content = layer;
        host.AdvanceFrames(10);
        var texture = effect.Texture!;

        layer.VisualEffects.Clear();
        WaitReleased(host, texture);
    }
}

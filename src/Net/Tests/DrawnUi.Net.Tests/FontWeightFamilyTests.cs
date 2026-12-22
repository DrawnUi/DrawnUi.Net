using DrawnUi.Draw;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>A family added as a plain face plus a SemiBold face: plain text (a span with no weight, weight 400) gets the
/// plain face, weights near 600 the SemiBold one.</summary>
[Collection("FontRegistration")]
public class FontWeightFamilyTests
{
    [Fact]
    public void A_plain_face_is_the_regular_weight_of_its_family()
    {
        var fonts = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "Wpf", "Samples", "HelloWpf", "fonts"));
        new FontCollection()
            .AddFont(Path.Combine(fonts, "OpenSans-Regular.ttf"), "WeightTestText")
            .AddFont(Path.Combine(fonts, "OpenSans-Semibold.ttf"), "WeightTestText", FontWeight.SemiBold);
        SkiaFontManager.Instance.Initialize();

        var plain = SkiaFontManager.Instance.GetFont("WeightTestText", 0);
        var regular = SkiaFontManager.Instance.GetFont("WeightTestText", 400);
        var semibold = SkiaFontManager.Instance.GetFont("WeightTestText", 600);

        Assert.Equal(400, regular.FontWeight);
        Assert.Equal(400, plain.FontWeight);
        Assert.Equal(600, semibold.FontWeight);
    }
}

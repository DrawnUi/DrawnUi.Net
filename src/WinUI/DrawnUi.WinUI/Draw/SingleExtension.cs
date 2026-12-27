using Microsoft.UI.Xaml.Markup;

namespace DrawnUi.WinUI;

/// <summary>
/// Sets a <c>float</c> property from XAML: WinUI makes doubles from text, but no floats.
/// <code>
/// &lt;draw:SkiaGradient EndXRatio="{drawn:Single Value=1}" EndYRatio="{drawn:Single Value=0}" /&gt;
/// </code>
/// </summary>
[MarkupExtensionReturnType(ReturnType = typeof(float))]
public sealed class SingleExtension : MarkupExtension
{
    /// <summary>The number.</summary>
    public double Value { get; set; }

    /// <inheritdoc/>
    protected override object ProvideValue() => (float)Value;
}

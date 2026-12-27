using DrawnUi.Draw;

namespace DrawnUi.WinUI;

/// <summary>
/// Item template for WinUI XAML: names the class of the cell, which may have a .xaml file of its own.
/// <code>
/// &lt;draw:SkiaStack.ItemTemplate&gt;
///     &lt;drawn:CellTemplate Cell="local:PersonCell" /&gt;
/// &lt;/draw:SkiaStack.ItemTemplate&gt;
/// </code>
/// </summary>
public partial class CellTemplate : DataTemplate
{
    /// <summary>Creates the template; set <see cref="Cell"/>.</summary>
    public CellTemplate()
    {
        CreateContent = () => Activator.CreateInstance(Cell ?? throw new InvalidOperationException("CellTemplate.Cell is not set"))!;
    }

    /// <summary>Class of the cell, a drawn control with a parameterless constructor.</summary>
    public Type? Cell { get; set; }
}

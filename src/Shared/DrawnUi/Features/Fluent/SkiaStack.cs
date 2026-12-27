namespace DrawnUi.Draw;

/// <summary>
/// Arranges controls from top to bottom, like a MAUI VerticalStackLayout. Fills the available width by default.
/// </summary>
public partial class SkiaStack : SkiaLayout
{
    public SkiaStack()
    {
        Type = LayoutType.Column;
        HorizontalOptions = LayoutOptions.Fill;
    }
}

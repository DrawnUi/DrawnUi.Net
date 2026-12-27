namespace DrawnUi.Draw
{
    /// <summary>
    /// Places controls side by side at their measured widths, like a MAUI HorizontalStackLayout.
    /// Does not fill the available width by default, and does not share it between children set to Fill: use SkiaGrid with star columns for that.
    /// </summary>
    public class SkiaRow : SkiaLayout
    {
        public SkiaRow()
        {
            Type = LayoutType.Row;
        }
    }
}


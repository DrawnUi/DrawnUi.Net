namespace DrawnUi.Draw
{
    /// <summary>
    /// Lines up controls in rows and columns, like a MAUI Grid. Fills the available width by default.
    /// </summary>
    public class SkiaGrid : SkiaLayout
    {
        public SkiaGrid()
        {
            Type = LayoutType.Grid;
            HorizontalOptions = LayoutOptions.Fill;
        }
    }
}

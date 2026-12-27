namespace DrawnUi.Draw
{
    /// <summary>
    /// Overlays controls in the same area, like a MAUI Grid with one cell. Fills the available width by default.
    /// </summary>
    public class SkiaLayer : SkiaLayout
    {
        public SkiaLayer()
        {
            HorizontalOptions = LayoutOptions.Fill;
        }
    }
}

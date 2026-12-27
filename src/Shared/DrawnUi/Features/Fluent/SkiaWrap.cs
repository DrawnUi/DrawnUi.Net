namespace DrawnUi.Draw
{
    /// <summary>
    /// Places controls side by side and starts a new line when the next one no longer fits. Fills the available width by default.
    /// Set Split for a fixed number of columns.
    /// </summary>
    public class SkiaWrap : SkiaLayout
    {
        public SkiaWrap()
        {
            Type = LayoutType.Wrap;
            HorizontalOptions = LayoutOptions.Fill;
        }
    }
}

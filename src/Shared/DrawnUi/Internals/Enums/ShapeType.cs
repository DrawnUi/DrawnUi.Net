namespace DrawnUi.Draw
{
    public enum ShapeType
    {
        /// <summary>
        /// Default type for SkiaShape
        /// </summary>
        Rectangle,

        Circle,

        Ellipse,

        Arc,

        /// <summary>
        /// Reserved: draws nothing.
        /// </summary>
        Squricle,

        /// <summary>
        /// The SVG path of PathData
        /// </summary>
        Path,

        /// <summary>
        /// Uses multiple Points
        /// </summary>
        /// 
        Polygon,

        /// <summary>
        /// Uses multiple Points
        /// </summary>
        Line,

        /// <summary>
        /// Reserved: draws nothing.
        /// </summary>
        Custom
    }
}

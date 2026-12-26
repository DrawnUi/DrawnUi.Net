using System.ComponentModel;
using Thickness = DrawnUi.Views.Thickness;

namespace DrawnUi.Draw;

/// <summary>
/// WPF values handed to drawn controls: a Color, Brush, Thickness, CornerRadius or DataTemplate resource of the app
/// becomes DrawnUI's own type of the same name.
/// </summary>
internal static class WpfValues
{
    /// <summary>WPF has its own type for what this DrawnUI property holds.</summary>
    public static bool HasTwin(Type type) => type == typeof(DrawnUi.Color)
                                             || type == typeof(Brush)
                                             || type == typeof(Thickness)
                                             || type == typeof(CornerRadius)
                                             || type == typeof(DataTemplate);

    /// <summary>The property can take the value.</summary>
    public static bool CanConvert(object value, Type type)
    {
        if (value == null)
            return !type.IsValueType;

        if (type.IsInstanceOfType(value) || value is string)
            return true;

        if (type == typeof(DrawnUi.Color) || type == typeof(Brush))
            return value is System.Windows.Media.Color or System.Windows.Media.SolidColorBrush;

        if (type == typeof(Thickness))
            return value is System.Windows.Thickness;

        if (type == typeof(CornerRadius))
            return value is System.Windows.CornerRadius;

        return value is System.Windows.DataTemplate;
    }

    /// <summary>The value as the engine takes it.</summary>
    public static object Convert(object value, Type type)
    {
        if (value == null || type.IsInstanceOfType(value))
            return value;

        switch (value)
        {
            case System.Windows.Media.Color color when type == typeof(Brush):
                return new SolidColorBrush(ToDrawn(color, 1));

            case System.Windows.Media.Color color:
                return ToDrawn(color, 1);

            case System.Windows.Media.SolidColorBrush brush when type == typeof(Brush):
                return new SolidColorBrush(ToDrawn(brush.Color, brush.Opacity));

            case System.Windows.Media.SolidColorBrush brush:
                return ToDrawn(brush.Color, brush.Opacity);

            case System.Windows.Thickness side:
                return new Thickness(side.Left, side.Top, side.Right, side.Bottom);

            case System.Windows.CornerRadius corner:
                return new CornerRadius(corner.TopLeft, corner.TopRight, corner.BottomLeft, corner.BottomRight);

            case System.Windows.DataTemplate template:
                return WpfDataTemplate.For(template);

            case string text:
                return TypeDescriptor.GetConverter(type).ConvertFromInvariantString(text);
        }

        return value;
    }

    static DrawnUi.Color ToDrawn(System.Windows.Media.Color color, double opacity)
        => DrawnUi.Color.FromRgba(color.R, color.G, color.B, (byte)Math.Round(color.A * opacity));
}

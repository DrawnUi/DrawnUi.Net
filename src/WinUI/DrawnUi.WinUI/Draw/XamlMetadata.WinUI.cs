using Windows.Foundation.Metadata;
using XamlContent = Microsoft.UI.Xaml.Markup.ContentPropertyAttribute;

// What the WinUI XAML compiler reads from DrawnUI's types: how to make a value from an attribute's text, and which
// property takes the nested elements. The attributes sit on partial declarations of this head, the other heads compile
// the same shared files without them.

namespace DrawnUi
{
    [CreateFromString(MethodName = "DrawnUi.WinUI.XamlValues.ToColor")]
    public partial class Color;
}

namespace DrawnUi.Views
{
    [CreateFromString(MethodName = "DrawnUi.WinUI.XamlValues.ToThickness")]
    public partial struct Thickness;

    [CreateFromString(MethodName = "DrawnUi.WinUI.XamlValues.ToLayoutOptions")]
    public partial struct LayoutOptions;
}

namespace DrawnUi.Draw
{
    [CreateFromString(MethodName = "DrawnUi.WinUI.XamlValues.ToCornerRadius")]
    public readonly partial struct CornerRadius;

    [XamlContent(Name = "Children")]
    public partial class SkiaControl;

    [XamlContent(Name = "Content")]
    public partial class SkiaScroll;
}

namespace DrawnUi.Draw
{
    [CreateFromString(MethodName = "DrawnUi.WinUI.XamlValues.ToColumns")]
    public partial class ColumnDefinitionCollection;

    [CreateFromString(MethodName = "DrawnUi.WinUI.XamlValues.ToRows")]
    public partial class RowDefinitionCollection;
}

namespace DrawnUi.Draw
{
    [CreateFromString(MethodName = "DrawnUi.WinUI.XamlValues.ToImageSource")]
    public abstract partial class ImageSource;
}

namespace DrawnUi.WinUI
{
    [XamlContent(Name = "Content")]
    public partial class DrawnUiElement;

    /// <summary>Makes DrawnUI values from the text of a WinUI XAML attribute. Called by code the XAML compiler writes.</summary>
    public static class XamlValues
    {
        /// <summary>A color from "#RRGGBB" or "#AARRGGBB", or a named one ("Tomato").</summary>
        public static Color ToColor(string text) => (Color)From(typeof(Color), text) ?? Color.Parse(text);

        /// <summary>A thickness from "8", "8,4" or "8,4,8,4".</summary>
        public static Thickness ToThickness(string text)
        {
            var n = Numbers(text);

            return n.Length switch
            {
                1 => new Thickness(n[0]),
                2 => new Thickness(n[0], n[1]),
                4 => new Thickness(n[0], n[1], n[2], n[3]),
                _ => throw new FormatException($"'{text}' is no thickness")
            };
        }

        /// <summary>A corner radius from "8" or "8,8,0,0".</summary>
        public static CornerRadius ToCornerRadius(string text)
        {
            var n = Numbers(text);

            return n.Length switch
            {
                1 => new CornerRadius(n[0]),
                4 => new CornerRadius(n[0], n[1], n[2], n[3]),
                _ => throw new FormatException($"'{text}' is no corner radius")
            };
        }

        /// <summary>Start, Center, End or Fill.</summary>
        public static LayoutOptions ToLayoutOptions(string text) => text.Trim() switch
        {
            "Start" => LayoutOptions.Start,
            "Center" => LayoutOptions.Center,
            "End" => LayoutOptions.End,
            "Fill" => LayoutOptions.Fill,
            _ => throw new FormatException($"'{text}' is no layout option")
        };

        /// <summary>Grid columns from "*,2*,Auto,40".</summary>
        public static ColumnDefinitionCollection ToColumns(string text)
        {
            var result = new ColumnDefinitionCollection();
            foreach (var length in Lengths(text))
                result.Add(new ColumnDefinition { Width = length });

            return result;
        }

        /// <summary>Grid rows from "*,2*,Auto,40".</summary>
        public static RowDefinitionCollection ToRows(string text)
        {
            var result = new RowDefinitionCollection();
            foreach (var length in Lengths(text))
                result.Add(new RowDefinition { Height = length });

            return result;
        }

        /// <summary>A picture from a path beside the app or a web address.</summary>
        public static ImageSource ToImageSource(string text) => text;

        private static IEnumerable<GridLength> Lengths(string text)
        {
            foreach (var part in text.Split(',', StringSplitOptions.TrimEntries))
            {
                if (part.Equals("Auto", StringComparison.OrdinalIgnoreCase))
                    yield return GridLength.Auto;
                else if (part.EndsWith('*'))
                    yield return new GridLength(part.Length == 1 ? 1 : Numbers(part[..^1])[0], GridUnitType.Star);
                else
                    yield return new GridLength(Numbers(part)[0]);
            }
        }

        private static double[] Numbers(string text) =>
            text.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();

        private static object? From(Type type, string text) =>
            typeof(Colors).GetField(text)?.GetValue(null) ?? typeof(Colors).GetProperty(text)?.GetValue(null);
    }
}

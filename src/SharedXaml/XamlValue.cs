using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using DrawnUi.Draw;
using DrawnUi.Views;

namespace DrawnUi.Xaml;

/// <summary>Conversions between a resource or a view model's value and the type of a property.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class XamlValue
{
    public static bool TryConvert(object value, Type type, out object result)
    {
        result = value;
        var target = Nullable.GetUnderlyingType(type) ?? type;

        if (value == null)
            return !type.IsValueType || target != type;

        if (target.IsInstanceOfType(value))
            return true;

        if (target == typeof(string))
        {
            result = Convert.ToString(value, CultureInfo.CurrentCulture);
            return true;
        }

        var text = value as string;

        if (target.IsEnum)
            return text != null ? Enum.TryParse(target, text, true, out result) : TryEnum(value, target, out result);

        if (target == typeof(Color))
            return TryColor(text, ref result);

        if (target == typeof(Brush) && value is Color color)
        {
            result = new SolidColorBrush(color);
            return true;
        }

        if (target == typeof(ImageSource) && text != null)
        {
            result = (ImageSource)text;
            return true;
        }

        if (value is IConvertible)
        {
            if (target == typeof(Thickness) && text == null)
            {
                result = new Thickness(Convert.ToDouble(value, CultureInfo.InvariantCulture));
                return true;
            }

            if (target == typeof(CornerRadius) && text == null)
            {
                result = new CornerRadius(Convert.ToDouble(value, CultureInfo.InvariantCulture));
                return true;
            }

            if (typeof(IConvertible).IsAssignableFrom(target))
            {
                try
                {
                    result = Convert.ChangeType(value, target, CultureInfo.CurrentCulture);
                    return true;
                }
                catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException)
                {
                    result = value;
                }
            }
        }

        return false;
    }

    // the web Color.Parse reads hex only
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicProperties, typeof(Colors))]
    static bool TryColor(string text, ref object result)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        var color = text[0] == '#'
            ? Color.Parse(text)
            : typeof(Colors).GetProperty(text, BindingFlags.Public | BindingFlags.Static | BindingFlags.IgnoreCase)?.GetValue(null);

        result = color ?? result;
        return color != null;
    }

    static bool TryEnum(object value, Type type, out object result)
    {
        result = value;
        if (value is not IConvertible || value is Enum)
            return false;

        result = Enum.ToObject(type, value);
        return true;
    }

    /// <summary>True when a bound value equals the one written in XAML.</summary>
    internal static bool Matches(object bound, object value)
        => Equals(bound, value) || (bound != null && TryConvert(value, bound.GetType(), out var converted) && Equals(bound, converted));

    /// <summary>The property a setter with this value names: a stand-in for a value that changes later.</summary>
    public static BindableProperty SetterProperty(BindableProperty property, object value)
        => value is BindingBase ? LiveSetter.StandIn(property) : property;

    /// <summary>The value of a style, trigger or visual state setter.</summary>
    public static object ForSetter(object value, BindableProperty property)
    {
        if (value is BindingBase)
            return value;

        return TryConvert(value, property.ReturnType, out var converted) ? converted : value;
    }

    /// <summary>
    /// Writes a property on behalf of a binding: an active trigger keeps its value on screen and the new one waits.
    /// </summary>
    internal static void Set(BindableObject target, BindableProperty property, object value)
    {
        if (!Overrides.Hold(target, property, value))
            Write(target, property, value);
    }

    internal static void Write(BindableObject target, BindableProperty property, object value)
    {
        target.SetValue(property, value);
        PlainProperties.Sync(target, property, value);
    }
}

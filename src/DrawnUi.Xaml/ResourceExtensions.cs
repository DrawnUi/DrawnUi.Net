using DrawnUi.Draw;

namespace DrawnUi.Xaml;

/// <summary>The resource helpers of DrawnUI for MAUI.</summary>
public static class ResourceExtensions
{
    public static T Get<T>(this ResourceDictionary resources, string name) =>
        resources.TryGetValue(name, out var value) && value is T typed ? typed : default;

    public static T GetSetterValue<T>(this Style style, BindableProperty property)
    {
        var value = style.Setters.FirstOrDefault(setter => LiveSetter.Real(setter.Property) == property)?.Value;
        if (value is AppThemeBinding or DynamicResource && !((BindingBase)value).TryRead(null, out value))
            return default;

        return value is T || (value != null && XamlValue.TryConvert(value, typeof(T), out value)) ? (T)value : default;
    }
}

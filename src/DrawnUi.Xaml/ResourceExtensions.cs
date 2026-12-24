using DrawnUi.Draw;

namespace DrawnUi.Xaml;

/// <summary>The resource helpers of DrawnUI for MAUI.</summary>
public static class ResourceExtensions
{
    public static T Get<T>(this ResourceDictionary resources, string name) =>
        resources.TryGetValue(name, out var value) && value is T typed ? typed : default;

    public static T GetSetterValue<T>(this Style style, BindableProperty property) =>
        style.Setters.FirstOrDefault(setter => setter.Property == property)?.Value is T typed ? typed : default;
}

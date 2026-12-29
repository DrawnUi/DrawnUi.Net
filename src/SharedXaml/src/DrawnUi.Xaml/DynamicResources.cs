using DrawnUi.Draw;

namespace DrawnUi.Xaml;

/// <summary>
/// {DynamicResource}: the property follows the resource. A new value under the same key, in the resources of a control
/// around it, in the app's resources or in a dictionary merged into them, reaches every control that uses it. An unknown key leaves the property alone.
/// </summary>
public sealed class DynamicResource(string key) : BindingBase
{
    static readonly Watchers Used = new();

    public string Key { get; } = key;

    internal override bool FollowsContext => false;

    internal override void Watch(BindingExpression expression) => Used.Add(expression);

    /// <param name="key">The key that changed, null when a whole dictionary came or went.</param>
    internal static void Changed(string key) => Used.Notify(expression => key == null || ((DynamicResource)expression.Binding).Key == key);

    internal override bool TryRead(object source, out object value)
    {
        value = null;
        if (source is List<BindableObject> path)
            foreach (var item in path)
                if (PlainProperties.OwnResources(item) is { } own && own.TryGetFollowed(Key, out value))
                    return true;

        return Application.Current?.Resources is { } resources && resources.TryGetFollowed(Key, out value);
    }

    internal override void Write(object source, object value)
    {
    }

    internal override IEnumerable<(object Part, string Property)> Parts(object source) => [];
}

[ContentProperty(nameof(Key))]
[AcceptEmptyServiceProvider]
public sealed class DynamicResourceExtension : IMarkupExtension<DynamicResource>
{
    public string Key { get; set; }

    public DynamicResource ProvideValue(IServiceProvider serviceProvider) => new(Key);

    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);
}

public static class DynamicResourceExtensions
{
    /// <summary>Makes the property follow the resource with this key.</summary>
    public static void SetDynamicResource(this BindableObject target, BindableProperty property, string key)
        => target.SetBinding(property, new DynamicResource(key));

    /// <summary>Stops following the resource; the value stays.</summary>
    public static void RemoveDynamicResource(this BindableObject target, BindableProperty property) => target.RemoveBinding(property);
}

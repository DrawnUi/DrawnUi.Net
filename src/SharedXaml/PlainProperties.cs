using DrawnUi.Draw;

namespace DrawnUi.Xaml;

/// <summary>
/// Bindable stand-ins for properties that DrawnUI has as plain CLR ones on the web, so XAML can bind them and
/// put them in setters. The generator falls back to these when a control has no bindable property of that name.
/// </summary>
public static class PlainProperties
{
    sealed record Plain(Func<BindableObject, object> Get, Action<BindableObject, object> Set);

    static readonly Dictionary<BindableProperty, Plain> Known = new();

    public static readonly BindableProperty InputTransparentProperty = Create("InputTransparent", false,
        view => view.InputTransparent, (view, value) => view.InputTransparent = value);

    // The web engine has no disabled state: a disabled control takes no input. Its plain IsEnabled is false
    // until somebody sets it, so the value lives here.
    public static readonly BindableProperty IsEnabledProperty = Create("IsEnabled", true,
        view => GetIsEnabled(view), (view, value) => view.InputTransparent = !value);

    public static readonly BindableProperty IsVisibleProperty = Create("IsVisible", true,
        view => view.IsVisible, (view, value) => view.IsVisible = value);

    public static readonly BindableProperty TriggersProperty = BindableProperty.Create("Triggers", typeof(IList<TriggerBase>), typeof(BindableObject),
        null, defaultValueCreator: owner => new TriggerCollection(owner));

    /// <summary>Resources of one control, for it and everything in it.</summary>
    public static readonly BindableProperty ResourcesProperty = BindableProperty.Create("Resources", typeof(ResourceDictionary), typeof(BindableObject),
        null, defaultValueCreator: owner => Own(owner, new ResourceDictionary()), propertyChanged: (owner, _, value) =>
        {
            Own(owner, (ResourceDictionary)value);
            DynamicResource.Changed(null);
        });

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BindableObject, ResourceDictionary> WithResources = new();

    /// <summary>True once any control has resources of its own: until then nobody looks for them.</summary>
    internal static bool ControlsHaveResources { get; private set; }

    static ResourceDictionary Own(BindableObject owner, ResourceDictionary resources)
    {
        WithResources.Remove(owner);
        if (resources != null)
        {
            if (resources.HoldsWaitingStyle)
                throw new NotSupportedException($"The resources of {owner.GetType().Name} merge a file with a Style without x:Key. Give it a key, write it in the resources themselves or merge the file in the app's resources.");

            WithResources.Add(owner, resources);
            if (!ControlsHaveResources)
            {
                ControlsHaveResources = true;
                DynamicResource.Changed(null);
            }
        }

        return resources;
    }

    /// <summary>The control's own resources, null for none. Reading the property would make them.</summary>
    internal static ResourceDictionary OwnResources(BindableObject owner) => WithResources.TryGetValue(owner, out var resources) ? resources : null;

    public static ResourceDictionary GetResources(BindableObject view) => (ResourceDictionary)view.GetValue(ResourcesProperty);

    public static bool GetInputTransparent(BindableObject view) => ((View)view).InputTransparent;

    public static bool GetIsEnabled(BindableObject view) => (bool)view.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(BindableObject view, bool value) => view.SetValue(IsEnabledProperty, value);

    public static bool GetIsVisible(BindableObject view) => ((View)view).IsVisible;

    public static IList<TriggerBase> GetTriggers(BindableObject view) => (IList<TriggerBase>)view.GetValue(TriggersProperty);

    static BindableProperty Create(string name, bool defaultValue, Func<View, bool> get, Action<View, bool> set)
    {
        var plain = new Plain(view => get((View)view), (view, value) => set((View)view, (bool)value));
        var property = BindableProperty.Create(name, typeof(bool), typeof(View), defaultValue,
            propertyChanged: (view, _, value) => plain.Set(view, value));

        Known[property] = plain;
        return property;
    }

    /// <summary>The value on screen: C# code may have written the CLR property.</summary>
    internal static object Read(BindableObject target, BindableProperty property)
        => Known.TryGetValue(property, out var plain) ? plain.Get(target) : target.GetValue(property);

    internal static void Sync(BindableObject target, BindableProperty property, object value)
    {
        if (Known.TryGetValue(property, out var plain) && !Equals(plain.Get(target), value))
            plain.Set(target, value);
    }
}

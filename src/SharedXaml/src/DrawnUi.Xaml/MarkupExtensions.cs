using System.Reflection;
using DrawnUi.Draw;

namespace DrawnUi.Xaml;

[ContentProperty(nameof(Key))]
[RequireService([typeof(IXmlLineInfoProvider), typeof(IProvideParentValues)])]
public sealed class StaticResourceExtension : IMarkupExtension
{
    public string Key { get; set; }

    public object ProvideValue(IServiceProvider serviceProvider)
    {
        var target = (IProvideParentValues)serviceProvider.GetService(typeof(IProvideValueTarget));

        if (!TryFind(target.ParentObjects, out var value))
        {
            var line = (serviceProvider.GetService(typeof(IXmlLineInfoProvider)) as IXmlLineInfoProvider)?.XmlLineInfo;
            throw new XamlParseException($"StaticResource '{Key}' not found", line);
        }

        var type = (target.TargetProperty as BindableProperty)?.ReturnType ?? (target.TargetProperty as PropertyInfo)?.PropertyType;
        return type != null && XamlValue.TryConvert(value, type, out var converted) ? converted : value;
    }

    bool TryFind(IEnumerable<object> parents, out object value)
    {
        foreach (var parent in parents)
            if ((parent as ResourceDictionary ?? (parent is BindableObject owner ? PlainProperties.OwnResources(owner) : null)) is { } dictionary && dictionary.TryGetValue(Key, out value))
                return true;

        value = null;
        return Application.Current != null && Application.Current.Resources.TryGetValue(Key, out value);
    }
}

[ContentProperty(nameof(Path))]
[AcceptEmptyServiceProvider]
public sealed class BindingExtension : IMarkupExtension<BindingBase>
{
    public string Path { get; set; } = Binding.SelfPath;

    public BindingMode Mode { get; set; } = BindingMode.Default;

    public IValueConverter Converter { get; set; }

    public object ConverterParameter { get; set; }

    public string StringFormat { get; set; }

    public object Source { get; set; }

    public string UpdateSourceEventName { get; set; }

    public object TargetNullValue { get; set; }

    public object FallbackValue { get; set; }

    public BindingBase ProvideValue(IServiceProvider serviceProvider) => new Binding(Path, Mode, Converter, ConverterParameter, StringFormat, Source)
    {
        UpdateSourceEventName = UpdateSourceEventName,
        FallbackValue = FallbackValue,
        TargetNullValue = TargetNullValue
    };

    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);
}

/// <summary>The generator writes the object itself; this is only the name it reads.</summary>
[ContentProperty(nameof(Name))]
public sealed class ReferenceExtension : IMarkupExtension
{
    public string Name { get; set; }

    public object ProvideValue(IServiceProvider serviceProvider) => throw new XamlParseException($"x:Reference '{Name}' not found");
}

[ContentProperty(nameof(Member))]
public sealed class StaticExtension : IMarkupExtension
{
    public string Member { get; set; }

    public object ProvideValue(IServiceProvider serviceProvider) => throw new XamlParseException($"x:Static '{Member}' not found");
}

[ContentProperty(nameof(TypeName))]
public sealed class TypeExtension : IMarkupExtension<Type>
{
    public string TypeName { get; set; }

    public Type ProvideValue(IServiceProvider serviceProvider) => throw new XamlParseException($"x:Type '{TypeName}' not found");

    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);
}

[AcceptEmptyServiceProvider]
public sealed class NullExtension : IMarkupExtension
{
    public object ProvideValue(IServiceProvider serviceProvider) => null;
}

[ContentProperty(nameof(Mode))]
[AcceptEmptyServiceProvider]
public sealed class RelativeSourceExtension : IMarkupExtension<RelativeBindingSource>
{
    public RelativeBindingSourceMode Mode { get; set; }

    public int AncestorLevel { get; set; } = 1;

    public Type AncestorType { get; set; }

    public RelativeBindingSource ProvideValue(IServiceProvider serviceProvider) => new(Mode, AncestorType, AncestorLevel);

    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);
}

/// <summary>The generator turns it into an <see cref="AppThemeBinding"/> with converted values.</summary>
[ContentProperty(nameof(Default))]
[AcceptEmptyServiceProvider]
public sealed class AppThemeBindingExtension : IMarkupExtension<BindingBase>
{
    public object Default { get; set; }

    public object Light { get; set; }

    public object Dark { get; set; }

    public BindingBase ProvideValue(IServiceProvider serviceProvider) => new AppThemeBinding
    {
        Light = Light,
        Dark = Dark,
        Default = Default
    };

    object IMarkupExtension.ProvideValue(IServiceProvider serviceProvider) => ProvideValue(serviceProvider);
}

/// <summary>Folded away at build time: a browser takes Default.</summary>
[ContentProperty(nameof(Default))]
[AcceptEmptyServiceProvider]
public sealed class OnPlatformExtension : IMarkupExtension
{
    public object Default { get; set; }

    public object Android { get; set; }

    public object iOS { get; set; }

    public object MacCatalyst { get; set; }

    public object WinUI { get; set; }

    /// <summary>MAUI has no such value: a file shared with a MAUI app uses On Platform="WPF".</summary>
    public object WPF { get; set; }

    public object ProvideValue(IServiceProvider serviceProvider) => Default;
}

using System.Xml;
using DrawnUi.Draw;

namespace DrawnUi.Xaml;

public interface IValueConverter
{
    object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture);

    object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture);
}

public interface IMarkupExtension
{
    object ProvideValue(IServiceProvider serviceProvider);
}

public interface IMarkupExtension<out T> : IMarkupExtension
{
    new T ProvideValue(IServiceProvider serviceProvider);
}

public interface IValueProvider
{
    object ProvideValue(IServiceProvider serviceProvider);
}

public interface IProvideValueTarget
{
    object TargetObject { get; }

    object TargetProperty { get; }
}

public interface IProvideParentValues : IProvideValueTarget
{
    IEnumerable<object> ParentObjects { get; }
}

public interface IReferenceProvider
{
    object FindByName(string name);
}

public interface IRootObjectProvider
{
    object RootObject { get; }
}

public interface IXmlLineInfoProvider
{
    IXmlLineInfo XmlLineInfo { get; }
}

public sealed class XmlLineInfo(int lineNumber, int linePosition) : IXmlLineInfo
{
    public int LineNumber { get; } = lineNumber;

    public int LinePosition { get; } = linePosition;

    public bool HasLineInfo() => true;
}

public sealed class XmlLineInfoProvider(IXmlLineInfo lineInfo) : IXmlLineInfoProvider
{
    public IXmlLineInfo XmlLineInfo { get; } = lineInfo;
}

public class XamlParseException(string message, IXmlLineInfo lineInfo = null)
    : Exception(lineInfo == null ? message : $"Position {lineInfo.LineNumber}:{lineInfo.LinePosition}. {message}");

public sealed class XamlServiceProvider(object root) : IServiceProvider
{
    readonly Dictionary<Type, object> _services = new();

    public object Root { get; } = root;

    public object GetService(Type serviceType) => _services.GetValueOrDefault(serviceType);

    public void Add(Type type, object service) => _services[type] = service;
}

public interface INameScope
{
    object FindByName(string name);
}

/// <summary>The object a markup extension writes to, then its parents up to the root.</summary>
public sealed class SimpleValueTargetProvider(object[] objectAndParents, object targetProperty, INameScope[] scopes, object rootObject)
    : IProvideParentValues, IReferenceProvider, IRootObjectProvider
{
    public object TargetObject => objectAndParents[0];

    public object TargetProperty => targetProperty;

    public IEnumerable<object> ParentObjects => objectAndParents;

    public object RootObject => rootObject;

    // the generator resolves x:Reference itself
    public object FindByName(string name) => scopes?.Select(scope => scope.FindByName(name)).FirstOrDefault(found => found != null);
}

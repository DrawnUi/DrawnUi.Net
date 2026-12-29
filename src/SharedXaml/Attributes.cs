using System.ComponentModel;
using DrawnUi.Xaml;

// the xmlns every DrawnUI XAML file already uses
[assembly: XmlnsDefinition("http://schemas.appomobi.com/drawnUi/2023/draw", "DrawnUi.Draw")]
[assembly: XmlnsDefinition("http://schemas.appomobi.com/drawnUi/2023/draw", "DrawnUi.Controls")]
[assembly: XmlnsDefinition("http://schemas.appomobi.com/drawnUi/2023/draw", "DrawnUi.Views")]
[assembly: XmlnsDefinition("http://schemas.appomobi.com/drawnUi/2023/drawn", "DrawnUi.Draw")]
[assembly: XmlnsDefinition("http://schemas.appomobi.com/drawnUi/2023/drawn", "DrawnUi.Controls")]
[assembly: XmlnsDefinition("http://schemas.microsoft.com/winfx/2009/xaml", "DrawnUi.Xaml")]
[assembly: XmlnsDefinition("http://schemas.microsoft.com/winfx/2009/xaml", "System")]
[assembly: XmlnsDefinition("http://schemas.microsoft.com/winfx/2006/xaml", "DrawnUi.Xaml")]
[assembly: XmlnsDefinition("http://schemas.microsoft.com/winfx/2006/xaml", "System")]

namespace DrawnUi.Xaml;

[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class XmlnsDefinitionAttribute(string xmlNamespace, string target) : Attribute
{
    public string XmlNamespace { get; } = xmlNamespace;

    public string Target { get; } = target;

    public string AssemblyName { get; set; }
}

[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class XmlnsPrefixAttribute(string xmlNamespace, string prefix) : Attribute
{
    public string XmlNamespace { get; } = xmlNamespace;

    public string Prefix { get; } = prefix;
}

/// <summary>Written by the generator: which class a XAML file became.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class XamlResourceIdAttribute(string resourceId, string path, Type type) : Attribute
{
    public string ResourceId { get; } = resourceId;

    public string Path { get; } = path;

    public Type Type { get; } = type;
}

[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Class)]
public sealed class XamlFilePathAttribute(string filePath) : Attribute
{
    public string FilePath { get; } = filePath;
}

[Flags]
public enum XamlCompilationOptions
{
    Skip = 1,
    Compile = 2
}

[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Module | AttributeTargets.Class)]
public sealed class XamlCompilationAttribute(XamlCompilationOptions options) : Attribute
{
    public XamlCompilationOptions Options { get; } = options;
}

/// <summary>The services a markup extension reads, so the generator creates no others.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class RequireServiceAttribute(Type[] serviceTypes) : Attribute
{
    public Type[] ServiceTypes { get; } = serviceTypes;
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class AcceptEmptyServiceProviderAttribute : Attribute;

/// <summary>Maps a constructor parameter to a XAML attribute.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class ParameterAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class RuntimeNamePropertyAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

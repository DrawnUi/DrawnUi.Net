using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.CodeAnalysis;
using Microsoft.Maui.Controls.Xaml;

namespace Microsoft.Maui.Controls.SourceGen;

/// <summary>
/// Stops the build, with file and line, on the first look at a XAML file that names a native MAUI class:
/// as an element, as a TargetType or x:Type, or as the owner of an attached property.
/// </summary>
class DrawnValidator : IXamlNodeVisitor
{
	static readonly DiagnosticDescriptor NativeClass = new(
		"DUX001",
		"Native MAUI class in drawn XAML",
		"'{0}' is a native MAUI class, it can not be drawn. Use a DrawnUI control instead.",
		"DrawnUi.Xaml",
		DiagnosticSeverity.Error,
		true);

	static readonly DiagnosticDescriptor UnknownType = new(
		"DUX002",
		"Unknown type in drawn XAML",
		"'{0}' was not found in this project or its references (xmlns '{1}')",
		"DrawnUi.Xaml",
		DiagnosticSeverity.Error,
		true);

	static readonly DiagnosticDescriptor KeylessStyle = new(
		"DUX003",
		"Style without a key in the resources of a control",
		"A '{0}' without x:Key belongs in the resources of the app: there it reaches every control of its type. Give it an x:Key here.",
		"DrawnUi.Xaml",
		DiagnosticSeverity.Error,
		true);

	static readonly DiagnosticDescriptor NotDrawn = new(
		"DUX004",
		"Not supported in drawn XAML",
		"'{0}' is not supported in drawn XAML",
		"DrawnUi.Xaml",
		DiagnosticSeverity.Error,
		true);

	static readonly Regex TemplatedParent = new(@"\bRelativeSource\s+(?:Mode\s*=\s*)?TemplatedParent\b", RegexOptions.Compiled);

	static readonly Regex TypeMarkup = new(@"^\{\s*x:Type\s+(?:TypeName\s*=\s*)?([^\s,}]+)\s*\}$", RegexOptions.Compiled);

	readonly ProjectItem _item;
	readonly Compilation _compilation;
	readonly SourceProductionContext _output;
	readonly AssemblyAttributes _xmlns;
	readonly IDictionary<XmlType, INamedTypeSymbol> _types;
	bool _valid = true;

	DrawnValidator(ProjectItem item, Compilation compilation, SourceProductionContext output, AssemblyAttributes xmlns, IDictionary<XmlType, INamedTypeSymbol> types)
		=> (_item, _compilation, _output, _xmlns, _types) = (item, compilation, output, xmlns, types);

	public static bool Validate(RootNode root, ProjectItem item, Compilation compilation, SourceProductionContext output, AssemblyAttributes xmlns, IDictionary<XmlType, INamedTypeSymbol> types)
	{
		var validator = new DrawnValidator(item, compilation, output, xmlns, types);
		root.Accept(validator, null);
		return validator._valid;
	}

	public TreeVisitingMode VisitingMode => TreeVisitingMode.TopDown;

	public bool StopOnDataTemplate => false;

	public bool VisitNodeOnDataTemplate => true;

	public bool StopOnResourceDictionary => false;

	public bool SkipChildren(INode node, INode parentNode) => false;

	public bool IsResourceDictionary(ElementNode node) => false;

	public void Visit(ListNode node, INode parentNode)
	{
	}

	public void Visit(RootNode node, INode parentNode) => Visit((ElementNode)node, parentNode);

	public void Visit(ElementNode node, INode parentNode)
	{
		// x:String, x:Double... are values
		if (node.NamespaceURI is not (XamlParser.X2006Uri or XamlParser.X2009Uri))
			Check(node.XmlType, node, false);

		if (node.XmlType.Name == "Setter" && node.Properties.TryGetValue(new XmlName("", "TargetName"), out var targetName))
			Report(NotDrawn, (IXmlLineInfo)targetName, "TargetName");

		foreach (var property in node.Properties)
		{
			var dot = property.Key.LocalName?.IndexOf('.') ?? -1;
			if (dot > 0 && !string.IsNullOrEmpty(property.Key.NamespaceURI))
				Check(new XmlType(property.Key.NamespaceURI, property.Key.LocalName!.Substring(0, dot), null), (IXmlLineInfo)property.Value, true);

			if (property.Key.LocalName == "Resources" && node.XmlType.Name != "Application")
				CheckResources(property.Value);

			if (property.Key.LocalName == "TargetType" && property.Value is ValueNode { Value: string typeName } value)
				CheckName(typeName, value);
		}
	}

	/// <summary>Reports the styles without a key among the resources of a drawn control.</summary>
	void CheckResources(INode resources)
	{
		if (resources is ListNode list)
		{
			foreach (var item in list.CollectionItems)
				CheckResources(item);
		}
		else if (resources is ElementNode { XmlType.Name: "Style" } style)
		{
			if (!style.Properties.ContainsKey(XmlName.xKey))
				Report(KeylessStyle, style, "Style");
		}
		else if (resources is ElementNode { XmlType.Name: "ResourceDictionary" } dictionary)
		{
			foreach (var item in dictionary.CollectionItems)
				CheckResources(item);

			if (dictionary.Properties.TryGetValue("MergedDictionaries", out var merged))
				CheckResources(merged);
		}
	}

	public void Visit(ValueNode node, INode parentNode)
	{
	}

	public void Visit(MarkupNode node, INode parentNode)
	{
		if (TemplatedParent.IsMatch(node.MarkupString))
			Report(NotDrawn, node, "TemplatedParent");

		var match = TypeMarkup.Match(node.MarkupString);
		if (match.Success)
			CheckName(match.Groups[1].Value, node);
	}

	void CheckName(string name, BaseNode node)
	{
		XmlType? type = null;
		try
		{
			type = TypeArgumentsParser.ParseSingle(name, node.NamespaceResolver, node);
		}
		catch (XamlParseException)
		{
			// an undeclared prefix: MAUI's own code reports it
		}

		if (type is not null && type.NamespaceUri is not (XamlParser.X2006Uri or XamlParser.X2009Uri))
			Check(type, node, false);
	}

	void Check(XmlType type, IXmlLineInfo line, bool attachedOwner)
	{
		// <OnPlatform> is folded away before any code is written
		if (type.NamespaceUri == XamlParser.MauiUri && type.Name is "OnPlatform" or "On")
			return;

		type.TryResolveTypeSymbol(null, _compilation, _xmlns, _types, out var symbol);

		if (DrawnTypes.IsNative(type, symbol, attachedOwner))
			Report(NativeClass, line, type.Name);
		else if (symbol is null)
			Report(UnknownType, line, type.Name, type.NamespaceUri);
	}

	void Report(DiagnosticDescriptor descriptor, IXmlLineInfo line, params object[] args)
	{
		_valid = false;
		var location = LocationHelpers.LocationCreate(_item.AdditionalText.Path, line.LineNumber, line.LinePosition, line.LineNumber, line.LinePosition + ((string)args[0]).Length - 1);
		_output.ReportDiagnostic(Diagnostic.Create(descriptor, location, args));
	}
}

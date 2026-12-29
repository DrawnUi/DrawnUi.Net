using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using Microsoft.CodeAnalysis;
using Microsoft.Maui.Controls.Xaml;

namespace Microsoft.Maui.Controls.SourceGen;

/// <summary>
/// A Style without a key in the resources of a control is for the controls of its type in and under that control, templates
/// included. The engine knows only styles for the whole app, so the file is rewritten before any code is made of it:
/// the style gets a key of its own, and every control it reaches names it, as if the author had written both.
/// </summary>
class ScopedStyles
{
	readonly Compilation _compilation;
	readonly AssemblyAttributes _xmlns;
	readonly IDictionary<XmlType, INamedTypeSymbol> _types;
	int _count;

	sealed class Scoped(string key, ITypeSymbol type, bool derived)
	{
		public string Key { get; } = key;

		public ITypeSymbol Type { get; } = type;

		public bool Derived { get; } = derived;
	}

	ScopedStyles(Compilation compilation, AssemblyAttributes xmlns, IDictionary<XmlType, INamedTypeSymbol> types)
		=> (_compilation, _xmlns, _types) = (compilation, xmlns, types);

	public static void Apply(RootNode root, Compilation compilation, AssemblyAttributes xmlns, IDictionary<XmlType, INamedTypeSymbol> types)
	{
		if (root.XmlType.Name is not ("Application" or "ResourceDictionary"))
			new ScopedStyles(compilation, xmlns, types).Walk(root, [], true);
	}

	// styles: the nearest last
	void Walk(INode? node, List<Scoped> styles, bool isRoot = false)
	{
		if (node is ListNode list)
		{
			foreach (var item in list.CollectionItems)
				Walk(item, styles);
			return;
		}

		if (node is not ElementNode element)
			return;

		var resources = element.Properties.FirstOrDefault(property => property.Key.LocalName?.Split('.').Last() == "Resources").Value;
		if (resources is not null)
		{
			var own = new List<Scoped>();
			Collect(resources, own);
			if (own.Count > 0)
				styles = [.. styles, .. own];
		}

		if (styles.Count > 0)
			Name(element, styles, isRoot);

		StyleFirst(element);

		foreach (var property in element.Properties.Values.ToArray())
			Walk(property, styles);

		foreach (var item in element.CollectionItems.ToArray())
			Walk(item, styles);
	}

	void Collect(INode resources, List<Scoped> found)
	{
		if (resources is ListNode list)
		{
			foreach (var item in list.CollectionItems)
				Collect(item, found);
		}
		else if (resources is ElementNode { XmlType.Name: "Style" } style)
		{
			if (style.Properties.ContainsKey(XmlName.xKey) || TargetOf(style) is not { } type)
				return;

			var key = $"__style{++_count}";
			style.Properties[XmlName.xKey] = new ValueNode(key, style.NamespaceResolver, style.LineNumber, style.LinePosition);
			var derived = style.Properties.TryGetValue("ApplyToDerivedTypes", out var flag) && flag is ValueNode { Value: string text } && bool.TryParse(text, out var on) && on;
			found.Add(new Scoped(key, type, derived));
		}
		else if (resources is ElementNode { XmlType.Name: "ResourceDictionary" } dictionary)
		{
			if (dictionary.Properties.TryGetValue("MergedDictionaries", out var merged))
				Collect(merged, found);

			foreach (var item in dictionary.CollectionItems)
				Collect(item, found);
		}
	}

	ITypeSymbol? TargetOf(ElementNode style)
	{
		if (!style.Properties.TryGetValue("TargetType", out var target))
			return null;

		var name = target switch
		{
			ValueNode { Value: string text } => text,
			MarkupNode markup => markup.MarkupString.Trim('{', '}', ' ').Split([' ', '='], StringSplitOptions.RemoveEmptyEntries).Last(),
			_ => null
		};

		return name is null ? null : Resolve(TypeArgumentsParser.ParseSingle(name, style.NamespaceResolver, style));
	}

	ITypeSymbol? Resolve(XmlType type)
	{
		type.TryResolveTypeSymbol(null, _compilation, _xmlns, _types, out var symbol);
		return symbol;
	}

	void Name(ElementNode element, List<Scoped> styles, bool isRoot)
	{
		// a control that names its style takes that one alone
		if (element.NamespaceURI is XamlParser.X2006Uri or XamlParser.X2009Uri || element.Properties.Keys.Any(key => key.LocalName?.Split('.').Last() == "Style"))
			return;

		if (Resolve(element.XmlType) is not { } type)
			return;

		// the root is a class of its own, derived from the one written in XAML
		var style = Enumerable.Reverse(styles).FirstOrDefault(one =>
			!isRoot && SymbolEqualityComparer.Default.Equals(one.Type, type) || one.Derived && Derives(type, one.Type));

		if (style is not null)
			element.Properties[new XmlName("", "Style")] = new MarkupNode($"{{StaticResource {style.Key}}}", new MauiXmlns(element.NamespaceResolver), element.LineNumber, element.LinePosition);
	}

	/// <summary>
	/// The style goes on before the control's own values. After them it would win over a value that equals the default:
	/// the engine sees no change in it and does not count it as set.
	/// </summary>
	static void StyleFirst(ElementNode element)
	{
		var style = element.Properties.FirstOrDefault(property => property.Key.LocalName?.Split('.').Last() == "Style");
		if (style.Value is null || element.XmlType.Name == "Setter")
			return;

		var others = element.Properties.Where(property => !ReferenceEquals(property.Value, style.Value)).ToList();
		element.Properties.Clear();
		element.Properties[style.Key] = style.Value;
		foreach (var property in others)
			element.Properties[property.Key] = property.Value;
	}

	static bool Derives(ITypeSymbol type, ITypeSymbol from)
	{
		for (ITypeSymbol? one = type; one is not null; one = one.BaseType)
			if (SymbolEqualityComparer.Default.Equals(one, from))
				return true;

		return false;
	}

	/// <summary>StaticResource without a prefix is found whatever the file calls MAUI's own xmlns.</summary>
	sealed class MauiXmlns(IXmlNamespaceResolver file) : IXmlNamespaceResolver
	{
		public IDictionary<string, string> GetNamespacesInScope(XmlNamespaceScope scope) => file.GetNamespacesInScope(scope);

		public string? LookupNamespace(string prefix) => prefix == "" ? XamlParser.MauiUri : file.LookupNamespace(prefix);

		public string? LookupPrefix(string name) => file.LookupPrefix(name);
	}
}

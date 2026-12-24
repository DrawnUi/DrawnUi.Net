using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.Maui.Controls.Xaml;

namespace Microsoft.Maui.Controls.SourceGen;

/// <summary>
/// What MAUI's default xmlns means on the web: markup extensions, resources, triggers and value types.
/// Every visual class of MAUI (Label, Grid as a container, ContentView, Border...) is left out on purpose:
/// it would be a native view, and everything here is drawn.
/// </summary>
static class DrawnTypes
{
	static readonly Dictionary<string, string> Values = new()
	{
		["BindingMode"] = "DrawnUi.Draw.BindingMode",
		["Color"] = "DrawnUi.Color",
		["ColumnDefinition"] = "DrawnUi.Draw.ColumnDefinition",
		["ColumnDefinitionCollection"] = "DrawnUi.Draw.ColumnDefinitionCollection",
		["CornerRadius"] = "DrawnUi.Draw.CornerRadius",
		["DataTemplate"] = "DrawnUi.Draw.DataTemplate",
		["GradientStop"] = "DrawnUi.Draw.GradientStop",
		["GridLength"] = "DrawnUi.Draw.GridLength",
		["LayoutOptions"] = "DrawnUi.Views.LayoutOptions",
		["RowDefinition"] = "DrawnUi.Draw.RowDefinition",
		["RowDefinitionCollection"] = "DrawnUi.Draw.RowDefinitionCollection",
		["Setter"] = "DrawnUi.Draw.Setter",
		["SolidColorBrush"] = "DrawnUi.Draw.SolidColorBrush",
		["Style"] = "DrawnUi.Draw.Style",
		["Thickness"] = "DrawnUi.Views.Thickness",
	};

	/// <summary>Owners of attached properties: Grid.Row on a drawn control is fine, a Grid element is not.</summary>
	static readonly Dictionary<string, string> AttachedOwners = new()
	{
		["Grid"] = "DrawnUi.Draw.Grid",
	};

	/// <summary>Types the web package has only as a stub: the ones of DrawnUi.Xaml.Draw stand in for them.</summary>
	public static bool TryReplace(XmlType xmlType, Compilation compilation, IDictionary<XmlType, INamedTypeSymbol> typeCache, out INamedTypeSymbol? symbol)
	{
		symbol = xmlType.NamespaceUri.StartsWith("http://schemas.appomobi.com/drawnUi/", StringComparison.Ordinal)
			? compilation.GetTypeByMetadataName($"DrawnUi.Xaml.Draw.{xmlType.Name.Split(':').Last()}")
			: null;

		if (symbol is null)
			return false;

		typeCache[xmlType] = symbol;
		return true;
	}

	public static bool TryResolve(XmlType xmlType, Compilation compilation, IDictionary<XmlType, INamedTypeSymbol> typeCache, out INamedTypeSymbol? symbol)
	{
		var name = xmlType.Name.Split(':').Last();
		symbol = compilation.GetTypeByMetadataName($"DrawnUi.Xaml.{name}Extension")
			?? compilation.GetTypeByMetadataName($"DrawnUi.Xaml.{name}")
			?? (Values.TryGetValue(name, out var value) || AttachedOwners.TryGetValue(name, out value) ? compilation.GetTypeByMetadataName(value) : null);

		if (symbol is null || symbol.DeclaredAccessibility != Accessibility.Public)
		{
			symbol = null;
			return false;
		}

		typeCache[xmlType] = symbol;
		return true;
	}

	/// <summary>True for a type that stands for a native view even when the web package has something with its name.</summary>
	public static bool IsNative(XmlType xmlType, INamedTypeSymbol? symbol, bool attachedOwner)
	{
		var name = xmlType.Name.Split(':').Last();

		if (name.StartsWith("SkiaMaui", StringComparison.Ordinal))
			return true; // wrappers that put a native view over the canvas

		if (xmlType.NamespaceUri == XamlParser.MauiUri)
			return symbol is null || (!attachedOwner && AttachedOwners.ContainsKey(name));

		if (symbol is null)
		{
			var ns = xmlType.NamespaceUri.GetClrNamespace();
			return ns is not null && (ns == "Microsoft.Maui" || ns.StartsWith("Microsoft.Maui.", StringComparison.Ordinal));
		}

		// Razor components and the page shims of the web package
		for (ITypeSymbol? type = symbol; type is not null; type = type.BaseType)
		{
			var full = type.ToDisplayString();
			if (full.StartsWith("DrawnUi.Blazor.Views.", StringComparison.Ordinal)
				|| full is "DrawnUi.Draw.ContentView" or "DrawnUi.Draw.ContentPage" or "Microsoft.AspNetCore.Components.ComponentBase")
				return full is not "Microsoft.AspNetCore.Components.ComponentBase" || !IsDrawn(symbol);
		}

		return false;
	}

	/// <summary>The [ContentProperty] these types have on MAUI and not in the web package.</summary>
	public static string? ContentProperty(ITypeSymbol symbol)
	{
		for (ITypeSymbol? type = symbol; type is not null; type = type.BaseType)
			switch (type.ToDisplayString())
			{
				case "DrawnUi.Draw.SkiaControl":
					return "Children";
				case "DrawnUi.Draw.Style":
					return "Setters";
				case "DrawnUi.Draw.Setter":
					return "Value";
				case "DrawnUi.Draw.GradientBrush":
					return "GradientStops";
			}

		return null;
	}

	static bool IsDrawn(ITypeSymbol symbol)
	{
		for (ITypeSymbol? type = symbol; type is not null; type = type.BaseType)
			if (type.ToDisplayString() == "DrawnUi.Draw.SkiaControl")
				return true;

		return false;
	}
}

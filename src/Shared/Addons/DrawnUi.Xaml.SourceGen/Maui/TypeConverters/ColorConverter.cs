using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.CodeAnalysis;
using Microsoft.Maui.Controls.Xaml;
using Microsoft.Maui.Graphics;

using static Microsoft.Maui.Controls.SourceGen.GeneratorHelpers;

namespace Microsoft.Maui.Controls.SourceGen.TypeConverters;

class ColorConverter : ISGTypeConverter
{
	public IEnumerable<string> SupportedTypes => new[] { "Color", "DrawnUi.Color" };

	public string Convert(string value, BaseNode node, ITypeSymbol toType, IndentedTextWriter writer, SourceGenContext context, ILocalValue? parentVar = null)
	{
		value = value.Trim();
		if (ColorUtils.TryParse(value, out float red, out float green, out float blue, out float alpha))
		{
			var colorType = context.Compilation.GetTypeByMetadataName("DrawnUi.Color")!;
			return $"new {colorType.ToFQDisplayString()}({FormatInvariant(red)}f, {FormatInvariant(green)}f, {FormatInvariant(blue)}f, {FormatInvariant(alpha)}f) /* {value} */";
		}

		if (GetNamedColor(value) is { } colorsField)
		{
			return $"{colorsField.ContainingType.ToFQDisplayString()}.{colorsField.Name}";
		}

		context.ReportConversionFailed((IXmlLineInfo)node, value, toType, Descriptors.ConversionFailed);
		return "default";

		IPropertySymbol? GetNamedColor(string name)
		{
			return context.Compilation.GetTypeByMetadataName("DrawnUi.Draw.Colors")
				?.GetMembers()
				.OfType<IPropertySymbol>()
				.Where(f => f.DeclaredAccessibility == Accessibility.Public && f.IsStatic && f.Type.ToFQDisplayString() == "global::DrawnUi.Color")
				.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
		}
	}
}
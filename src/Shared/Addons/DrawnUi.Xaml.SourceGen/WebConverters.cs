using System.CodeDom.Compiler;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.Maui.Controls.SourceGen.TypeConverters;
using Microsoft.Maui.Controls.Xaml;

namespace Microsoft.Maui.Controls.SourceGen;

/// <summary>
/// DrawnUI's own value types carry no [TypeConverter]: text in XAML is converted by the type of the property.
/// </summary>
static class WebConverters
{
	static readonly HashSet<string> Types =
	[
		"DrawnUi.Color",
		"DrawnUi.Rect",
		"DrawnUi.Views.LayoutOptions",
		"DrawnUi.Views.Point",
		"DrawnUi.Views.Thickness",
		"DrawnUi.Draw.BindableProperty",
		"DrawnUi.Draw.ColumnDefinitionCollection",
		"DrawnUi.Draw.CornerRadius",
		"DrawnUi.Draw.Easing",
		"DrawnUi.Draw.GridLength",
		"DrawnUi.Draw.ImageSource",
		"DrawnUi.Draw.RowDefinitionCollection",
		"System.Type",
	];

	static ISGTypeConverter? Find(ITypeSymbol type)
	{
		if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
			type = nullable.TypeArguments[0];

		var name = type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString();
		if (!Types.Contains(name))
			return null;

		return name == "System.Type" ? new TypeTypeConverter() : TypeConverterRegistry.GetConverter(name);
	}

	public static bool CanConvert(ITypeSymbol type) =>
		Find(type) is not null || type.ToDisplayString() is "DrawnUi.Draw.RowDefinition" or "DrawnUi.Draw.ColumnDefinition";

	public static bool TryConvert(string value, ValueNode node, ITypeSymbol type, IndentedTextWriter writer, SourceGenContext context, ILocalValue? parentVar, out string result)
	{
		result = string.Empty;

		if (type.ToDisplayString() == "DrawnUi.Draw.Brush" && value.Length > 0)
		{
			var color = context.Compilation.GetTypeByMetadataName("DrawnUi.Color")!;
			result = $"new global::DrawnUi.Draw.SolidColorBrush({new ColorConverter().Convert(value, node, color, writer, context, parentVar)})";
			return true;
		}

		// DefaultRowDefinition="68"
		if (type.ToDisplayString() is "DrawnUi.Draw.RowDefinition" or "DrawnUi.Draw.ColumnDefinition")
		{
			var length = context.Compilation.GetTypeByMetadataName("DrawnUi.Draw.GridLength")!;
			result = $"new global::{type.ToDisplayString()}({new GridLengthConverter().Convert(value, node, length, writer, context, parentVar)})";
			return true;
		}

		if (Find(type) is not { } converter)
			return false;

		result = converter.Convert(value, node, type, writer, context, parentVar);
		return true;
	}
}

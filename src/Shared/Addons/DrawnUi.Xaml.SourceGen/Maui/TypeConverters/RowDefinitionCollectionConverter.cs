using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Xml;
using Microsoft.CodeAnalysis;
using Microsoft.Maui.Controls.Xaml;

namespace Microsoft.Maui.Controls.SourceGen.TypeConverters;

class RowDefinitionCollectionConverter : ISGTypeConverter
{
	public IEnumerable<string> SupportedTypes => ["RowDefinitionCollection", "DrawnUi.Draw.RowDefinitionCollection"];

	public string Convert(string value, BaseNode node, ITypeSymbol toType, IndentedTextWriter writer, SourceGenContext context, ILocalValue? parentVar = null)
	{
		var xmlLineInfo = (IXmlLineInfo)node;
		var rowDefinitionType = context.Compilation.GetTypeByMetadataName("DrawnUi.Draw.RowDefinition")!;
		if (!string.IsNullOrEmpty(value))
		{
			var lengths = value.Split([',']);
			var gridLengthConverter = new GridLengthConverter();

			var rowDefinitions = new List<string>();
			foreach (var length in lengths)
			{
				var gridLength = gridLengthConverter.Convert(length, node, toType, writer, context);
				rowDefinitions.Add($"new {rowDefinitionType.ToFQDisplayString()}({gridLength})");
			}

			var rowDefinitionCollectionType = context.Compilation.GetTypeByMetadataName("DrawnUi.Draw.RowDefinitionCollection")!;
			return $"new {rowDefinitionCollectionType.ToFQDisplayString()}([{string.Join(", ", rowDefinitions)}])";
		}

		context.ReportConversionFailed(xmlLineInfo, value, Descriptors.RowDefinitionCollectionConversionFailed);
		return "default";
	}
}
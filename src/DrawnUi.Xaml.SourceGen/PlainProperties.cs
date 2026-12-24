using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Microsoft.Maui.Controls.SourceGen;

/// <summary>Finds the bindable stand-ins of DrawnUi.Xaml.PlainProperties.</summary>
static class PlainProperties
{
	const string Owner = "DrawnUi.Xaml.PlainProperties";

	public static IEnumerable<IFieldSymbol> Find(ITypeSymbol type, string fieldName, SourceGenContext context)
	{
		if (!type.InheritsFrom(context.Compilation.GetTypeByMetadataName("DrawnUi.Draw.BindableObject")!, context))
			return [];

		return context.Compilation.GetTypeByMetadataName(Owner)?.GetMembers(fieldName).OfType<IFieldSymbol>() ?? [];
	}

	public static bool IsPlain(IFieldSymbol? field) => field?.ContainingType.ToDisplayString() == Owner;
}

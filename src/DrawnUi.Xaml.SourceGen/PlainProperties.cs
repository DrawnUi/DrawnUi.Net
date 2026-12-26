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

		// the application has resources of its own
		if (fieldName == "ResourcesProperty" && !type.InheritsFrom(context.Compilation.GetTypeByMetadataName("DrawnUi.Draw.SkiaControl")!, context))
			return [];

		return context.Compilation.GetTypeByMetadataName(Owner)?.GetMembers(fieldName).OfType<IFieldSymbol>() ?? [];
	}

	/// <summary>True when a value written in XAML goes straight to the CLR property. The one of IsEnabled does nothing outside MAUI.</summary>
	public static bool TakesPlainValue(IFieldSymbol? field) => IsPlain(field) && field!.Name != "IsEnabledProperty";

	public static bool IsPlain(IFieldSymbol? field) => field?.ContainingType.ToDisplayString() == Owner;
}

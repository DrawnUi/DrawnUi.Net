using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Microsoft.Maui.Controls.SourceGen;

/// <summary>
/// MAUI keys its converter and markup tables by type symbol. Types the web package does not have resolve to null:
/// their entries are left out.
/// </summary>
class SkipNullDictionary<TValue>(SymbolEqualityComparer comparer) : Dictionary<ITypeSymbol, TValue>(comparer)
{
	public new TValue this[ITypeSymbol key]
	{
		get => base[key];
		set
		{
			if (key is not null)
				base[key] = value;
		}
	}

	public new void Add(ITypeSymbol key, TValue value)
	{
		if (key is not null)
			base[key] = value;
	}
}

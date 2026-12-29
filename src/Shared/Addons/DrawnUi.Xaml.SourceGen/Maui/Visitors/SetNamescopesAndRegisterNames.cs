using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Controls.SourceGen;
using Microsoft.Maui.Controls.Xaml;

namespace Microsoft.Maui.Controls.SourceGen;

class SetNamescopesAndRegisterNamesVisitor(SourceGenContext context) : IXamlNodeVisitor
{
	SourceGenContext Context => context;
	IndentedTextWriter Writer => Context.Writer;

	public TreeVisitingMode VisitingMode => TreeVisitingMode.TopDown;
	public bool StopOnDataTemplate => true;
	public bool StopOnResourceDictionary => false;
	public bool VisitNodeOnDataTemplate => false;
	public bool SkipChildren(INode node, INode parentNode) => false;
	public bool IsResourceDictionary(ElementNode node) => node.IsResourceDictionary(Context);

	public void Visit(ValueNode node, INode parentNode)
	{
		var namescope = Context.Scopes[node] = Context.Scopes[parentNode];
		if (!IsXNameProperty(node, parentNode))
			return;
		var name = (string)node.Value;
		if (namescope.namesInScope.ContainsKey(name))
		{
			var location = LocationHelpers.LocationCreate(Context.ProjectItem.RelativePath!, (System.Xml.IXmlLineInfo)node, "x:Name");
			Context.ReportDiagnostic(Microsoft.CodeAnalysis.Diagnostic.Create(Descriptors.NamescopeDuplicate, location, name));
			return;
		}
		namescope.namesInScope.Add(name, Context.Variables[(ElementNode)parentNode]);
		using (PrePost.NewConditional(Writer, "!_MAUIXAML_SG_NAMESCOPE_DISABLE"))
		{
			Writer.WriteLine($"{namescope.namescope.ValueAccessor}.RegisterName(\"{name}\", {Context.Variables[(ElementNode)parentNode].ValueAccessor});");
		}
		SetStyleId((string)node.Value, Context.Variables[(ElementNode)parentNode]);
	}

	public void Visit(MarkupNode node, INode parentNode)
		=> Context.Scopes[node] = Context.Scopes[parentNode];

	public void Visit(ElementNode node, INode parentNode)
	{
		ILocalValue namescope;
		IDictionary<string, ILocalValue> namesInNamescope;
		var setNameScope = false;

		if (parentNode == null || IsDataTemplate(node, parentNode) || IsStyle(node, parentNode) || IsVisualStateGroupList(node))
		{
			namescope = CreateNamescope(Writer, Context);
			namesInNamescope = new Dictionary<string, ILocalValue>();
			setNameScope = true;
		}
		else
		{
			namescope = Context.Scopes[parentNode].namescope;
			namesInNamescope = Context.Scopes[parentNode].namesInScope;
		}

		if (node.IsOnPlatformDefaultValue)
		{
			Context.Scopes[node] = (namescope, namesInNamescope);
			return;
		}

		if (setNameScope && Context.Variables[node].Type.InheritsFrom(Context.Compilation.GetTypeByMetadataName("DrawnUi.Draw.BindableObject")!, Context))
			using (PrePost.NewConditional(Writer, "!_MAUIXAML_SG_NAMESCOPE_DISABLE"))
			{
				Writer.WriteLine($"global::DrawnUi.Xaml.NameScope.SetNameScope({Context.Variables[node].ValueAccessor}, {namescope.ValueAccessor});");
			}
		//workaround when VSM tries to apply state before parenting (https://github.com/dotnet/maui/issues/16208)
		else if (Context.Variables.TryGetValue(node, out var variable) && variable.Type.InheritsFrom(Context.Compilation.GetTypeByMetadataName("DrawnUi.Draw.Element")!, Context))
			using (PrePost.NewConditional(Writer, "!_MAUIXAML_SG_NAMESCOPE_DISABLE"))
			{
				Writer.WriteLine($"{Context.Variables[node].ValueAccessor}.transientNamescope = {namescope.ValueAccessor};");
			}

		Context.Scopes[node] = (namescope, namesInNamescope);
	}

	public void Visit(RootNode node, INode parentNode)
	{
		var namescope = GetOrCreateNameScope(node);
		if (Context.RootType.InheritsFrom(Context.Compilation.GetTypeByMetadataName("DrawnUi.Draw.BindableObject")!, Context))
			using (PrePost.NewConditional(Writer, "!_MAUIXAML_SG_NAMESCOPE_DISABLE"))
			{
				Writer.WriteLine($"global::DrawnUi.Xaml.NameScope.SetNameScope({Context.Variables[node].ValueAccessor}, {namescope.ValueAccessor});");
			}
		Context.Scopes[node] = new(namescope, new Dictionary<string, ILocalValue>());
	}

	public void Visit(ListNode node, INode parentNode)
		=> Context.Scopes[node] = Context.Scopes[parentNode];

	public static bool IsDataTemplate(INode node, INode parentNode)
		=> parentNode is ElementNode parentElement && parentElement.Properties.TryGetValue(XmlName._CreateContent, out INode createContent) && createContent == node;

	public static bool IsStyle(INode node, INode parentNode)
		=> parentNode is ElementNode pnode && pnode.XmlType.Name == "Style";

	public static bool IsVisualStateGroupList(ElementNode node)
		=> node != null && node.XmlType.Name == "VisualStateGroup" && node.Parent is IListNode;

	static bool IsXNameProperty(ValueNode node, INode parentNode)
		=> parentNode is ElementNode parentElement && parentElement.Properties.TryGetValue(XmlName.xName, out INode xNameNode) && xNameNode == node;

	ILocalValue GetOrCreateNameScope(ElementNode node)
	{
		var namescope = NamingHelpers.CreateUniqueVariableName(Context, Context.Compilation.GetTypeByMetadataName("DrawnUi.Xaml.INameScope")!);
		using (PrePost.NewConditional(Writer, "!_MAUIXAML_SG_NAMESCOPE_DISABLE"))
		{
			Writer.Write($"global::DrawnUi.Xaml.INameScope {namescope} = ");
			if (Context.Variables[node].Type.InheritsFrom(Context.Compilation.GetTypeByMetadataName("DrawnUi.Draw.BindableObject")!, Context))
				Writer.Write($"global::DrawnUi.Xaml.NameScope.GetNameScope({Context.Variables[node].ValueAccessor}) ?? ");
			Writer.WriteLine($"new global::DrawnUi.Xaml.NameScope();");
		}
		return new LocalVariable(Context.Compilation.GetTypeByMetadataName("DrawnUi.Xaml.NameScope")!, namescope);
	}

	public static ILocalValue CreateNamescope(IndentedTextWriter writer, SourceGenContext context, string? accessor = null)
	{
		var namescope = NamingHelpers.CreateUniqueVariableName(context, context.Compilation.GetTypeByMetadataName("DrawnUi.Xaml.INameScope")!);
		using (PrePost.NewConditional(writer, "!_MAUIXAML_SG_NAMESCOPE_DISABLE"))
		{
			writer.WriteLine($"{(accessor != null ? accessor + " " : "")}global::DrawnUi.Xaml.INameScope {namescope} = new global::DrawnUi.Xaml.NameScope();");
		}
		return new LocalVariable(context.Compilation.GetTypeByMetadataName("DrawnUi.Xaml.NameScope")!, namescope);
	}

	void SetStyleId(string str, ILocalValue element)
	{
		if (!element.Type.InheritsFrom(Context.Compilation.GetTypeByMetadataName("DrawnUi.Draw.Element")!, Context))
			return;

		_ = element;
	}
}

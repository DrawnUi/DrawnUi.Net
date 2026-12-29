using System.Collections;
using System.Windows;
using System.Windows.Data;

namespace DrawnUi.Draw;

/// <summary>
/// Puts drawn controls written in XAML into the WPF element tree of their window, so bindings by ElementName and
/// RelativeSource, DynamicResource and styles in the resources of a window or panel work as on native elements.
/// Controls made in C# stay outside of it, unless they hold a XAML one: building and moving them costs nothing more.
/// </summary>
public partial class BindableObject
{
    private bool _inWpfTree;

    // Changed on the UI thread only, unlike the engine's own list of views.
    private List<BindableObject> _wpfChildren;

    /// <inheritdoc/>
    protected override IEnumerator LogicalChildren
        => (_wpfChildren == null ? [] : _wpfChildren.ToArray()).GetEnumerator();

    private bool _bindAtOnce;

    /// <summary>
    /// WPF connects the bindings of a new element a moment later, but a cell is measured right after it gets its
    /// item: its bindings are connected with the first item. Later items reach them at once by themselves.
    /// </summary>
    private void ConnectBindings()
    {
        if (!_bindAtOnce || DataContext == null)
            return;

        _bindAtOnce = false;
        List<BindingExpressionBase> waiting = null;
        var values = GetLocalValueEnumerator();
        while (values.MoveNext())
        {
            if (values.Current.Value is BindingExpressionBase { Status: BindingStatus.Unattached, } binding)
                (waiting ??= new()).Add(binding);
        }

        if (waiting == null)
            return;

        foreach (var binding in waiting)
            BindingOperations.SetBinding(this, binding.TargetProperty, binding.ParentBindingBase);
    }

    /// <summary>XAML starts writing this element.</summary>
    public override void BeginInit()
    {
        base.BeginInit();
        _inWpfTree = true;
        _bindAtOnce = WpfDataTemplate.MakingCell;
        WpfPropertyMirror.ShowCollections(this);
    }

    /// <summary>XAML finished writing this element.</summary>
    public override void EndInit()
    {
        // spans, shadows, effects written inside the element
        foreach (var parts in WpfPropertyMirror.PartsOf(this))
        {
            foreach (var item in parts)
                (item as BindableObject)?.JoinWpfTree(this);
        }

        base.EndInit();
    }

    /// <summary>The control got another parent: its place in the WPF tree follows.</summary>
    private void FollowParent()
    {
        if (!_inWpfTree || this is not SkiaControl control)
            return;

        if (!CheckAccess())
        {
            Dispatcher.BeginInvoke(FollowParent);
            return;
        }

        var parent = control.Parent as BindableObject;
        var current = ((FrameworkContentElement)this).Parent as BindableObject;
        if (ReferenceEquals(parent, current))
            return;

        if (current != null)
            LeaveWpfTree(current);

        if (parent != null)
            JoinWpfTree(parent);
    }

    /// <summary>Makes this element a logical child of the parent. An element that already has a parent keeps it.</summary>
    internal void JoinWpfTree(BindableObject parent)
    {
        if (((FrameworkContentElement)this).Parent != null)
            return;

        try
        {
            parent.AddLogicalChild(this);
        }
        catch (InvalidOperationException)
        {
            // WPF is walking the parent's children at this moment and takes no new ones
            Dispatcher.BeginInvoke(FollowParent);
            return;
        }

        (parent._wpfChildren ??= new()).Add(this);
        if (!parent._inWpfTree)
        {
            parent._inWpfTree = true;
            parent.FollowParent();
        }
    }

    /// <summary>Takes this element out of the parent's logical children.</summary>
    internal void LeaveWpfTree(BindableObject parent)
    {
        if (parent._wpfChildren?.Remove(this) == true)
            parent.RemoveLogicalChild(this);
    }
}

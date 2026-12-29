using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using DrawnUi.Controls;
using DrawnUi.Draw;

namespace DrawnUi.Xaml;

public abstract class BindingBase
{
    public BindingMode Mode { get; set; } = BindingMode.Default;

    public string StringFormat { get; set; }

    public object TargetNullValue { get; set; }

    public object FallbackValue { get; set; }

    public IValueConverter Converter { get; set; }

    public object ConverterParameter { get; set; }

    public object Source { get; set; }

    /// <summary>Reads the value; false when the source is missing or a part of the path is null.</summary>
    internal abstract bool TryRead(object source, out object value);

    internal abstract void Write(object source, object value);

    /// <summary>The objects along the path with the property that is read from each.</summary>
    internal abstract IEnumerable<(object Part, string Property)> Parts(object source);

    /// <summary>True when the value comes from the BindingContext of the target.</summary>
    internal virtual bool FollowsContext => Source == null;

    /// <summary>Called once per target for values the whole app shares.</summary>
    internal virtual void Watch(BindingExpression expression)
    {
    }
}

/// <summary>What {Binding} with x:DataType becomes: typed getter and setter, no reflection.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class TypedBinding<TSource, TProperty>(
    Func<TSource, (TProperty value, bool success)> getter,
    Action<TSource, TProperty> setter,
    Tuple<Func<TSource, object>, string>[] handlers) : BindingBase
{
    internal override bool TryRead(object source, out object value)
    {
        value = null;
        if (source is not TSource typed)
            return false;

        try
        {
            var (read, success) = getter(typed);
            value = read;
            return success;
        }
        catch (NullReferenceException)
        {
            return false; // a part of the path is null
        }
    }

    internal override void Write(object source, object value)
    {
        if (setter != null && source is TSource typed && XamlValue.TryConvert(value, typeof(TProperty), out var converted))
            setter(typed, (TProperty)converted);
    }

    internal override IEnumerable<(object Part, string Property)> Parts(object source)
    {
        if (source is not TSource typed)
            yield break;

        foreach (var (part, property) in handlers)
        {
            object found = null;
            try
            {
                found = part(typed);
            }
            catch (NullReferenceException)
            {
                // that part of the path is not there yet
            }

            // a missing part keeps its place: the change of the one before it brings it back
            yield return (found, property);
        }
    }
}

/// <summary>A binding by path: used with an explicit Source and where no x:DataType is given.</summary>
public sealed class Binding : BindingBase
{
    public const string SelfPath = ".";

    readonly string[] _path;

    public Binding(string path = SelfPath, BindingMode mode = BindingMode.Default, IValueConverter converter = null,
        object converterParameter = null, string stringFormat = null, object source = null)
    {
        Path = path;
        Mode = mode;
        Converter = converter;
        ConverterParameter = converterParameter;
        StringFormat = stringFormat;
        Source = source;

        // "Items[0].Name" reads Items, [0], Name
        _path = (path ?? SelfPath).Replace("[", ".[").Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public string Path { get; }

    public string UpdateSourceEventName { get; set; }

    internal override bool TryRead(object source, out object value)
    {
        value = source;
        foreach (var name in _path)
            if (!TryGet(value, name, out value))
                return false;

        return source != null;
    }

    internal override void Write(object source, object value)
    {
        if (_path.Length == 0)
            return;

        foreach (var name in _path[..^1])
            if (!TryGet(source, name, out source))
                return;

        var property = Find(source, _path[^1]);
        if (property?.CanWrite == true && XamlValue.TryConvert(value, property.PropertyType, out var converted))
            property.SetValue(source, converted);
    }

    internal override IEnumerable<(object Part, string Property)> Parts(object source)
    {
        foreach (var name in _path)
        {
            yield return (source, name[0] == '[' ? "Item[]" : name);
            TryGet(source, name, out source);
        }
    }

    static PropertyInfo Find(object source, string name)
    {
        // the most derived one: a control may hide a base property
        for (var type = source?.GetType(); type != null; type = type.BaseType)
            if (type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) is { } property)
                return property;

        return null;
    }

    static bool TryGet(object source, string name, out object value)
    {
        value = null;
        if (source == null)
            return false;

        if (name[0] == '[')
        {
            var key = name.Trim('[', ']');
            value = source switch
            {
                IDictionary map => map[key],
                IList list when int.TryParse(key, out var index) && index < list.Count => list[index],
                _ => null
            };
            return value != null;
        }

        var property = Find(source, name);
        if (property == null)
        {
            Super.Log($"[Binding] '{name}' not found on {source.GetType().Name}");
            return false;
        }

        value = property.DeclaringType == typeof(View) && name == nameof(View.IsEnabled)
            ? PlainProperties.GetIsEnabled((BindableObject)source)
            : property.GetValue(source);
        return true;
    }
}

public enum RelativeBindingSourceMode
{
    TemplatedParent,
    Self,
    FindAncestor,
    FindAncestorBindingContext
}

public sealed class RelativeBindingSource(RelativeBindingSourceMode mode, Type ancestorType = null, int ancestorLevel = 1)
{
    public static RelativeBindingSource Self { get; } = new(RelativeBindingSourceMode.Self);

    public static RelativeBindingSource TemplatedParent { get; } = new(RelativeBindingSourceMode.TemplatedParent);

    public RelativeBindingSourceMode Mode { get; } = mode;

    public Type AncestorType { get; } = ancestorType;

    public int AncestorLevel { get; } = ancestorLevel;

    /// <param name="passed">Takes every control passed on the way up: a change of its parent or context may change the source.</param>
    internal object Resolve(BindableObject target, List<BindableObject> passed)
    {
        if (Mode == RelativeBindingSourceMode.Self)
            return target;

        if (Mode == RelativeBindingSourceMode.TemplatedParent)
            throw new NotSupportedException("RelativeSource TemplatedParent is not supported: drawn controls have no ControlTemplate.");

        if (AncestorType == null)
            throw new InvalidOperationException($"RelativeSource {Mode} needs an AncestorType.");

        var level = 0;
        var parent = ParentOf(target);
        while (parent != null)
        {
            passed.Add(parent);
            var found = Mode == RelativeBindingSourceMode.FindAncestor ? parent : parent.BindingContext;
            if (AncestorType.IsInstanceOfType(found) && ++level >= AncestorLevel)
                return found;

            parent = ParentOf(parent);
        }

        return null;
    }

    internal static BindableObject ParentOf(BindableObject item) => item switch
    {
        SkiaControl control => control.Parent as BindableObject,
        SkiaEffect effect => effect.Parent,
        _ => null
    };
}

public sealed class AppThemeBinding : BindingBase
{
    public object Light { get; set; }

    public object Dark { get; set; }

    public object Default { get; set; }

    internal override bool FollowsContext => false;

    internal override void Watch(BindingExpression expression) => Application.ThemeFollowers.Add(expression);

    public object Current => (Application.Current?.RequestedTheme == AppTheme.Dark ? Dark : Light) ?? Default;

    internal override bool TryRead(object source, out object value)
    {
        value = Current;
        return true;
    }

    internal override void Write(object source, object value)
    {
    }

    internal override IEnumerable<(object Part, string Property)> Parts(object source) => [];
}

public static class BindingExtensions
{
    static readonly ConditionalWeakTable<BindableObject, Dictionary<BindableProperty, BindingExpression>> Active = new();

    // the web BindableProperty.Create takes a default binding mode and forgets it
    static readonly HashSet<BindableProperty> TwoWay =
    [
        SkiaSlider.EndProperty,
        SkiaSlider.StartProperty,
        SkiaToggle.IsToggledProperty,
    ];

    /// <summary>Makes {Binding} without a Mode two-way for this property, as BindingMode.TwoWay in Create does on MAUI.</summary>
    public static void BindTwoWayByDefault(params BindableProperty[] properties) => TwoWay.UnionWith(properties);

    public static void SetBinding(this BindableObject target, BindableProperty property, BindingBase binding)
    {
        target.RemoveBinding(property);
        if (target is SkiaControl)
            target.RemoveBinding(LiveSetter.StandIn(property)); // the control's own binding beats the one of its style

        var mode = binding.Mode != BindingMode.Default ? binding.Mode : TwoWay.Contains(property) ? BindingMode.TwoWay : BindingMode.OneWay;
        Active.GetOrCreateValue(target)[property] = new BindingExpression(target, binding, mode, property.ReturnType,
            value => XamlValue.Set(target, property, value), property);
    }

    public static void SetBinding(this BindableObject target, BindableProperty property, string path, BindingMode mode = BindingMode.Default,
        IValueConverter converter = null, string stringFormat = null)
        => target.SetBinding(property, new Binding(path, mode, converter, null, stringFormat));

    /// <summary>Connects a binding from a style. False when it is at work already or the control has its own.</summary>
    internal static bool ConnectStyled(this SkiaControl target, BindableProperty standIn, BindableProperty property, BindingBase binding)
    {
        if (Active.TryGetValue(target, out var expressions)
            && (expressions.ContainsKey(property) || (expressions.TryGetValue(standIn, out var current) && ReferenceEquals(current.Binding, binding))))
            return false;

        target.RemoveBinding(standIn);
        Active.GetOrCreateValue(target)[standIn] = new BindingExpression(target, binding, BindingMode.OneWay, property.ReturnType,
            value => LiveSetter.Set(target, property, value), property);
        return true;
    }

    internal static BindingBase GetBinding(this BindableObject target, BindableProperty property)
        => Active.TryGetValue(target, out var expressions) && expressions.TryGetValue(property, out var expression) ? expression.Binding : null;

    public static void RemoveBinding(this BindableObject target, BindableProperty property)
    {
        if (Active.TryGetValue(target, out var expressions) && expressions.Remove(property, out var expression))
            expression.Dispose();
    }
}

/// <summary>One binding at work between a target and its source.</summary>
sealed class BindingExpression : IDisposable
{
    readonly BindableObject _target;
    readonly BindingBase _binding;
    readonly BindingMode _mode;
    readonly Type _type;
    readonly Action<object> _apply;
    readonly BindableProperty _property;
    readonly List<Subscription> _subscriptions = new();
    List<BindableObject> _ancestors;
    object _source;
    bool _busy;

    /// <param name="property">The target property, null for a trigger's condition.</param>
    public BindingExpression(BindableObject target, BindingBase binding, BindingMode mode, Type type, Action<object> apply, BindableProperty property = null)
    {
        (_target, _binding, _mode, _type, _apply, _property) = (target, binding, mode, type, apply, property);

        // a value nobody on the target can change needs no look at the target's changes
        if (_binding.FollowsContext || SeeksAncestor || _mode is BindingMode.TwoWay or BindingMode.OneWayToSource)
            _target.PropertyChanged += OnTargetChanged;

        _binding.Watch(this);
        Connect();
    }

    public BindingBase Binding => _binding;

    public bool Disposed { get; private set; }

    bool SeeksAncestor => _binding.Source is RelativeBindingSource { Mode: not RelativeBindingSourceMode.Self };

    public void Dispose()
    {
        Disposed = true;
        _target.PropertyChanged -= OnTargetChanged;
        Unsubscribe(0);
        LeaveAncestors();
    }

    /// <summary>The theme or a resource changed.</summary>
    public void Changed()
    {
        FindResources();
        Refresh();
    }

    // a dynamic resource reads the resources of the controls around its target: where that one sits matters
    void FindResources()
    {
        if (_binding is not DynamicResource || !PlainProperties.ControlsHaveResources)
            return;

        LeaveAncestors();
        _ancestors = new List<BindableObject>();
        for (var item = _target; item != null; item = RelativeBindingSource.ParentOf(item))
        {
            _ancestors.Add(item);
            item.PropertyChanged += OnAncestorChanged;
        }

        _source = _ancestors;
    }

    object FindSource(RelativeBindingSource relative)
    {
        LeaveAncestors();
        var passed = new List<BindableObject>();
        var source = relative.Resolve(_target, passed);
        if (passed.Count > 0)
        {
            _ancestors = passed;
            foreach (var ancestor in passed)
                ancestor.PropertyChanged += OnAncestorChanged;
        }

        return source;
    }

    void LeaveAncestors()
    {
        if (_ancestors == null)
            return;

        foreach (var ancestor in _ancestors)
            ancestor.PropertyChanged -= OnAncestorChanged;

        _ancestors = null;
    }

    void OnAncestorChanged(object sender, PropertyChangedEventArgs e)
    {
        if (_binding is DynamicResource)
        {
            if (e.PropertyName == nameof(SkiaControl.Parent))
                Changed();
        }
        else if (e.PropertyName is nameof(SkiaControl.Parent) or nameof(BindableObject.BindingContext))
        {
            Seek();
        }
    }

    void Seek()
    {
        if (!ReferenceEquals(FindSource((RelativeBindingSource)_binding.Source), _source))
            Connect();
    }

    void Connect()
    {
        _source = _binding.Source switch
        {
            null => _target.BindingContext,
            RelativeBindingSource relative => FindSource(relative),
            var source => source
        };
        FindResources();

        Subscribe();

        if (_mode == BindingMode.OneWayToSource)
            WriteSource();
        else if (_source != null || (_binding.Source != null && !SeeksAncestor) || !_binding.FollowsContext && _binding.Source == null || _binding.FallbackValue != null)
            Refresh();
    }

    void OnTargetChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SkiaControl.Parent) && SeeksAncestor)
        {
            Seek();
        }
        else if (e.PropertyName == nameof(BindableObject.BindingContext))
        {
            if (_binding.FollowsContext && !ReferenceEquals(_source, _target.BindingContext))
                Connect();
        }
        else if (_property != null && e.PropertyName == _property.PropertyName && !_busy && _mode is BindingMode.TwoWay or BindingMode.OneWayToSource)
        {
            WriteSource();
        }
    }

    void WriteSource()
    {
        if (_source == null)
            return;

        var value = PlainProperties.Read(_target, _property);
        if (_binding.Converter != null)
            value = _binding.Converter.ConvertBack(value, typeof(object), _binding.ConverterParameter, CultureInfo.CurrentUICulture);

        _busy = true;
        try
        {
            _binding.Write(_source, value);
        }
        finally
        {
            _busy = false;
        }
    }

    void Refresh()
    {
        var found = _binding.TryRead(_source, out var value);
        if (!found && _binding is DynamicResource)
            return;

        if (found && _binding.Converter != null)
            value = _binding.Converter.Convert(value, _type, _binding.ConverterParameter, CultureInfo.CurrentUICulture);

        if (!found)
            value = _binding.FallbackValue ?? Default();
        else if (value == null)
            value = _binding.TargetNullValue ?? (_type.IsValueType ? Default() : null);
        else if (_binding.StringFormat != null && _type.IsAssignableFrom(typeof(string)))
            value = string.Format(CultureInfo.CurrentCulture, _binding.StringFormat, value);

        if (!XamlValue.TryConvert(value, _type, out value))
            value = _binding.FallbackValue ?? Default();

        _busy = true;
        try
        {
            _apply(value);
        }
        finally
        {
            _busy = false;
        }
    }

    object Default() => _property?.DefaultValue;

    void Subscribe()
    {
        Unsubscribe(0);
        if (_mode is BindingMode.OneTime or BindingMode.OneWayToSource)
            return;

        foreach (var (part, property) in _binding.Parts(_source))
            _subscriptions.Add(part is INotifyPropertyChanged source ? new Subscription(source, property, this, _subscriptions.Count) : null);
    }

    void Unsubscribe(int from)
    {
        for (var i = _subscriptions.Count - 1; i >= from; i--)
        {
            _subscriptions[i]?.Dispose();
            _subscriptions.RemoveAt(i);
        }
    }

    void OnSourceChanged(int index)
    {
        // an object in the middle of the path was replaced: listen to the new ones after it
        if (index < _subscriptions.Count - 1)
            Subscribe();

        if (!_busy || _mode != BindingMode.TwoWay)
            Refresh();
    }

    /// <summary>Listens weakly: a long-living view model does not keep closed screens in memory.</summary>
    sealed class Subscription : IDisposable
    {
        readonly INotifyPropertyChanged _source;
        readonly string _name;
        readonly WeakReference<BindingExpression> _owner;
        readonly int _index;

        public Subscription(INotifyPropertyChanged source, string name, BindingExpression owner, int index)
        {
            (_source, _name, _owner, _index) = (source, name, new WeakReference<BindingExpression>(owner), index);
            source.PropertyChanged += OnChanged;
        }

        public void Dispose() => _source.PropertyChanged -= OnChanged;

        void OnChanged(object sender, PropertyChangedEventArgs e)
        {
            if (!string.IsNullOrEmpty(e.PropertyName) && e.PropertyName != _name)
                return;

            if (_owner.TryGetTarget(out var owner))
                owner.OnSourceChanged(_index);
            else
                Dispose();
        }
    }
}

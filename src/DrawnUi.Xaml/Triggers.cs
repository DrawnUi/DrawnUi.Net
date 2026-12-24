using System.Collections.ObjectModel;
using DrawnUi.Draw;

namespace DrawnUi.Xaml;

/// <summary>Applies its setters while the bound value equals <see cref="Value"/>.</summary>
[ContentProperty(nameof(Setters))]
public sealed class DataTrigger([Parameter("TargetType")] Type targetType) : TriggerBase
{
    public new Type TargetType { get; } = targetType;

    public BindingBase Binding { get; set; }

    public object Value { get; set; }

    public IList<Setter> Setters { get; } = new List<Setter>();

    internal bool Matches(object bound)
        => Equals(bound, Value) || (bound != null && XamlValue.TryConvert(Value, bound.GetType(), out var converted) && Equals(bound, converted));
}

/// <summary>
/// The triggers of one control. Of the active ones that set a property the last declared wins; when none is left,
/// the property gets the value it would have without triggers.
/// </summary>
public sealed class TriggerCollection(BindableObject owner) : Collection<TriggerBase>
{
    readonly HashSet<DataTrigger> _active = new();
    readonly Dictionary<BindableProperty, object> _held = new();
    readonly List<BindingExpression> _conditions = new();

    /// <summary>Keeps a value written by a binding for later when a trigger owns the property now.</summary>
    internal static bool Hold(BindableObject target, BindableProperty property, object value)
    {
        // reading Triggers would create the collection for every bound control
        if (!Owners.TryGetValue(target, out var triggers) || !triggers._held.ContainsKey(property))
            return false;

        triggers._held[property] = value;
        return true;
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BindableObject, TriggerCollection> Owners = new();

    protected override void InsertItem(int index, TriggerBase item)
    {
        if (item is not DataTrigger trigger)
            throw new NotSupportedException($"{item.GetType().Name} is not supported, use DataTrigger.");

        if (!trigger.TargetType.IsInstanceOfType(owner))
            throw new InvalidOperationException($"A trigger for {trigger.TargetType.Name} is set on {owner.GetType().Name}.");

        base.InsertItem(index, item);
        Owners.AddOrUpdate(owner, this);
        _conditions.Add(new BindingExpression(owner, trigger.Binding, BindingMode.OneWay, typeof(object), bound => Update(trigger, trigger.Matches(bound))));
    }

    void Update(DataTrigger trigger, bool active)
    {
        if (active ? !_active.Add(trigger) : !_active.Remove(trigger))
            return;

        foreach (var setter in trigger.Setters)
            Apply(setter.Property);
    }

    void Apply(BindableProperty property)
    {
        Setter winner = null;
        foreach (var item in this)
            if (item is DataTrigger trigger && _active.Contains(trigger))
                winner = trigger.Setters.LastOrDefault(setter => setter.Property == property) ?? winner;

        object value;
        if (winner != null)
        {
            if (!_held.ContainsKey(property))
                _held[property] = PlainProperties.Read(owner, property);
            value = winner.Value;
        }
        else if (!_held.Remove(property, out value))
        {
            return;
        }

        if (property == SkiaControl.StyleProperty && owner is SkiaControl control)
            StyleSwitch.Apply(control, (Style)value);
        else
            XamlValue.Write(owner, property, value);
    }
}

/// <summary>Replaces a style: what only the old one set goes back to its default first.</summary>
static class StyleSwitch
{
    static readonly Dictionary<(Style, Style), Style> Resets = new();

    public static void Apply(SkiaControl control, Style style)
    {
        var old = control.Style;
        if (ReferenceEquals(old, style))
            return;

        if (old != null && Reset(control, old, style) is { } reset)
            control.ApplyStyle(reset);

        control.Style = style;
    }

    static Style Reset(SkiaControl control, Style old, Style style)
    {
        // a null part of the key is fine: no style at all
        if (Resets.TryGetValue((old, style), out var reset))
            return reset;

        var kept = style == null ? [] : control.GetOptimizedSetters(style).Select(setter => setter.Property).ToHashSet();
        var gone = control.GetOptimizedSetters(old).Where(setter => !kept.Contains(setter.Property)).ToList();

        if (gone.Count > 0)
        {
            reset = new Style
            {
                TargetType = old.TargetType,
                ApplyToDerivedTypes = true,
                Class = $"reset#{Resets.Count}"
            };

            foreach (var setter in gone)
                reset.Setters.Add(new Setter
                {
                    Property = setter.Property,
                    Value = setter.Property.DefaultValue
                });
        }

        Resets[(old, style)] = reset;
        return reset;
    }
}

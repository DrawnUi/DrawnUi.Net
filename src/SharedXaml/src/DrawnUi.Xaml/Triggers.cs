using System.Collections.ObjectModel;
using DrawnUi.Draw;

namespace DrawnUi.Xaml;

/// <summary>A trigger with a condition: its setters work while the condition is met.</summary>
[ContentProperty(nameof(Setters))]
public abstract class SetterTrigger(Type targetType) : TriggerBase
{
    public new Type TargetType { get; } = targetType;

    public object Value { get; set; }

    public IList<Setter> Setters { get; } = new List<Setter>();

    internal abstract BindingBase Condition { get; }
}

/// <summary>Applies its setters while the bound value equals <see cref="SetterTrigger.Value"/>.</summary>
[ContentProperty(nameof(Setters))]
public sealed class DataTrigger([Parameter("TargetType")] Type targetType) : SetterTrigger(targetType)
{
    public BindingBase Binding { get; set; }

    internal override BindingBase Condition => Binding;
}

/// <summary>Applies its setters while a property of the control itself equals <see cref="SetterTrigger.Value"/>.</summary>
[ContentProperty(nameof(Setters))]
public sealed class Trigger([Parameter("TargetType")] Type targetType) : SetterTrigger(targetType)
{
    public BindableProperty Property { get; set; }

    internal override BindingBase Condition => new OwnProperty(Property);

    sealed class OwnProperty : BindingBase
    {
        readonly BindableProperty _property;

        public OwnProperty(BindableProperty property)
        {
            _property = property;
            Source = RelativeBindingSource.Self;
        }

        internal override bool TryRead(object source, out object value)
        {
            value = PlainProperties.Read((BindableObject)source, _property);
            return true;
        }

        internal override void Write(object source, object value)
        {
        }

        internal override IEnumerable<(object Part, string Property)> Parts(object source) => [(source, _property.PropertyName)];
    }
}

/// <summary>What Style is in XAML: the engine's style plus triggers that work.</summary>
[ContentProperty(nameof(Setters))]
public sealed class XamlStyle : Style
{
    static int _made;

    public XamlStyle()
    {
        Triggers = new StyleTriggers(this);

        // the engine keeps the setters of a style by this name: two styles for one control type must not share it
        Class = $"xaml#{Interlocked.Increment(ref _made)}";
    }

    public new IList<TriggerBase> Triggers { get; }
}

/// <summary>The triggers of a style, those of the styles it is based on first.</summary>
sealed class StyleTriggers(Style style) : Collection<TriggerBase>
{
    protected override void InsertItem(int index, TriggerBase item)
    {
        // the engine hands a style's setters to its controls: this one brings the triggers
        if (Count == 0)
            style.Setters.Add(new Setter
            {
                Property = LiveSetter.StandIn(PlainProperties.TriggersProperty),
                Value = this
            });

        base.InsertItem(index, item);
    }

    public IEnumerable<TriggerBase> All
        => ((style.BasedOn?.Setters.FirstOrDefault(setter => setter.Value is StyleTriggers)?.Value as StyleTriggers)?.All ?? []).Concat(this);
}

/// <summary>
/// The triggers of one control. Of the active ones that set a property the last declared wins; when none is left,
/// the property gets the value it would have without triggers.
/// </summary>
public sealed class TriggerCollection(BindableObject owner, bool fromStyle = false) : Collection<TriggerBase>
{
    readonly HashSet<SetterTrigger> _active = new();
    readonly List<BindingExpression> _conditions = new();

    protected override void InsertItem(int index, TriggerBase item)
    {
        if (item is not SetterTrigger trigger)
            throw new NotSupportedException($"{item.GetType().Name} is not supported, use DataTrigger or Trigger.");

        if (!trigger.TargetType.IsInstanceOfType(owner))
            throw new InvalidOperationException($"A trigger for {trigger.TargetType.Name} is set on {owner.GetType().Name}.");

        base.InsertItem(index, item);
        if (fromStyle)
            Overrides.Of(owner).StyleTriggers = Winner;
        else
            Overrides.Of(owner).Triggers = Winner;

        _conditions.Add(new BindingExpression(owner, trigger.Condition, BindingMode.OneWay, typeof(object), bound => Update(trigger, XamlValue.Matches(bound, trigger.Value))));
    }

    /// <summary>The style these came from is gone.</summary>
    internal void Leave()
    {
        foreach (var condition in _conditions)
            condition.Dispose();

        _conditions.Clear();
        foreach (var trigger in _active.ToList())
            Update(trigger, false);
    }

    void Update(SetterTrigger trigger, bool active)
    {
        if (active ? !_active.Add(trigger) : !_active.Remove(trigger))
            return;

        foreach (var setter in trigger.Setters)
            Overrides.Of(owner).Apply(LiveSetter.Real(setter.Property));
    }

    Setter Winner(BindableProperty property)
    {
        Setter winner = null;
        foreach (var item in this)
            if (item is SetterTrigger trigger && _active.Contains(trigger))
                winner = trigger.Setters.LastOrDefault(setter => LiveSetter.Real(setter.Property) == property) ?? winner;
        return winner;
    }
}

/// <summary>
/// What triggers and visual states put over the values of one control. The value underneath waits and comes back.
/// </summary>
sealed class Overrides(BindableObject owner)
{
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BindableObject, Overrides> Owners = new();

    readonly Dictionary<BindableProperty, object> _held = new();
    readonly Dictionary<BindableProperty, (Setter Setter, BindingExpression Live)> _live = new();

    /// <summary>The trigger setter that wins for a property, null for none.</summary>
    public Func<BindableProperty, Setter> Triggers { get; set; }

    /// <summary>The same for the triggers of the control's style.</summary>
    public Func<BindableProperty, Setter> StyleTriggers { get; set; }

    /// <summary>The visual state setter that wins for a property: it beats the triggers, as on MAUI.</summary>
    public Func<BindableProperty, Setter> States { get; set; }

    public static Overrides Of(BindableObject owner) => Owners.GetValue(owner, static target => new Overrides(target));

    /// <summary>Keeps a value written by a binding for later when a trigger or a state owns the property now.</summary>
    public static bool Hold(BindableObject target, BindableProperty property, object value)
    {
        if (!Owners.TryGetValue(target, out var overrides) || !overrides._held.ContainsKey(property))
            return false;

        overrides._held[property] = value;
        return true;
    }

    public void Apply(BindableProperty property)
    {
        var winner = States?.Invoke(property) ?? Triggers?.Invoke(property) ?? StyleTriggers?.Invoke(property);
        if (_live.TryGetValue(property, out var live))
        {
            if (ReferenceEquals(live.Setter, winner))
                return;

            _live.Remove(property);
            live.Live.Dispose();
        }

        if (winner == null)
        {
            if (_held.Remove(property, out var value))
                Write(property, value);
            return;
        }

        if (!_held.ContainsKey(property))
            _held[property] = PlainProperties.Read(owner, property);

        if (winner.Value is BindingBase binding)
            _live[property] = (winner, new BindingExpression(owner, binding, BindingMode.OneWay, property.ReturnType, value => Write(property, value), property));
        else
            Write(property, winner.Value);
    }

    void Write(BindableProperty property, object value)
    {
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

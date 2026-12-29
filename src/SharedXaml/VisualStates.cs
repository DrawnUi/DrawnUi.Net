using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using DrawnUi.Draw;

namespace DrawnUi.Xaml;

[ContentProperty(nameof(Setters))]
[RuntimeNameProperty(nameof(Name))]
public sealed class VisualState
{
    public string Name { get; set; }

    public Type TargetType { get; set; }

    public IList<Setter> Setters { get; } = new List<Setter>();

    public IList<StateTriggerBase> StateTriggers { get; } = new List<StateTriggerBase>();
}

[ContentProperty(nameof(States))]
[RuntimeNameProperty(nameof(Name))]
public sealed class VisualStateGroup
{
    public string Name { get; set; }

    public Type TargetType { get; set; }

    public IList<VisualState> States { get; } = new List<VisualState>();
}

/// <summary>The states of one control or, in a style, of every control with that style.</summary>
public sealed class VisualStateGroupList : Collection<VisualStateGroup>
{
    internal event Action Changed;

    protected override void InsertItem(int index, VisualStateGroup item)
    {
        base.InsertItem(index, item);
        Changed?.Invoke();
    }

    protected override void RemoveItem(int index)
    {
        base.RemoveItem(index);
        Changed?.Invoke();
    }

    protected override void SetItem(int index, VisualStateGroup item)
    {
        base.SetItem(index, item);
        Changed?.Invoke();
    }

    protected override void ClearItems()
    {
        base.ClearItems();
        Changed?.Invoke();
    }
}

/// <summary>A condition that puts the control into the state it is written in.</summary>
public abstract class StateTriggerBase : BindableObject
{
    internal abstract BindableProperty Condition { get; }

    internal abstract bool IsMet(object value);
}

/// <summary>Active while <see cref="IsActive"/> is true.</summary>
public sealed class StateTrigger : StateTriggerBase
{
    public static readonly BindableProperty IsActiveProperty = BindableProperty.Create(nameof(IsActive), typeof(bool), typeof(StateTrigger), false);

    public new bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    internal override BindableProperty Condition => IsActiveProperty;

    internal override bool IsMet(object value) => value is true;
}

/// <summary>Active while <see cref="Property"/> equals <see cref="Value"/>.</summary>
public sealed class CompareStateTrigger : StateTriggerBase
{
    public static readonly BindableProperty PropertyProperty = BindableProperty.Create(nameof(Property), typeof(object), typeof(CompareStateTrigger));

    public object Property
    {
        get => GetValue(PropertyProperty);
        set => SetValue(PropertyProperty, value);
    }

    public object Value { get; set; }

    internal override BindableProperty Condition => PropertyProperty;

    internal override bool IsMet(object value) => XamlValue.Matches(value, Value);
}

/// <summary>
/// Visual states as on MAUI. A control goes to Normal and Disabled by itself, to other states through
/// <see cref="GoToState"/> or a state trigger. What a state sets wins over data triggers and over the control's own values.
/// </summary>
public static class VisualStateManager
{
    static readonly ConditionalWeakTable<BindableObject, ControlStates> All = new();

    public static readonly BindableProperty VisualStateGroupsProperty = BindableProperty.Create("VisualStateGroups", typeof(VisualStateGroupList),
        typeof(VisualStateManager), null, defaultValueCreator: target =>
        {
            var groups = new VisualStateGroupList();
            Attach(target, groups, true);
            return groups;
        }, propertyChanged: (target, _, value) => Attach(target, (VisualStateGroupList)value, false));

    public static VisualStateGroupList GetVisualStateGroups(BindableObject target) => (VisualStateGroupList)target.GetValue(VisualStateGroupsProperty);

    public static void SetVisualStateGroups(BindableObject target, VisualStateGroupList value) => target.SetValue(VisualStateGroupsProperty, value);

    /// <param name="filling">XAML adds the groups after this call. A list from a style comes complete, and it outlives
    /// the control: listening to it would keep every control with that style.</param>
    static void Attach(BindableObject target, VisualStateGroupList groups, bool filling)
    {
        if (All.TryGetValue(target, out var old))
        {
            All.Remove(target);
            old.Leave();
        }

        if (groups != null)
        {
            var states = new ControlStates(target, groups);
            All.Add(target, states);
            states.Enter(filling);
        }
    }

    /// <summary>Puts the control into the state in every group that has it. False when none has.</summary>
    public static bool GoToState(BindableObject control, string name) => All.TryGetValue(control, out var states) && states.Go(name);
}

/// <summary>The states one control is in.</summary>
sealed class ControlStates(BindableObject owner, VisualStateGroupList groups)
{
    readonly Dictionary<VisualStateGroup, VisualState> _current = new();
    readonly List<BindingExpression> _conditions = new();
    readonly HashSet<StateTriggerBase> _met = new();
    bool _left;

    public void Enter(bool filling)
    {
        owner.PropertyChanged += OnOwnerChanged;
        if (filling)
            groups.Changed += Reset;

        Reset();
    }

    public void Leave()
    {
        _left = true;
        owner.PropertyChanged -= OnOwnerChanged;
        groups.Changed -= Reset;
        Clear();
    }

    void Clear()
    {
        foreach (var condition in _conditions)
            condition.Dispose();

        _conditions.Clear();
        _met.Clear();
        foreach (var group in _current.Keys.ToList())
            Switch(group, null);
    }

    void Reset()
    {
        Clear();

        foreach (var group in groups)
            foreach (var state in group.States)
                foreach (var trigger in state.StateTriggers)
                {
                    // the trigger may belong to a style: its binding reads the context of this control
                    var condition = trigger.GetBinding(trigger.Condition) ?? new Binding(trigger.Condition.PropertyName, source: trigger);
                    _conditions.Add(new BindingExpression(owner, condition, BindingMode.OneWay, typeof(object), value => Met(group, trigger, trigger.IsMet(value))));
                }

        GoCommon();
    }

    void OnOwnerChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "IsEnabled")
            GoCommon();
    }

    void GoCommon() => Go(PlainProperties.GetIsEnabled(owner) ? "Normal" : "Disabled");

    void Met(VisualStateGroup group, StateTriggerBase trigger, bool met)
    {
        if (_left || (met ? !_met.Add(trigger) : !_met.Remove(trigger)))
            return;

        // the first state with a trigger that is met; with none left the group has no state, as on MAUI
        Switch(group, group.States.FirstOrDefault(state => state.StateTriggers.Any(_met.Contains)));
    }

    public bool Go(string name)
    {
        var found = false;
        foreach (var group in groups)
        {
            // a group moved by its triggers does not listen to names
            if (group.States.FirstOrDefault(state => state.Name == name) is not { } state || group.States.Any(other => other.StateTriggers.Count > 0))
                continue;

            found = true;
            Switch(group, state);
        }

        return found;
    }

    void Switch(VisualStateGroup group, VisualState state)
    {
        _current.TryGetValue(group, out var old);
        if (ReferenceEquals(old, state))
            return;

        if (state?.Setters.FirstOrDefault(setter => !string.IsNullOrEmpty(setter.TargetName)) is { } named)
            throw new NotSupportedException($"Setter.TargetName '{named.TargetName}' in a visual state is not supported.");

        if (state == null)
            _current.Remove(group);
        else
            _current[group] = state;

        var overrides = Overrides.Of(owner);
        overrides.States = property =>
        {
            Setter winner = null;
            foreach (var one in groups)
                if (_current.TryGetValue(one, out var active))
                    winner = active.Setters.LastOrDefault(setter => LiveSetter.Real(setter.Property) == property) ?? winner;
            return winner;
        };

        foreach (var property in (old?.Setters ?? []).Concat(state?.Setters ?? []).Select(setter => LiveSetter.Real(setter.Property)).Distinct().ToList())
            overrides.Apply(property);
    }
}

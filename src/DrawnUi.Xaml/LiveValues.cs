using System.Collections.Concurrent;
using System.ComponentModel;
using DrawnUi.Draw;

namespace DrawnUi.Xaml;

/// <summary>
/// Expressions waiting for something the whole app shares: the theme, a resource. Held weakly, so a closed screen
/// goes away; the list drops the gone ones each time it doubled.
/// </summary>
sealed class Watchers
{
    readonly List<WeakReference<BindingExpression>> _items = new();
    int _cleanAt = 64;

    public void Add(BindingExpression expression)
    {
        lock (_items)
        {
            if (_items.Count >= _cleanAt)
            {
                _items.RemoveAll(item => !item.TryGetTarget(out var target) || target.Disposed);
                _cleanAt = Math.Max(64, _items.Count * 2);
            }

            _items.Add(new WeakReference<BindingExpression>(expression));
        }
    }

    public void Notify(Func<BindingExpression, bool> concerns = null)
    {
        WeakReference<BindingExpression>[] items;
        lock (_items)
        {
            if (_items.Count == 0)
                return;

            items = _items.ToArray();
        }

        foreach (var item in items)
            if (item.TryGetTarget(out var expression) && !expression.Disposed && concerns?.Invoke(expression) != false)
                expression.Changed();
    }
}

/// <summary>
/// Lets a style setter hold a binding, a dynamic resource or a theme value. The engine writes plain values only, so such
/// a setter names a stand-in for the property: writing it connects the binding to the control being styled. The stand-in
/// has the name of the real property, so values set on the control itself and setters of derived styles win as always.
/// </summary>
static class LiveSetter
{
    static readonly object Nothing = new();
    static readonly object Update = new();
    static readonly ConcurrentDictionary<BindableProperty, BindableProperty> StandIns = new();
    static readonly ConcurrentDictionary<BindableProperty, BindableProperty> Reals = new();
    static readonly ConcurrentDictionary<BindableProperty, Style> Updates = new();
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SkiaControl, HashSet<BindableProperty>> Styled = new();
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SkiaControl, ActiveTriggers> StyleTriggers = new();

    sealed record ActiveTriggers(StyleTriggers Source, TriggerCollection Active);

    [ThreadStatic] static object _pending;

    public static BindableProperty StandIn(BindableProperty real) => StandIns.GetOrAdd(real, static property =>
    {
        var standIn = BindableProperty.Create(property.PropertyName, typeof(object), typeof(SkiaControl), Nothing,
            coerceValue: (target, value) =>
            {
                Write((SkiaControl)target, property, value);
                return Nothing; // never stored
            });
        Reals[standIn] = property;
        return standIn;
    });

    /// <summary>The property a setter is about.</summary>
    public static BindableProperty Real(BindableProperty property) => Reals.TryGetValue(property, out var real) ? real : property;

    static void Write(SkiaControl control, BindableProperty property, object value)
    {
        if (ReferenceEquals(value, Update))
        {
            XamlValue.Set(control, property, _pending);
            return;
        }

        if (value is BindingBase binding)
        {
            if (control.ConnectStyled(StandIn(property), property, binding))
                Follow(control, property);
            return;
        }

        if (value is StyleTriggers triggers)
        {
            if (StyleTriggers.TryGetValue(control, out var current) && ReferenceEquals(current.Source, triggers))
                return;

            Release(control, property);
            var active = new TriggerCollection(control, true);
            StyleTriggers.AddOrUpdate(control, new ActiveTriggers(triggers, active));
            Follow(control, property);
            foreach (var trigger in triggers.All)
                active.Add(trigger);
            return;
        }

        // the style that had a live value here is gone
        Release(control, property);
        if (property == PlainProperties.TriggersProperty)
            return;

        XamlValue.Set(control, property, property.DefaultValue);
    }

    static void Release(SkiaControl control, BindableProperty property)
    {
        control.RemoveBinding(StandIn(property));
        if (property == PlainProperties.TriggersProperty && StyleTriggers.TryGetValue(control, out var triggers))
        {
            StyleTriggers.Remove(control);
            triggers.Active.Leave();
        }
    }

    /// <summary>A new value of a style's binding: written as the style writes, so it never counts as set by the app.</summary>
    public static void Set(SkiaControl control, BindableProperty property, object value)
    {
        var style = Updates.GetOrAdd(property, static real => new Style
        {
            TargetType = typeof(SkiaControl),
            ApplyToDerivedTypes = true,
            Class = $"live#{Updates.Count}#{real.DeclaringType.FullName}.{real.PropertyName}",
            Setters =
            {
                new Setter
                {
                    Property = StandIn(real),
                    Value = Update
                }
            }
        });

        var outer = _pending;
        _pending = value;
        try
        {
            control.ApplyStyle(style);
        }
        finally
        {
            _pending = outer;
        }
    }

    static void Follow(SkiaControl control, BindableProperty property)
    {
        if (!Styled.TryGetValue(control, out var properties))
        {
            Styled.Add(control, properties = new());
            control.PropertyChanged += OnStyledChanged;
        }

        properties.Add(property);
    }

    // another style was set: bindings only the old one had stop
    static void OnStyledChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SkiaControl.Style) || sender is not SkiaControl control || !Styled.TryGetValue(control, out var properties))
            return;

        var type = control.GetType();
        var styles = StylesCollection.Styles.Where(style => style.TargetType == type || (style.ApplyToDerivedTypes && type.IsSubclassOf(style.TargetType))).ToList();
        if (control.Style != null)
            styles.Add(control.Style);

        var kept = styles.SelectMany(control.GetOptimizedSetters).Select(setter => setter.Property).ToHashSet();
        foreach (var property in properties.ToArray())
        {
            if (kept.Contains(StandIn(property)))
                continue;

            properties.Remove(property);
            Release(control, property);
        }
    }
}

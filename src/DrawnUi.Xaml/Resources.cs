using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using DrawnUi.Draw;

namespace DrawnUi.Xaml;

public class ResourceDictionary : IDictionary<string, object>
{
    static readonly Dictionary<Type, ResourceDictionary> Shared = new();

    readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);
    ResourceDictionary _source;
    bool _followed;

    /// <summary>The generator's mark for the text to dictionary conversion of <see cref="Source"/>.</summary>
    public sealed class RDSourceTypeConverter : TypeConverter;

    [TypeConverter(typeof(RDSourceTypeConverter))]
    public Uri Source { get; set; }

    public IList<ResourceDictionary> MergedDictionaries { get; }

    public ResourceDictionary() => MergedDictionaries = new Merged(this);

    /// <summary>Dynamic resources read this dictionary: their controls get its changes.</summary>
    sealed class Merged(ResourceDictionary owner) : Collection<ResourceDictionary>
    {
        protected override void InsertItem(int index, ResourceDictionary item)
        {
            base.InsertItem(index, item);
            if (owner._isAppWide)
                item.MakeAppWide();

            owner.Changed(null);
        }

        protected override void SetItem(int index, ResourceDictionary item)
        {
            base.SetItem(index, item);
            if (owner._isAppWide)
                item.MakeAppWide();

            owner.Changed(null);
        }

        protected override void RemoveItem(int index)
        {
            base.RemoveItem(index);
            owner.Changed(null);
        }

        protected override void ClearItems()
        {
            // a theme switch clears the old colors and adds the new ones: nothing to read in between
            base.ClearItems();
        }
    }

    void Changed(string key)
    {
        if (_followed)
            DynamicResource.Changed(key);
    }

    /// <summary>Reads a value for a dynamic resource: later changes of the dictionaries looked at are reported.</summary>
    internal bool TryGetFollowed(string key, out object value)
    {
        Follow();
        return TryGetValue(key, out value);
    }

    void Follow()
    {
        _followed = true;
        _source?.Follow();
        foreach (var dictionary in MergedDictionaries)
            dictionary.Follow();
    }

    [EditorBrowsable(EditorBrowsableState.Never)]
    public void SetAndCreateSource<T>(Uri value) where T : ResourceDictionary, new()
    {
        if (!Shared.TryGetValue(typeof(T), out var instance))
            Shared[typeof(T)] = instance = new T();

        Source = value;
        _source = instance;
        if (_isAppWide)
            instance.MakeAppWide();
    }

    public bool TryGetValue(string key, out object value)
    {
        if (_values.TryGetValue(key, out value) || _source?.TryGetValue(key, out value) == true)
            return true;

        // the last merged dictionary wins
        for (var i = MergedDictionaries.Count - 1; i >= 0; i--)
            if (MergedDictionaries[i].TryGetValue(key, out value))
                return true;

        return false;
    }

    public object this[string key]
    {
        get => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException($"The resource '{key}' is not present in the dictionary.");
        set
        {
            _values[key] = value;

            // styles are cached by class name: two styles for one control type must not share it
            if (value is Style style)
            {
                if (string.IsNullOrEmpty(style.Class) || style is XamlStyle)
                    style.Class = $"{key}#{++_styles}";

                // a control names a style with a key itself, so it also fits derived controls, as on MAUI
                style.ApplyToDerivedTypes = true;
            }

            Changed(key);
        }
    }

    static int _styles;

    /// <summary>A style without a key: used by every control of its type.</summary>
    public void Add(Style style)
    {
        var derived = style.ApplyToDerivedTypes;
        this[style.TargetType.FullName!] = style;
        style.ApplyToDerivedTypes = derived;

        if (_isAppWide)
            Register(style);
        else
            (_waiting ??= new()).Add(style);
    }

    bool _isAppWide;
    List<Style> _waiting;

    static void Register(Style style)
    {
        StylesCollection.Styles.Add(style);
        SkiaControl.InvalidateStylesCache();
    }

    /// <summary>The dictionary became part of the app's resources: its styles without a key reach every control.</summary>
    internal void MakeAppWide()
    {
        if (_isAppWide)
            return;

        _isAppWide = true;
        _source?.MakeAppWide();
        foreach (var dictionary in MergedDictionaries)
            dictionary.MakeAppWide();

        _waiting?.ForEach(Register);
        _waiting = null;
    }

    /// <summary>True when a file merged here holds a style without a key that no control would get.</summary>
    internal bool HoldsWaitingStyle => _waiting != null || _source?.HoldsWaitingStyle == true || MergedDictionaries.Any(dictionary => dictionary.HoldsWaitingStyle);

    /// <summary>The same for the style type XAML makes: the generator looks for this exact type.</summary>
    public void Add(XamlStyle style) => Add((Style)style);

    public void Add(ResourceDictionary dictionary) => MergedDictionaries.Add(dictionary);

    public void Add(string key, object value) => this[key] = value;

    public void Add(KeyValuePair<string, object> item) => this[item.Key] = item.Value;

    public bool ContainsKey(string key) => TryGetValue(key, out _);

    public bool Remove(string key) => _values.Remove(key);

    public bool Remove(KeyValuePair<string, object> item) => _values.Remove(item.Key);

    public void Clear() => _values.Clear();

    public bool Contains(KeyValuePair<string, object> item) => _values.Contains(item);

    public void CopyTo(KeyValuePair<string, object>[] array, int arrayIndex) => ((ICollection<KeyValuePair<string, object>>)_values).CopyTo(array, arrayIndex);

    public ICollection<string> Keys => _values.Keys;

    public ICollection<object> Values => _values.Values;

    public int Count => _values.Count;

    public bool IsReadOnly => false;

    public IEnumerator<KeyValuePair<string, object>> GetEnumerator() => _values.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

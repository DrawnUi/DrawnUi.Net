using System.Collections;
using System.ComponentModel;
using DrawnUi.Draw;

namespace DrawnUi.Xaml;

public class ResourceDictionary : IDictionary<string, object>
{
    static readonly Dictionary<Type, ResourceDictionary> Shared = new();

    readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);
    ResourceDictionary _source;

    /// <summary>The generator's mark for the text to dictionary conversion of <see cref="Source"/>.</summary>
    public sealed class RDSourceTypeConverter : TypeConverter;

    [TypeConverter(typeof(RDSourceTypeConverter))]
    public Uri Source { get; set; }

    public IList<ResourceDictionary> MergedDictionaries { get; } = new List<ResourceDictionary>();

    [EditorBrowsable(EditorBrowsableState.Never)]
    public void SetAndCreateSource<T>(Uri value) where T : ResourceDictionary, new()
    {
        if (!Shared.TryGetValue(typeof(T), out var instance))
            Shared[typeof(T)] = instance = new T();

        Source = value;
        _source = instance;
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
            if (value is Style style && string.IsNullOrEmpty(style.Class))
                style.Class = $"{key}#{++_styles}";
        }
    }

    static int _styles;

    /// <summary>A style without a key: used by every control of its type.</summary>
    public void Add(Style style)
    {
        this[style.TargetType.FullName!] = style;
        StylesCollection.Styles.Add(style);
        SkiaControl.InvalidateStylesCache();
    }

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

public enum AppTheme
{
    Unspecified,
    Light,
    Dark
}

/// <summary>What App.xaml derives from: the app's resources and theme.</summary>
public class Application : BindableObject
{
    public Application() => Current = this;

    public static Application Current { get; set; }

    public ResourceDictionary Resources { get; set; } = new();

    // ponytail: read once by each AppThemeBinding when it is applied; raise a change here when an app switches theme live
    public AppTheme UserAppTheme { get; set; } = AppTheme.Unspecified;

    public AppTheme RequestedTheme => UserAppTheme == AppTheme.Unspecified ? AppTheme.Light : UserAppTheme;
}

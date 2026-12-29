using System.ComponentModel;
using System.Windows.Data;
using DrawnUi.Draw;
using Xunit;
using static DrawnUi.Wpf.Tests.UiThread;
using Binding = System.Windows.Data.Binding;
using BindingMode = System.Windows.Data.BindingMode;

namespace DrawnUi.Wpf.Tests;

/// <summary>Two-way bindings keep the view model and the drawn control equal.</summary>
public class BindingWriteBackTests
{
    /// <summary>A control whose First sets its Second.</summary>
    public class Pair : SkiaControl
    {
        public static readonly BindableProperty FirstProperty = BindableProperty.Create(nameof(First), typeof(double), typeof(Pair), 0.0,
            propertyChanged: (b, _, now) => ((Pair)b).Second = (double)now * 2);

        public static readonly BindableProperty SecondProperty = BindableProperty.Create(nameof(Second), typeof(double), typeof(Pair), 0.0);

        public static readonly BindableProperty ThirdProperty = BindableProperty.Create(nameof(Third), typeof(double), typeof(Pair), 0.0);

        public double Third
        {
            get => (double)GetValue(ThirdProperty);
            set => SetValue(ThirdProperty, value);
        }

        public double First
        {
            get => (double)GetValue(FirstProperty);
            set => SetValue(FirstProperty, value);
        }

        public double Second
        {
            get => (double)GetValue(SecondProperty);
            set => SetValue(SecondProperty, value);
        }
    }

    public class Model : INotifyPropertyChanged
    {
        double _first;
        double _second;
        double _limited;

        public event PropertyChangedEventHandler PropertyChanged;

        public double First
        {
            get => _first;
            set
            {
                _first = value;
                Raise(nameof(First));
            }
        }

        public double Second
        {
            get => _second;
            set
            {
                _second = value;
                Raise(nameof(Second));
            }
        }

        /// <summary>Never above 10, and sets First.</summary>
        public double Limited
        {
            get => _limited;
            set
            {
                _limited = Math.Min(10, value);
                Raise(nameof(Limited));
                First = _limited;
            }
        }

        void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    static void Bind(Pair pair, string property, string path) => BindingOperations.SetBinding(pair,
        DependencyPropertyDescriptor.FromName(property, typeof(Pair), typeof(Pair)).DependencyProperty,
        new Binding(path) { Mode = BindingMode.TwoWay, });

    [Fact]
    public void A_property_set_by_another_bound_one_reaches_the_view_model() => OnUiThread(() =>
    {
        var model = new Model();
        var pair = new Pair { BindingContext = model, };
        Bind(pair, nameof(Pair.First), nameof(Model.First));
        Bind(pair, nameof(Pair.Second), nameof(Model.Second));
        Pump();

        model.First = 3;
        Assert.Equal(6, pair.Second);
        Assert.Equal(6, model.Second);
    });

    [Fact]
    public void What_the_view_model_changes_in_answer_reaches_the_control() => OnUiThread(() =>
    {
        var model = new Model();
        var pair = new Pair { BindingContext = model, };
        Bind(pair, nameof(Pair.Second), nameof(Model.Limited));
        Bind(pair, nameof(Pair.Third), nameof(Model.First));
        Pump();

        pair.Second = 4;
        Assert.Equal(4, model.Limited);
        Assert.Equal(4, pair.Third);
    });

    public class Switches
    {
        public bool On { get; set; }

        public bool Kept { get; set; }
    }

    [Fact]
    public void A_binding_without_a_mode_takes_the_one_the_property_declares() => OnUiThread(() =>
    {
        static void Toggle(SkiaControl toggle, Binding binding) => BindingOperations.SetBinding(toggle,
            DependencyPropertyDescriptor.FromName(nameof(SkiaSwitch.IsToggled), typeof(SkiaSwitch), typeof(SkiaSwitch)).DependencyProperty, binding);

        var model = new Switches();
        var plain = new SkiaSwitch { BindingContext = model, };
        var oneWay = new SkiaSwitch { BindingContext = model, };
        Toggle(plain, new Binding(nameof(Switches.On)));
        Toggle(oneWay, new Binding(nameof(Switches.Kept)) { Mode = BindingMode.OneWay, });
        Pump();

        plain.IsToggled = true;
        oneWay.IsToggled = true;
        Assert.True(model.On);
        Assert.False(model.Kept);
    });

    [Fact]
    public void A_value_the_view_model_corrects_is_corrected_in_the_control() => OnUiThread(() =>
    {
        var model = new Model();
        var pair = new Pair { BindingContext = model, };
        Bind(pair, nameof(Pair.Second), nameof(Model.Limited));
        Pump();

        pair.Second = 50;
        Assert.Equal(10, model.Limited);
        Assert.Equal(10, pair.Second);
    });
}
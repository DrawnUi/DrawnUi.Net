using System.ComponentModel;
using System.Windows;

namespace DrawnUi.Draw
{
    /// <summary>
    /// WPF adds <see cref="FrameworkContentElement"/> as base via partial declaration, mirroring what
    /// the Blazor head does with LayoutComponentBase. Plain INotifyPropertyChanged + GetValue/SetValue
    /// logic stays in SharedNet/Draw/BindableObject.Plain.cs.
    /// <para>
    /// Being a DependencyObject is what lets a drawn control be the target of <c>{Binding}</c>, a
    /// Style setter or a trigger. It does NOT store anything: values live in the lock-guarded
    /// dictionary in the shared file, which is thread-agnostic, so DrawnUI's off-thread work keeps
    /// working. <see cref="WpfPropertyMirror"/> is what connects the two.
    /// </para>
    /// </summary>
    public partial class BindableObject : FrameworkContentElement
    {
        /// <summary>
        /// The property whose value is crossing between WPF and the engine now, so it is not sent straight back.
        /// Only this one: other properties that change in answer cross as usual.
        /// </summary>
        internal string Mirroring;

        /// <summary>
        /// Names of the properties WPF has written through the mirror. Only these are pushed back on
        /// engine writes; every other engine write (animators, layout) skips the property system.
        /// </summary>
        internal HashSet<string> WpfTouched;

        /// <summary>
        /// Guards only the DataContext ⇄ BindingContext hop. Deliberately not <see cref="Mirroring"/>:
        /// WPF re-evaluates every binding synchronously inside a DataContext change, and those
        /// transfers must reach the engine.
        /// </summary>
        private bool _syncingContext;

        /// <summary>Creates the object and connects it to the WPF property system.</summary>
        public BindableObject()
        {
            WpfPropertyMirror.EnsureRegistered(GetType());

            DataContextChanged += (_, e) =>
            {
                ConnectBindings();
                if (_syncingContext)
                    return;

                _syncingContext = true;
                try
                {
                    // DrawnUI propagates BindingContext down its own tree; WPF bindings resolve against
                    // DataContext. Keeping them equal is what makes {Binding Something} inside a drawn
                    // subtree see the host's DataContext.
                    BindingContext = e.NewValue;
                }
                finally
                {
                    _syncingContext = false;
                }
            };

            PropertyChanged += OnBindablePropertyChangedForMirror;
        }

        /// <summary>
        /// FrameworkContentElement owns IsEnabled and Tag, so the mirror cannot give them a
        /// DependencyProperty of its own; XAML and bindings land on WPF's. Forward those into the
        /// engine so <c>IsEnabled="{Binding CanSave}"</c> really disables the drawn control.
        /// </summary>
        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);

            if (Mirroring != null && Mirroring == e.Property.Name)
                return;

            if (e.Property == IsEnabledProperty && this is View view)
            {
                // A disabled parent reads as disabled on every element under it in WPF. DrawnUI's own IsEnabled
                // already covers the children, so only the value set on this element goes to the engine.
                if (!(bool)e.NewValue && DependencyPropertyHelper.GetValueSource(this, e.Property).IsCoerced)
                    return;

                (WpfTouched ??= new HashSet<string>(StringComparer.Ordinal)).Add(nameof(View.IsEnabled));
                var outer = Mirroring;
                Mirroring = nameof(View.IsEnabled);
                try
                {
                    view.IsEnabled = (bool)e.NewValue;
                }
                finally
                {
                    Mirroring = outer;
                }
            }
            else if (e.Property == TagProperty && this is SkiaControl control)
            {
                var outer = Mirroring;
                Mirroring = nameof(Tag);
                try
                {
                    control.Tag = e.NewValue as string ?? e.NewValue?.ToString();
                }
                finally
                {
                    Mirroring = outer;
                }
            }
            else if (e.Property.OwnerType == typeof(System.Windows.Controls.Grid))
            {
                // Grid.Column="1" as in a WPF Grid
                if (e.Property == System.Windows.Controls.Grid.ColumnProperty)
                    Grid.SetColumn(this, (int)e.NewValue);
                else if (e.Property == System.Windows.Controls.Grid.RowProperty)
                    Grid.SetRow(this, (int)e.NewValue);
                else if (e.Property == System.Windows.Controls.Grid.ColumnSpanProperty)
                    Grid.SetColumnSpan(this, (int)e.NewValue);
                else if (e.Property == System.Windows.Controls.Grid.RowSpanProperty)
                    Grid.SetRowSpan(this, (int)e.NewValue);
            }
        }

        private void OnBindablePropertyChangedForMirror(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == null)
                return;

            if (e.PropertyName == nameof(Parent))
            {
                FollowParent();
                return;
            }

            var isContext = e.PropertyName == nameof(BindingContext);
            if (isContext ? _syncingContext : Mirroring == e.PropertyName)
                return;

            if (!isContext && (WpfTouched == null || !WpfTouched.Contains(e.PropertyName)))
                return;

            // Only mirror back when the write already happened on the UI thread. An off-thread engine
            // write must never touch a DependencyObject, and that restriction is the whole reason the
            // dictionary stays the source of truth.
            if (!CheckAccess())
                return;

            if (isContext)
            {
                // In the WPF tree this element inherits the same context from its parent. A value of its own, set
                // while WPF is still on its way down with the new context, would keep bindings that wait for one
                // from hearing about it.
                if (((FrameworkContentElement)this).Parent is { } parent
                    && ReferenceEquals(parent.GetValue(DataContextProperty), BindingContext)
                    && ReadLocalValue(DataContextProperty) == DependencyProperty.UnsetValue)
                    return;

                _syncingContext = true;
                try
                {
                    DataContext = BindingContext;
                }
                finally
                {
                    _syncingContext = false;
                }

                return;
            }

            if (e.PropertyName == nameof(View.IsEnabled) && this is View view)
            {
                var outer = Mirroring;
                Mirroring = nameof(View.IsEnabled);
                try
                {
                    SetCurrentValue(IsEnabledProperty, view.IsEnabled);
                }
                finally
                {
                    Mirroring = outer;
                }

                return;
            }

            WpfPropertyMirror.PushToWpf(this, e.PropertyName);
        }
    }
}

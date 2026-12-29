using WpfContent = System.Windows.Markup.ContentPropertyAttribute;

// What is written directly inside the element in XAML goes to the same property as on MAUI. Shared code marks these
// classes with DrawnUI's own ContentProperty attribute, which WPF does not read, so it is repeated here for WPF.

namespace DrawnUi.Draw
{
    [WpfContent(nameof(Content))]
    public partial class SkiaScroll;

    [WpfContent(nameof(Content))]
    public partial class ContentLayout;

    // The markup compiler does not take an IList<T> for a list, so these two expose the same list under its real type,
    // as SkiaControl.ChildrenXaml does.

    [WpfContent(nameof(SpansXaml))]
    public partial class SkiaLabel
    {
        /// <summary>The label's <see cref="Spans"/> under a concrete collection type, for the XAML compiler.</summary>
        public SpanCollection SpansXaml => _spans;
    }

    [WpfContent(nameof(SvgString))]
    public partial class SkiaSvg;

    [WpfContent(nameof(ShadowsXaml))]
    public partial class ChainDropShadowsEffect
    {
        /// <summary>The effect's <see cref="Shadows"/> under a concrete collection type, for the XAML compiler.</summary>
        public Infrastructure.Xaml.SkiaShadowsCollection ShadowsXaml
        {
            get
            {
                if (Shadows is Infrastructure.Xaml.SkiaShadowsCollection typed)
                    return typed;

                var created = new Infrastructure.Xaml.SkiaShadowsCollection();
                foreach (var shadow in Shadows ?? [])
                    created.Add(shadow);

                Shadows = created;
                return created;
            }
        }
    }
}

namespace DrawnUi.Controls
{
    [WpfContent(nameof(Content))]
    public partial class SkiaDrawer;

    [WpfContent(nameof(ItemTemplate))]
    public partial class SkiaSpinner;

    [WpfContent(nameof(ItemTemplate))]
    public partial class SkiaWheelPicker;
}

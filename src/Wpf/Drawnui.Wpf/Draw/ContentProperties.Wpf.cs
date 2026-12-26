using WpfContent = System.Windows.Markup.ContentPropertyAttribute;

// What is written directly inside the element in XAML goes to the same property as on MAUI. Shared code marks these
// classes with DrawnUI's own ContentProperty attribute, which WPF does not read, so it is repeated here for WPF.

namespace DrawnUi.Draw
{
    [WpfContent(nameof(Content))]
    public partial class SkiaScroll;

    [WpfContent(nameof(Content))]
    public partial class ContentLayout;

    [WpfContent(nameof(Spans))]
    public partial class SkiaLabel;

    [WpfContent(nameof(SvgString))]
    public partial class SkiaSvg;

    [WpfContent(nameof(Shadows))]
    public partial class ChainDropShadowsEffect;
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

using System.Windows.Threading;

namespace DrawnUi.Draw;

/// <summary>
/// Makes cells from a <c>&lt;DataTemplate&gt;</c> written in WPF XAML, which is WPF's own
/// <see cref="System.Windows.DataTemplate"/>. Bindings inside such a cell belong to the thread that made it, so
/// these cells are made, bound and measured on the UI thread, between frames when they are prepared ahead.
/// A template set in C# keeps using background threads.
/// </summary>
internal sealed class WpfDataTemplate : DataTemplate
{
    readonly Dispatcher _dispatcher;

    /// <summary>The elements XAML makes right now on this thread belong to a cell.</summary>
    [ThreadStatic]
    internal static bool MakingCell;

    public WpfDataTemplate(System.Windows.DataTemplate template)
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        CreateContent = () =>
        {
            if (!_dispatcher.CheckAccess())
                throw new InvalidOperationException("A cell of a WPF DataTemplate has to be made on the UI thread.");

            MakingCell = true;
            try
            {
                return template.LoadContent() as SkiaControl
                       ?? throw new InvalidOperationException("The DataTemplate of a DrawnUI layout has to hold a drawn control.");
            }
            finally
            {
                MakingCell = false;
            }
        };
    }

    internal override bool NeedsUiThread => true;

    /// <summary>Runs work on cells between two frames.</summary>
    internal override Task Run(Action work, CancellationToken token)
        => _dispatcher.InvokeAsync(work, DispatcherPriority.Background, token).Task;

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<System.Windows.DataTemplate, WpfDataTemplate> Known = new();

    /// <summary>The template as DrawnUI takes it, the same one every time.</summary>
    public static WpfDataTemplate For(System.Windows.DataTemplate template) => Known.GetValue(template, x => new WpfDataTemplate(x));
}

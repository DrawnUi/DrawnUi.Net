namespace DrawnUi.Draw
{
    public class DataTemplate
    {
        public DataTemplate()
        {
        }

        public DataTemplate(Func<object> createContent)
        {
            CreateContent = createContent;
        }

        public Func<object> CreateContent { get; set; }

        /// <summary>
        /// True when the cells of this template may be made, bound and measured on the UI thread only: templates
        /// written in the XAML of WPF or WinUI.
        /// </summary>
        internal virtual bool NeedsUiThread => false;

        /// <summary>Runs work on this template's cells: on a pool thread, or between two frames of the UI thread.</summary>
        internal virtual Task Run(Action work, CancellationToken token) => Task.Run(work, token);
    }
}
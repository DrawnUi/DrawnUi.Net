namespace DrawnUi.Views
{
    public partial class DrawnView
    {
        /// <summary>
        /// The app's lights on this canvas (<see cref="SetLights"/>), empty by default. 3D controls with
        /// <c>UseAppLights</c> follow them. Same as DrawnUI for Rust's <c>Cx::set_lights</c>.
        /// </summary>
        public IReadOnlyList<Light> Lights { get; private set; } = Array.Empty<Light>();

        /// <summary>Raised after <see cref="SetLights"/> changed the lights.</summary>
        public event EventHandler LightsChanged;

        /// <summary>Counts the changes of <see cref="Lights"/>: a control keeps the number it drew with.</summary>
        public long LightsRevision { get; private set; }

        /// <summary>Sets the app's lights on this canvas; the same lights again change nothing.</summary>
        public void SetLights(IReadOnlyList<Light> lights)
        {
            lights ??= Array.Empty<Light>();
            if (lights.SequenceEqual(Lights))
                return;
            Lights = lights.ToArray();
            LightsRevision++;
            LightsChanged?.Invoke(this, EventArgs.Empty);
            Update();
        }
    }
}

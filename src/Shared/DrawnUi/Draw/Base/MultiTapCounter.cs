namespace DrawnUi.Draw
{
    /// <summary>
    /// Counts taps that follow each other quickly, close together and on the same item of a recycled cell.
    /// </summary>
    internal sealed class MultiTapCounter
    {
        /// <summary>How far apart two taps of one series may land.</summary>
        private const float MaxDistancePoints = 40;

        private int _count;
        private DateTime _lastTime;
        private float _lastX;
        private float _lastY;
        private WeakReference<object> _item;

        /// <summary>
        /// Adds a tap and returns true when it completes a series, the next tap starts a new one.
        /// </summary>
        /// <param name="control">The tapped control</param>
        /// <param name="args">The tap</param>
        /// <param name="numberOfTaps">Taps in a series</param>
        /// <param name="maxGapMs">Longest pause between two taps, negative for the app-wide default</param>
        public bool Add(SkiaControl control, SkiaGesturesParameters args, int numberOfTaps, int maxGapMs)
        {
            var tap = args.Event;
            var item = control.BindingContext;
            var gap = maxGapMs < 0 ? TouchEffect.MultiTapGapMsDefault : maxGapMs;

            object lastItem = null;
            _item?.TryGetTarget(out lastItem);

            var dx = tap.Location.X - _lastX;
            var dy = tap.Location.Y - _lastY;
            var distance = MaxDistancePoints * tap.Scale;

            var follows = _count > 0
                          && (tap.Timestamp - _lastTime).TotalMilliseconds <= gap
                          && dx * dx + dy * dy <= distance * distance
                          && ReferenceEquals(item, lastItem);

            _count = follows ? _count + 1 : 1;
            _lastTime = tap.Timestamp;
            _lastX = tap.Location.X;
            _lastY = tap.Location.Y;
            _item = item == null ? null : new WeakReference<object>(item);

            if (_count < numberOfTaps)
                return false;

            _count = 0;
            return true;
        }
    }
}

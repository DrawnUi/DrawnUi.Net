namespace DrawnUi.Views;

/// <summary>
/// The frame timestamp animations advance by on the heads paced by a composition tick (WPF, WinUI). The tick lands a
/// couple of ms early or late around the vsync while the frame is shown at the vsync itself, so sampling the wall clock
/// at the tick puts that jitter into every animated position. The clock advances by the tick's <c>RenderingTime</c> step
/// (the presentation time, one vsync per frame), bounded to the wall-clock step: the estimate sometimes leaps a whole
/// extra frame while the ticks keep their cadence, and an animation must not move two frames in one displayed frame.
/// Real stalls are still followed because the wall clock moved too. Values stay comparable with
/// <see cref="Super.GetCurrentTimeNanos"/>.
/// </summary>
internal sealed class CompositionFrameClock
{
    private long _frameNanos;
    private long _wallNanos;
    private TimeSpan _renderingTime;

    /// <summary>The time of the frame drawn in this tick; null = the tick carries no rendering time.</summary>
    public long Next(TimeSpan? renderingTime)
    {
        var now = Super.GetCurrentTimeNanos();
        if (renderingTime is not { } time || _frameNanos == 0)
        {
            _frameNanos = now;
            _wallNanos = now;
            _renderingTime = renderingTime ?? _renderingTime;
            return now;
        }

        const long slack = 4_000_000; // 4 ms either side of the wall-clock step
        var wallStep = now - _wallNanos;
        var renderStep = (time - _renderingTime).Ticks * 100;
        var step = Math.Clamp(renderStep, Math.Max(1, wallStep - slack), wallStep + slack);

        _wallNanos = now;
        _renderingTime = time;
        _frameNanos += step;
        return _frameNanos;
    }
}

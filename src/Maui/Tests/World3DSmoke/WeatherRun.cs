using System.Diagnostics;
using DrawnUi.Add3d;

/// <summary>
/// Runs WeatherScene from dry to rain to night and logs the longest time between two frames around each change.
/// With prepare the change waits for IsStateReady; without it the change is made at once, for comparison.
/// </summary>
sealed class WeatherRun(bool prepare, Action<string> log)
{
    const int Settle = 150;

    readonly List<double> _times = [];
    PreparedState3D _next;
    long _last, _asked;
    int _state, _frame;
    bool _changed, _done;

    public void Frame(SkiaWorld3D scene, float seconds)
    {
        var now = Stopwatch.GetTimestamp();
        if (_last != 0)
            _times.Add(Stopwatch.GetElapsedTime(_last, now).TotalMilliseconds);
        _last = now;

        // at the end everything stands still: pictures of two runs can be compared pixel by pixel
        if (_done)
            scene.SimulationTime = seconds = 10;

        WeatherScene.Place(scene.Transforms, seconds);
        WeatherScene.Tick(scene.World!, _state, seconds);

        var final = _state == WeatherScene.Names.Length - 1;
        _frame++;
        if (_frame == Settle)
        {
            Report(_changed ? "after the change to" : "resting in");
            if (final)
            {
                _done = true;
                log($"done {scene.World!.Stats} size={scene.DrawingRect}");
                return;
            }

            _asked = now;
            if (prepare)
                _next = scene.PrepareState(world => WeatherScene.Apply(world, _state + 1));
        }

        if (_frame < Settle || final || !scene.IsStateReady(_next))
            return;

        if (_next != null)
        {
            log($"{WeatherScene.Names[_state + 1]} ready after {Stopwatch.GetElapsedTime(_asked, now).TotalMilliseconds:F0} ms");
            Report("while preparing in");
            _next.Dispose();
            _next = null;
        }

        _state++;
        WeatherScene.Apply(scene.World!, _state);
        _changed = true;
        _frame = 0;
    }

    void Report(string what)
    {
        if (_times.Count == 0)
            return;

        var sorted = _times.Order().ToArray();
        log($"{what} {WeatherScene.Names[_state]}: frames={sorted.Length} median={sorted[sorted.Length / 2]:F1} longest={sorted[^1]:F1} ms");
        _times.Clear();
    }
}

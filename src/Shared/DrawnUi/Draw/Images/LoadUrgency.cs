namespace DrawnUi.Draw;

/// <summary>
/// How urgent one picture load is. A request that joins a running load with a higher priority raises it, and the
/// line the load waits in (the manager's queue, then the network slots) moves it forward: a visible picture never
/// waits behind preloads of the same picture's priority.
/// </summary>
internal sealed class LoadUrgency
{
    readonly object _gate = new();
    LoadPriority _priority;
    Action<LoadPriority> _raised;

    public LoadUrgency(LoadPriority priority)
    {
        _priority = priority;
    }

    public LoadPriority Priority
    {
        get
        {
            lock (_gate)
                return _priority;
        }
    }

    /// <summary>Raises the load to <paramref name="priority"/> when it is higher, and moves it in its line.</summary>
    public void Raise(LoadPriority priority)
    {
        Action<LoadPriority> raised;
        lock (_gate)
        {
            if (priority <= _priority)
                return;
            _priority = priority;
            raised = _raised;
        }

        raised?.Invoke(priority);
    }

    /// <summary>
    /// Sets who moves the load when it is raised (the line it waits in now, null once it left the line) and returns
    /// its priority at that moment, so no raise is lost in between.
    /// </summary>
    public LoadPriority Follow(Action<LoadPriority> raised)
    {
        lock (_gate)
        {
            _raised = raised;
            return _priority;
        }
    }
}

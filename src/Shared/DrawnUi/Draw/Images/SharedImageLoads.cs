using System.Threading;
using SkiaSharp;

namespace DrawnUi.Draw;

/// <summary>
/// One load per picture, shared by every request waiting for it. The load runs with a token of its own: it is
/// aborted only when the last request that can let it go (a SkiaImage that got another source or was recycled)
/// has let it go, so its network slot goes to the next picture at once, while a request that still wants the
/// picture keeps it loading. A preload, or a request without a cancel token, keeps the load to the end. A load
/// that was let go is forgotten: asking for the picture again starts a new one.
/// </summary>
internal sealed class SharedImageLoads
{
    sealed class Load
    {
        public readonly CancellationTokenSource Abort = new();
        public readonly TaskCompletionSource<SKBitmap> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Waiting;
        public bool Kept;
    }

    readonly Dictionary<string, Load> _loads = new(StringComparer.OrdinalIgnoreCase);
    readonly object _gate = new();

    /// <summary>
    /// Waits for the picture under <paramref name="key"/>, starting its load with <paramref name="start"/> when none
    /// runs. <paramref name="start"/> receives the load's own token and must not cache a result after it was cancelled.
    /// </summary>
    public async Task<SKBitmap> Join(string key, Func<CancellationTokenSource, Task<SKBitmap>> start,
        CancellationToken wanted, bool keep)
    {
        Load load;
        bool created = false;
        lock (_gate)
        {
            if (!_loads.TryGetValue(key, out load))
            {
                load = new Load();
                _loads[key] = load;
                created = true;
            }

            load.Waiting++;
            if (keep || !wanted.CanBeCanceled)
                load.Kept = true;
        }

        if (created)
            _ = Run(key, load, start);

        try
        {
            return await load.Result.Task.WaitAsync(wanted);
        }
        catch (OperationCanceledException) when (wanted.IsCancellationRequested)
        {
            LetGo(key, load);
            throw;
        }
    }

    /// <summary>Forgets every load (the cache was cleared); running ones finish for their requests.</summary>
    public void Clear()
    {
        lock (_gate)
            _loads.Clear();
    }

    async Task Run(string key, Load load, Func<CancellationTokenSource, Task<SKBitmap>> start)
    {
        try
        {
            var bitmap = await start(load.Abort);
            if (load.Abort.IsCancellationRequested)
                load.Result.TrySetCanceled();
            else
                load.Result.TrySetResult(bitmap);
        }
        catch (OperationCanceledException)
        {
            load.Result.TrySetCanceled();
        }
        catch (Exception e)
        {
            load.Result.TrySetException(e);
        }
        finally
        {
            Forget(key, load);
        }
    }

    void LetGo(string key, Load load)
    {
        bool abort;
        lock (_gate)
        {
            load.Waiting--;
            abort = load.Waiting <= 0 && !load.Kept && !load.Result.Task.IsCompleted;
            if (abort && _loads.TryGetValue(key, out var current) && current == load)
                _loads.Remove(key);
        }

        if (abort)
            load.Abort.Cancel(); // outside the gate: cancelling runs the download's and the slot queue's callbacks
    }

    void Forget(string key, Load load)
    {
        lock (_gate)
        {
            if (_loads.TryGetValue(key, out var current) && current == load)
                _loads.Remove(key);
        }
    }
}

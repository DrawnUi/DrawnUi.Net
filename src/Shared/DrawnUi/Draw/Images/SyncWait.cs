namespace DrawnUi.Draw;

/// <summary>Waits on the calling thread for work that is async only by its signature.</summary>
internal static class SyncWait
{
    /// <summary>
    /// The awaits inside the work do not come back to the calling thread, so a main thread waiting here never waits
    /// for itself.
    /// </summary>
    public static T For<T>(Func<Task<T>> work)
    {
        var context = SynchronizationContext.Current;
        if (context != null)
            SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            return work().GetAwaiter().GetResult();
        }
        finally
        {
            if (context != null)
                SynchronizationContext.SetSynchronizationContext(context);
        }
    }
}

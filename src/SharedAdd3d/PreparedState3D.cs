#if OPENTK || BROWSER || WPF || WINUI || WINDOWS || WORLD3D_METAL || ANDROID || ADD3D_TESTS
#nullable enable
namespace DrawnUi.Add3d;

/// <summary>
/// A coming state of a World3D scene, made with <c>PrepareState</c> of SkiaWorld3D or World3DGl. Ask <c>IsStateReady</c>
/// about it and dispose it once the change is made. Disposing it earlier ends its preparation; what is ready stays.
/// </summary>
public sealed class PreparedState3D : IDisposable
{
    World3DGl? _world;

    internal ulong Id { get; }

    internal PreparedState3D(World3DGl world, ulong id)
    {
        _world = world;
        Id = id;
    }

    internal bool BelongsTo(World3DGl world) => _world == world;

    /// <summary>Any thread.</summary>
    public void Dispose()
    {
        Interlocked.Exchange(ref _world, null)?.Free(this);
    }
}
#endif

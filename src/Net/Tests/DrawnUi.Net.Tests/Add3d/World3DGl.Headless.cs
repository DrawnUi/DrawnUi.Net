using System.Numerics;
using SkiaSharp;

namespace DrawnUi.Add3d;

// What SkiaWorld3D needs of SharedAdd3d/World3DGl.cs, without the native library: the tests script it.

[Flags]
public enum WorldFeatures3D : uint
{
    None = 0,
}

public readonly record struct AdaptiveTiming3D(float DownshiftMs, float UpshiftMs)
{
    internal void Validate()
    {
    }
}

public readonly record struct ScreenReflections3D(int Steps, float Distance = 25f, float Thickness = .35f)
{
    public ScreenReflections3D() : this(24)
    {
    }
}

public readonly record struct Density3D(float PixelsPerPoint, int PixelBudget);

public readonly record struct WorldShaderWarmup(int Ready, int Total, bool Parallel, bool Complete);

public sealed class World3DGl : IDisposable
{
    /// <summary>Throws what the test asks for when a world is created.</summary>
    public static Exception? CreateError;

    /// <summary>The native frame refuses, as after a driver failure.</summary>
    public static bool FrameFails;

    /// <summary>The native warm-up refuses.</summary>
    public static bool WarmupFails;

    public static int Created, Frames, Disposed;

    /// <summary>The edge smoothing the last frame was asked for.</summary>
    public static (bool Msaa, bool? Smaa) Edges;

    public World3DGl(GRContext context)
    {
        Created++;
        if (CreateError != null)
            throw CreateError;
    }

    public int Count { get; private set; }
    public void InitializeTransforms(Span<Matrix4x4> transforms) => transforms.Fill(Matrix4x4.Identity);

    public WorldFeatures3D DisabledFeatures { get; set; }

    public float? MirrorY { get; set; }

    public int MirrorDivisor { get; set; } = 3;

    public float? VisibilityDistance { get; set; }

    public float? OrthoHeight { get; set; }

    public int? ShadowSamples { get; set; }

    public int MsaaSamples { get; set; }

    public bool? Smaa { get; set; }

    public float Sharpen { get; set; }

    public ScreenReflections3D ScreenReflectionSettings { get; set; } = new();

    public bool IsSkyBusy => false;

    public bool SpecializedShaders { get; set; }

    public AdaptiveTiming3D AdaptiveTiming { get; set; }

    public static void Reset()
    {
        CreateError = null;
        FrameFails = WarmupFails = false;
        StatesReady = false;
        Created = Frames = Disposed = StatesFreed = 0;
    }

    public void Add() => Count++;

    public float SampleResolution(float hz, float ms, float minimum, float maximum) => maximum;

    public float SampleDensityResolution(float hz, float ms, int width, int height, float scale, Density3D density, float minimum, float maximum) => maximum;

    public WorldShaderWarmup PollShaderWarmup(int width, int height, in Camera3D camera, ReadOnlySpan<Matrix4x4> transforms, float seconds, bool msaa, bool screenReflections) =>
        WarmupFails ? throw new World3DDeviceException("warm-up failed") : new(1, 1, false, true);

    public void CancelShaderWarmup()
    {
    }

    /// <summary>The checks of the real one, in its order.</summary>
    public SKImage? Render(int width, int height, in Camera3D camera, ReadOnlySpan<Matrix4x4> transforms, float seconds, bool msaa, bool screenReflections)
    {
        if (transforms.Length != Count || Count == 0)
            throw new ArgumentException("Provide one matrix per copy.");

        World3DChecks.Camera(camera, seconds);
        Edges = (msaa, Smaa);
        Frames++;
        if (FrameFails || transforms.ToArray().Any(m => !float.IsFinite(m.M11)))
        {
            World3DChecks.Transforms(transforms);
            throw new World3DDeviceException("frame failed");
        }

        return null;
    }

    /// <summary>What the native side answers for a state being prepared.</summary>
    public static bool StatesReady;

    public static int StatesFreed;

    public (bool Msaa, bool ScreenReflections) StateArguments;

    public PreparedState3D PrepareState(Action<World3DGl> change, bool msaa, bool screenReflections)
    {
        change(this);
        StateArguments = (msaa, screenReflections);
        return new(this, 1);
    }

    public bool IsStateReady(PreparedState3D state) => !state.BelongsTo(this) || StatesReady;

    internal void Free(PreparedState3D state) => StatesFreed++;

    internal void Abandon() => Disposed++;

    public void Dispose() => Disposed++;
}

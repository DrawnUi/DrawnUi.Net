#if MACOS || WORLD3D_METAL
#define WORLD_METAL
#endif

#if OPENTK || BROWSER || WPF || WINUI || WINDOWS || WORLD_METAL || ANDROID
#nullable enable
namespace DrawnUi.Add3d;

/// <summary>An animation of an imported file and its length.</summary>
public readonly record struct Clip3D(string Name, float Seconds);

/// <summary>Plays the clips of one imported model, every copy has its own. Clips are numbered as in
/// ImportedModel3D.Clips. Nothing plays until asked; call World3DGl.AdvanceAnimations once per frame.
/// While a clip plays or is held it places the nodes it moves, Transforms place all others.
/// Use on the render thread.</summary>
public sealed unsafe class Animator3D
{
    enum Op : uint
    {
        Read,
        Play,
        PlayOnce,
        Hold,
        Stop,
        Blend,
        Speed,
        Crossfade,
        Playing,
        Time,
        TakeEnded,
    }

    readonly World3DGl _world;
    readonly uint _id;
    readonly IReadOnlyList<Clip3D> _clips;

    internal Animator3D(World3DGl world, uint id, IReadOnlyList<Clip3D> clips)
    {
        _world = world;
        _id = id;
        _clips = clips;
    }

    /// <summary>The number of the clip with this name, or null.</summary>
    public int? Clip(string name)
    {
        for (int i = 0; i < _clips.Count; i++)
        {
            if (_clips[i].Name == name)
                return i;
        }

        return null;
    }

    /// <summary>Play in a loop, blending from what plays now (see SetCrossfade).</summary>
    public void Play(int clip) => Run(Op.Play, clip);

    /// <summary>Play once, then go back to the loop that played before.</summary>
    public void PlayOnce(int clip) => Run(Op.PlayOnce, clip);

    /// <summary>Play once and stay on the last frame.</summary>
    public void Hold(int clip) => Run(Op.Hold, clip);

    /// <summary>Stop: Transforms place the nodes again.</summary>
    public void Stop() => Run(Op.Stop);

    /// <summary>Mix a second, looping clip over the playing one: 0 = only the playing one, 1 = only
    /// this one, between them a blend (walk and run by speed).</summary>
    public void Blend(int clip, float weight) => Run(Op.Blend, clip, weight);

    /// <summary>Seconds a new clip takes to blend in; 0.25 at first, 0 = at once.</summary>
    public void SetCrossfade(float seconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(seconds);
        Run(Op.Crossfade, value: seconds);
    }

    /// <summary>1 = as the file has it, 2 = twice as fast.</summary>
    public float Speed
    {
        get => Run(Op.Read)[3];
        set => Run(Op.Speed, value: value);
    }

    /// <summary>Set false to hold the pose, true to go on from it. Reads false when nothing moves.</summary>
    public bool IsPlaying
    {
        get => Run(Op.Read)[2] != 0;
        set => Run(Op.Playing, value: value ? 1 : 0);
    }

    /// <summary>The clip that plays, and its time in seconds; null when none does.</summary>
    public (int Clip, float Seconds)? Playing
    {
        get
        {
            var state = Run(Op.Read);
            return state[0] < 0 ? null : ((int)state[0], state[1]);
        }
    }

    /// <summary>Move the playing clip to this time; shown in the next frame, paused or not.</summary>
    public void SetTime(float seconds) => Run(Op.Time, value: seconds);

    /// <summary>The PlayOnce or Hold clip that ended since the last call, or null.</summary>
    public int? TakeEnded()
    {
        float ended = Run(Op.TakeEnded)[4];
        return ended < 0 ? null : (int)ended;
    }

    State Run(Op op, int clip = 0, float value = 0)
    {
        if ((uint)clip >= (uint)_clips.Count)
            throw new ArgumentOutOfRangeException(nameof(clip));

        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value));

        return _world.RunAnimator(_id, (uint)op, (uint)clip, value);
    }

    [System.Runtime.CompilerServices.InlineArray(5)]
    internal struct State
    {
        float _first;
    }
}
#endif

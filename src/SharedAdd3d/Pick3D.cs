using System.Numerics;

namespace DrawnUi.Add3d;

/// <summary>What a pointer event asks of the surfaces under it.</summary>
internal enum PickKind
{
    /// <summary>A tap, for Tapped3D.</summary>
    Tap,
    /// <summary>The pointer went down: iMouse xy and zw there.</summary>
    Press,
    /// <summary>The pointer moved while down: iMouse xy there.</summary>
    Move,
    /// <summary>The pointer went up: iMouse zw back to 0 (no position).</summary>
    Release,
}

/// <summary>A point to pick on the GPU after the frame, in pixels of the control's frame.</summary>
internal readonly record struct PickRequest(float X, float Y, PickKind Kind);

/// <summary>
/// What the GPU found under a pick: the item (its index in the draw), its node and primitive, and the surface there
/// (world point, normal facing the viewer, texture coordinate).
/// </summary>
internal readonly record struct Picked(int Item, int Node, int Primitive, Vector3 Point, Vector3 Normal, Vector2 Uv)
{
    /// <summary>
    /// The two pixels a pick pass wrote (see the fragment shader's pick block): the first pixel's signed id names the
    /// surface, then the texture coordinate and the normal's x; the second the point and the normal's y. Null = nothing there.
    /// </summary>
    public static Picked? From(List<(int Item, int Node, int Primitive)> surfaces, ReadOnlySpan<float> read)
    {
        float id = read[0], u = read[1], v = read[2], nx = read[3], x = read[4], y = read[5], z = read[6], ny = read[7];
        var n = (int)MathF.Round(MathF.Abs(id)) - 1;
        if (n < 0 || n >= surfaces.Count)
            return null;
        var nz = MathF.Sqrt(MathF.Max(0, 1 - nx * nx - ny * ny)) * MathF.Sign(id);
        var (item, node, primitive) = surfaces[n];
        return new Picked(item, node, primitive, new Vector3(x, y, z), new Vector3(nx, ny, nz), new Vector2(u, v));
    }
}

/// <summary>
/// After a draw: whether it took the pick asked for (null = this renderer does not pick: the CPU answers; false = busy
/// with an earlier one, ask again), and the picks answered since (Cpu = the CPU has to answer it).
/// </summary>
internal sealed class PickReport
{
    public bool? Taken;
    public readonly List<(PickRequest Request, bool Cpu, Picked? Found)> Answered = new();

    public void Clear()
    {
        Taken = null;
        Answered.Clear();
    }
}

/// <summary>
/// Picks of one control, <typeparamref name="T"/> its hit (ModelHit, SceneHit): taps for the app and the press, drag and
/// release that slots read as iMouse. Where a movement slot moves the surfaces and the control draws on a GPU, the GPU
/// picks them where it drew them, one at a time, read back without waiting; elsewhere the CPU ray answers at once.
/// Answers are kept in the order asked, so a release never comes before the press it ends. Same as DrawnUI for Rust.
/// </summary>
internal sealed class Picker<T> where T : class
{
    /// <summary>Waiting for the GPU: kind and place as a share of the control's width and height.</summary>
    readonly LinkedList<(PickKind Kind, float Fx, float Fy)> _queue = new();
    /// <summary>Taken by the GPU, not answered yet.</summary>
    int _inFlight;
    /// <summary>Answered, in order, for the control's next frame.</summary>
    readonly List<(PickKind Kind, T Hit)> _done = new();

    /// <summary>Something asked is not handed to the control yet: it wants frames.</summary>
    public bool Busy => _queue.Count > 0 || _inFlight > 0 || _done.Count > 0;

    /// <summary>Asked of the GPU (after the next frame). A move replaces a move still waiting.</summary>
    public void Ask(PickKind kind, float fx, float fy)
    {
        if (kind == PickKind.Move && _queue.Last is { } last && last.Value.Kind == PickKind.Move)
        {
            last.Value = (kind, fx, fy);
            return;
        }
        _queue.AddLast((kind, fx, fy));
    }

    /// <summary>Answered now (the CPU ray), after whatever is still waiting.</summary>
    public void Answer(PickKind kind, T hit, float fx, float fy)
    {
        if (_queue.Count == 0 && _inFlight == 0)
            _done.Add((kind, hit));
        else
            // Behind GPU picks: in turn, answered by the CPU then (AfterDraw).
            _queue.AddLast((kind, fx, fy));
    }

    /// <summary>
    /// Before a draw: the pick for the GPU, at <paramref name="w"/> x <paramref name="h"/> pixels. A release at the front
    /// is answered here once nothing before it is still in flight.
    /// </summary>
    public PickRequest? Next(float w, float h)
    {
        while (_queue.First is { } first && first.Value.Kind == PickKind.Release && _inFlight == 0)
        {
            _queue.RemoveFirst();
            _done.Add((PickKind.Release, null));
        }
        if (_queue.First is not { } next || next.Value.Kind == PickKind.Release)
            return null;
        return new PickRequest(next.Value.Fx * w, next.Value.Fy * h, next.Value.Kind);
    }

    /// <summary>
    /// After the draw: what the GPU took (<paramref name="asked"/>: Next gave a pick) and what it answered;
    /// <paramref name="found"/> makes the control's hit of a GPU pick, <paramref name="cpu"/> answers at a share of the size.
    /// </summary>
    public void AfterDraw(bool asked, PickReport report, float w, float h, Func<Picked, T> found, Func<float, float, T> cpu)
    {
        if (asked)
        {
            switch (report.Taken)
            {
                case true:
                    _queue.RemoveFirst();
                    _inFlight++;
                    break;
                case false:
                    break;
                // This GPU does not pick: the CPU answers everything waiting.
                case null:
                    foreach (var (kind, fx, fy) in _queue)
                        _done.Add((kind, kind == PickKind.Release ? null : cpu(fx, fy)));
                    _queue.Clear();
                    break;
            }
        }
        foreach (var (request, onCpu, picked) in report.Answered)
        {
            _inFlight = Math.Max(0, _inFlight - 1);
            var hit = onCpu ? cpu(request.X / w, request.Y / h) : picked is { } p ? found(p) : null;
            _done.Add((request.Kind, hit));
        }
        report.Clear();
    }

    /// <summary>The answers since the last call, in order (the list is reused: read it before the next draw).</summary>
    public List<(PickKind Kind, T Hit)> Take()
    {
        _taken.Clear();
        _taken.AddRange(_done);
        _done.Clear();
        return _taken;
    }

    readonly List<(PickKind Kind, T Hit)> _taken = new();
}

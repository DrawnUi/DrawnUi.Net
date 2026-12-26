#nullable disable
using System.Numerics;

namespace DrawnUi.Add3d;

// Objects placed in 3D: a free camera, a transform per object and objects attached to other objects (or to a node of
// one, a strap to a watch case). Same names and rules as DrawnUI for Rust's SkiaScene3D.
public partial class SkiaScene3D
{
    Camera3D? _camera;
    NodeTransform[] _anchorLocals = Array.Empty<NodeTransform>();
    Matrix4x4[] _anchorWorld = Array.Empty<Matrix4x4>();

    /// <summary>
    /// A camera the app places, in world units (y up, as in glTF). Null (the default) = the straight-on view of the
    /// field in points. Objects keep their transforms when it changes.
    /// </summary>
    public Camera3D? Camera
    {
        get => _camera;
        set
        {
            if (_camera == value)
                return;
            _camera = value;
            Update();
        }
    }

    /// <summary>Places an object made of <paramref name="model"/> in world units at <paramref name="position"/>, with its authored origin. False when there is no such model.</summary>
    public bool AddXyz(string name, string model, Vector3 position)
    {
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z) || !Add(name, model, 0, 0, 1))
            return false;
        return SetTransform(name, position, Vector3.Zero, Vector3.One);
    }

    /// <summary>
    /// An object's position, XYZ Euler rotation in degrees and scale, relative to its parent (<see cref="Attach"/>) or
    /// the world. From then on it is placed in world units, not on the field. False for an unknown object, a batch, or
    /// values that are not finite or a scale of 0.
    /// </summary>
    public bool SetTransform(string name, Vector3 position, Vector3 degrees, Vector3 scale)
    {
        if (!_byName.TryGetValue(name, out var o) || o.Batch != null || !Finite(position) || !Finite(degrees) || !Finite(scale)
            || MathF.Min(MathF.Abs(scale.X), MathF.Min(MathF.Abs(scale.Y), MathF.Abs(scale.Z))) < 1e-8f)
            return false;
        // glam's EulerRot::XYZ: R = Rx * Ry * Rz for column vectors, so Rz * Ry * Rx here (row vectors).
        var rotation = Matrix4x4.CreateRotationZ(Math3D.Radians(degrees.Z)) * Matrix4x4.CreateRotationY(Math3D.Radians(degrees.Y))
            * Matrix4x4.CreateRotationX(Math3D.Radians(degrees.X));
        var local = Matrix4x4.CreateScale(scale) * rotation * Matrix4x4.CreateTranslation(position);
        (o.Spatial ??= new Spatial3D()).Local = local;
        Update();
        return true;
    }

    /// <summary>
    /// Hangs <paramref name="child"/> under <paramref name="parent"/>: its transform is then relative to the parent's
    /// origin, or to the parent's node named <paramref name="node"/> (that node's animation moves it too). Both need a
    /// transform (<see cref="SetTransform"/>). False for unknown names or nodes, or a loop.
    /// </summary>
    public bool Attach(string child, string parent, string node = null)
    {
        if (!_byName.TryGetValue(child, out var c) || !_byName.TryGetValue(parent, out var p) || c.Spatial == null || p.Spatial == null)
            return false;
        for (var cursor = p; ;)
        {
            if (cursor == c)
                return false;
            if (cursor.Spatial?.Parent is not { } up)
                break;
            if (!_byName.TryGetValue(up, out cursor))
                return false;
        }
        var index = -1;
        if (node != null && (index = p.Model.Scene.NodeNamed(node)) < 0)
            return false;
        c.Spatial.Parent = parent;
        c.Spatial.ParentNode = index;
        Update();
        return true;
    }

    /// <summary>Takes an attached object off its parent, keeping where it is in the world. False when it is not attached.</summary>
    public bool Detach(string child)
    {
        if (!_byName.TryGetValue(child, out var c) || c.Spatial?.Parent == null)
            return false;
        c.Spatial = new Spatial3D { Local = SpatialPlacement(c) };
        Update();
        return true;
    }

    /// <summary>An object's world transform (its parents and their animated nodes included); null for an unknown object.</summary>
    public Matrix4x4? WorldTransform(string name) => _byName.TryGetValue(name, out var o) ? Placement(o) : null;

    /// <summary>
    /// The world transform of one node of an object, its animation and parents included (camera focus, labels); its
    /// translation is <see cref="Matrix4x4.Translation"/>. Null for an unknown object or node.
    /// </summary>
    public Matrix4x4? NodeWorldTransform(string name, string node)
    {
        if (!_byName.TryGetValue(name, out var o))
            return null;
        var index = o.Model.Scene.NodeNamed(node);
        if (index < 0)
            return null;
        return AnchorPose(o, index) * Placement(o);
    }

    /// <summary>
    /// Poses one node of an object over its animation: its translation and / or XYZ rotation in degrees, relative to
    /// its parent node (a lid opening, a crown pulled out). Objects attached to that node follow. Both null = the
    /// animation's own pose again. False for an unknown object or node, or values that are not finite.
    /// </summary>
    public bool SetNodePose(string name, string node, Vector3? translation, Vector3? degrees)
    {
        if (!_byName.TryGetValue(name, out var o) || translation is { } t && !Finite(t) || degrees is { } d && !Finite(d))
            return false;
        var index = o.Model.Scene.NodeNamed(node);
        if (index < 0)
            return false;
        Quaternion? rotation = degrees is { } r ? Math3D.Euler(r.X, r.Y, r.Z) : null;
        o.Offsets ??= new();
        var at = o.Offsets.FindIndex(e => e.Node == index);
        if (translation == null && degrees == null)
        {
            if (at >= 0)
                o.Offsets.RemoveAt(at);
        }
        else if (at >= 0)
            o.Offsets[at] = (index, translation, rotation);
        else
            o.Offsets.Add((index, translation, rotation));
        Update();
        return true;
    }

    static void ApplyOffsets(Object3D o, Span<NodeTransform> locals)
    {
        if (o.Offsets == null)
            return;
        foreach (var (node, t, r) in o.Offsets)
        {
            if (t is { } v)
                locals[node].T = v;
            if (r is { } q)
                locals[node].R = q;
        }
    }

    static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    /// <summary>The object's world matrix: its own transform, under its parents (and their nodes) up to the world.</summary>
    Matrix4x4 SpatialPlacement(Object3D o)
    {
        var result = o.Spatial.Local;
        var edge = o.Spatial;
        // A parent removed in between: the child stays where its own transform puts it.
        while (edge.Parent != null && _byName.TryGetValue(edge.Parent, out var parent) && parent.Spatial != null)
        {
            if (edge.ParentNode >= 0)
                result *= AnchorPose(parent, edge.ParentNode);
            result *= parent.Spatial.Local;
            edge = parent.Spatial;
        }
        return result;
    }

    /// <summary>A node's matrix in its object's model, this frame's animation included, before the object's placement.</summary>
    Matrix4x4 AnchorPose(Object3D o, int index)
    {
        var scene = o.Model.Scene;
        var n = scene.Nodes.Length;
        if (_anchorLocals.Length < n)
        {
            _anchorLocals = new NodeTransform[n];
            _anchorWorld = new Matrix4x4[n];
        }
        o.Player.Locals(scene, _anchorLocals.AsSpan(0, n));
        ApplyOffsets(o, _anchorLocals.AsSpan(0, n));
        scene.World(_anchorLocals.AsSpan(0, n), _anchorWorld.AsSpan(0, n), Matrix4x4.Identity);
        return _anchorWorld[index];
    }

    /// <summary>The objects attached to <paramref name="name"/> come off it, staying where they are.</summary>
    void DetachChildren(string name)
    {
        foreach (var o in _objects)
            if (o.Spatial?.Parent == name)
                o.Spatial = new Spatial3D { Local = SpatialPlacement(o) };
    }

    /// <summary>Visible and every object it is attached to visible: a hidden parent hides its children, as in DrawnUI for Rust.</summary>
    bool Shown(Object3D o)
    {
        for (var depth = 0; o != null && depth < 64; depth++)
        {
            if (!o.Visible)
                return false;
            o = o.Spatial?.Parent is { } up && _byName.TryGetValue(up, out var parent) ? parent : null;
        }
        return true;
    }
}

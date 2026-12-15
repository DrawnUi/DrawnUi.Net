#nullable disable
using System.Numerics;
using DrawnUi.Draw;

namespace DrawnUi.Add3d;

/// <summary>One rigid copy in layer points. The origin is the bottom centre, facing is in degrees.
/// Color replaces the base tint. Null keeps the file's tint.</summary>
public readonly record struct MeshInstance3D(float X, float Y, float Size, float Facing = 0, Color Color = null);

/// <summary>
/// A single opaque mesh repeated across a SkiaScene3D. All copies share a material and LOD.
/// Edit on the layer's UI thread. Changes to copies are uploaded together on the next render.
/// Panning changes only a draw uniform. Use normal scene objects for bones, individual picking,
/// blob shadows, transparency or motion blur.
/// </summary>
public sealed class InstancedMesh3D
{
    readonly WeakReference<SkiaScene3D> _owner;
    internal readonly MeshInstance3D[] Items;
    internal InstanceStream3D Stream;
    internal float Offset, Left, Width;

    internal InstancedMesh3D(SkiaScene3D owner, ReadOnlySpan<MeshInstance3D> items)
    {
        if (items.IsEmpty) throw new ArgumentException("Supply at least one copy.", nameof(items));
        foreach (var item in items) Validate(item);
        Items = items.ToArray();
        _owner = new(owner);
    }

    static void Validate(MeshInstance3D value)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Facing) ||
            !float.IsFinite(value.Size) || value.Size <= 0)
            throw new ArgumentOutOfRangeException(nameof(value), "Use finite coordinates and a positive height.");
    }

    public int Count => Items.Length;

    public MeshInstance3D this[int index]
    {
        get => Items[index];
        set
        {
            Validate(value);
            Items[index] = value;
            Stream = null;
            Invalidate();
        }
    }

    /// <summary>Absolute horizontal offset in points. With positive width, wrap each foot into [left, left + width).</summary>
    public void PanX(float offset, float left = 0, float width = 0)
    {
        if (!float.IsFinite(offset)) throw new ArgumentOutOfRangeException(nameof(offset));
        if (!float.IsFinite(left)) throw new ArgumentOutOfRangeException(nameof(left));
        if (!float.IsFinite(width) || width < 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (width > 0) offset %= width;
        if (Offset == offset && Left == left && Width == width) return;
        (Offset, Left, Width) = (offset, left, width);
        Invalidate();
    }

    void Invalidate()
    {
        if (_owner.TryGetTarget(out var layer) && !layer.IsDisposed) layer.Update();
    }

    // Explicit batches supply the entire model in the vertex stream. The unused draw model
    // carries the horizontal pan and wrap range. An ordinary affine model has M44 = 1.
    internal Matrix4x4 Parameters => new() { M41 = Offset, M42 = Left, M43 = Width, M44 = 0 };

    internal (Vector3 Lo, Vector3 Hi) Bounds()
    {
        var lo = Stream.Lo;
        var hi = Stream.Hi;
        lo.X = Width > 0 ? Left + Stream.MinExtent : lo.X + Offset;
        hi.X = Width > 0 ? Left + Width + Stream.MaxExtent : hi.X + Offset;
        return (lo, hi);
    }
}

// Immutable after preparation. The stream identity is the GPU cache key, also across passes.
internal sealed class InstanceStream3D
{
    public float[] Rows;
    public float Tilt, MinExtent, MaxExtent;
    public Vector3 Lo, Hi;
    public Matrix4x4 Largest;
}

public partial class SkiaScene3D
{
    /// <summary>Places a named batch of a registered rigid, single-node, single-primitive model.
    /// Replacing, hiding and removing the batch use the same name as regular objects.</summary>
    public InstancedMesh3D AddInstances(string name, string model, ReadOnlySpan<MeshInstance3D> instances)
    {
        var scene = _models.Find(m => m.Name == model)?.Scene
            ?? throw new ArgumentException("Register the model first.", nameof(model));
        if (scene.Nodes.Length != 1 || scene.Nodes[0].Mesh < 0 || scene.Nodes[0].Skin >= 0 ||
            scene.Animations.Length != 0 || scene.Meshes[scene.Nodes[0].Mesh].Length != 1)
            throw new NotSupportedException("InstancedMesh3D requires one rigid node and one primitive.");
        var material = scene.Meshes[scene.Nodes[0].Mesh][0].Material;
        if (material >= 0 && scene.Materials[material].Blend)
            throw new NotSupportedException("InstancedMesh3D requires an opaque or masked material.");
        var batch = new InstancedMesh3D(this, instances);
        Add(name, model, 0, 0, instances[0].Size);
        _byName[name].Batch = batch;
        return batch;
    }

    void PrepareInstances(Object3D o)
    {
        var batch = o.Batch;
        if (batch.Stream is { } old && old.Tilt == _tilt)
        {
            o.Pose[0] = old.Largest;
            return;
        }
        var scene = o.Model.Scene;
        var material = scene.Meshes[scene.Nodes[0].Mesh][0].Material;
        var tint = material >= 0 ? scene.Materials[material].Color : new Vector4(.8f, .8f, .8f, 1);
        var stream = new InstanceStream3D
        {
            Rows = new float[checked(batch.Count * 36)], Tilt = _tilt,
            Lo = new(float.MaxValue), Hi = new(float.MinValue)
        };
        var copy = new Object3D { Model = o.Model };
        var local = _locals.AsSpan(0, 1);
        scene.Rest(local);
        var own = local[0].ToMatrix();
        var largest = 0f;
        for (int i = 0; i < batch.Count; i++)
        {
            var p = batch.Items[i];
            (copy.X, copy.Y, copy.Size, copy.Facing) = (p.X, p.Y, p.Size, p.Facing);
            var place = Placement(copy);
            var field = FieldSpace(copy);
            Math3D.Multiply(in own, in place, out var m);
            Math3D.Multiply(in place, in field, out var ground);
            var (lo, hi) = Shadows3D.Moved(ground, scene.BoundsMin, scene.BoundsMax);
            stream.Lo = Vector3.Min(stream.Lo, lo);
            stream.Hi = Vector3.Max(stream.Hi, hi);
            stream.MinExtent = MathF.Min(stream.MinExtent, lo.X - p.X);
            stream.MaxExtent = MathF.Max(stream.MaxExtent, hi.X - p.X);
            if (p.Size > largest) { largest = p.Size; stream.Largest = m; }
            var color = p.Color == null ? tint : Math3D.Linear(p.Color);
            var row = stream.Rows.AsSpan(i * 36, 36);
            row[0] = m.M11; row[1] = m.M21; row[2] = m.M31; row[3] = m.M41;
            row[4] = m.M12; row[5] = m.M22; row[6] = m.M32; row[7] = m.M42;
            row[8] = m.M13; row[9] = m.M23; row[10] = m.M33; row[11] = m.M43;
            color.CopyTo(row.Slice(12));
            row[16] = field.M41; row[17] = field.M42; row[18] = field.M43; row[19] = 1;
            row[20] = p.X; // foot position, independent of model pivot and rotation
        }
        batch.Stream = stream;
        o.Pose[0] = stream.Largest;
    }
}

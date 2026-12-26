#nullable disable
using System.Numerics;
using DrawnUi.Draw;

namespace DrawnUi.Add3d;

/// <summary>One rigid copy in layer points. The origin is the bottom centre, facing is in degrees.
/// Color replaces the base tint. Null keeps the file's tint.</summary>
public readonly record struct MeshInstance3D(float X, float Y, float Size, float Facing = 0, Color Color = null)
{
    internal Matrix4x4? WorldMatrix { get; init; }

    /// <summary>Place copy in world units with original pivot. Use positive determinant affine transform and scene camera.</summary>
    public static MeshInstance3D World(Matrix4x4 transform, Color color = null)
    {
        float extent = MathF.Max(new Vector3(transform.M11,transform.M12,transform.M13).Length(),
            MathF.Max(new Vector3(transform.M21,transform.M22,transform.M23).Length(),
                new Vector3(transform.M31,transform.M32,transform.M33).Length()));
        float determinant = transform.GetDeterminant();
        if (!float.IsFinite(determinant) || determinant <= 0 || !float.IsFinite(extent)
            || transform.M14 != 0 || transform.M24 != 0 || transform.M34 != 0 || transform.M44 != 1
            || !float.IsFinite(transform.M41) || !float.IsFinite(transform.M42) || !float.IsFinite(transform.M43))
            throw new ArgumentException("Expected finite right-handed affine transform.", nameof(transform));
        return new(transform.M41, transform.M42, extent, 0, color) { WorldMatrix = transform };
    }
}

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
    internal bool Spatial => Items[0].WorldMatrix.HasValue;
    internal int Revision;
    internal float Offset, Left, Width;

    internal InstancedMesh3D(SkiaScene3D owner, ReadOnlySpan<MeshInstance3D> items)
    {
        if (items.IsEmpty) throw new ArgumentException("Supply at least one copy.", nameof(items));
        foreach (var item in items)
        {
            Validate(item);
            if (item.WorldMatrix.HasValue != items[0].WorldMatrix.HasValue)
                throw new ArgumentException("Keep field and world copies in separate batches.");
        }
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
            if (value.WorldMatrix.HasValue != Spatial) throw new ArgumentException("Cannot change coordinate space.");
            Items[index] = value;
            Revision++;
            Invalidate();
        }
    }

    /// <summary>Replace transform block without allocating new instance buffers. Colors stay unchanged.</summary>
    public void SetTransforms(ReadOnlySpan<Matrix4x4> transforms)
    {
        if (!Spatial || transforms.Length != Count) throw new ArgumentException("Expected one transform per world copy.");
        // Validate first so failed updates leave previous frame intact.
        foreach (var m in transforms) MeshInstance3D.World(m);
        for (int i = 0; i < Count; i++) Items[i] = MeshInstance3D.World(transforms[i], Items[i].Color);
        Revision++;
        Invalidate();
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
    internal Matrix4x4 Parameters => new() { M11 = Spatial ? 1 : 0, M41 = Offset, M42 = Left, M43 = Width, M44 = 0 };

    internal (Vector3 Lo, Vector3 Hi) Bounds()
    {
        var lo = Stream.Lo;
        var hi = Stream.Hi;
        lo.X = Width > 0 ? Left + Stream.MinExtent : lo.X + Offset;
        hi.X = Width > 0 ? Left + Width + Stream.MaxExtent : hi.X + Offset;
        return (lo, hi);
    }
}

// Each GPU caches stream identity and revision independently.
internal sealed class InstanceStream3D
{
    public float[] Rows;
    public int Revision, UploadedVersion;
    public bool Camera;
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
        if (scene.HasMorphs || scene.Nodes.Length != 1 || scene.Nodes[0].Mesh < 0 || scene.Nodes[0].Skin >= 0 ||
            scene.Animations.Length != 0 || scene.Meshes[scene.Nodes[0].Mesh].Length != 1)
            throw new NotSupportedException("InstancedMesh3D requires one rigid node and one primitive.");
        var material = scene.Meshes[scene.Nodes[0].Mesh][0].Material;
        if (scene.Meshes[scene.Nodes[0].Mesh][0].Colors != null || scene.Meshes[scene.Nodes[0].Mesh][0].NormalMetalUvs != null)
            throw new NotSupportedException("Vertex colors and independent UV streams require regular scene objects.");
        if (material >= 0 && (scene.Materials[material].Blend || scene.Materials[material].Transmission.X > 0))
            throw new NotSupportedException("InstancedMesh3D requires an opaque or masked material.");
        var batch = new InstancedMesh3D(this, instances);
        Add(name, model, 0, 0, instances[0].Size);
        _byName[name].Batch = batch;
        return batch;
    }

    void PrepareInstances(Object3D o)
    {
        var batch = o.Batch;
        if (batch.Stream is { } old && old.Tilt == _tilt && old.Camera == (_camera != null) && old.Revision == batch.Revision)
        {
            o.Pose[0] = old.Largest;
            return;
        }
        var scene = o.Model.Scene;
        var material = scene.Meshes[scene.Nodes[0].Mesh][0].Material;
        var tint = material >= 0 ? scene.Materials[material].Color : new Vector4(.8f, .8f, .8f, 1);
        var stream = batch.Stream ?? new InstanceStream3D { Rows = new float[checked(batch.Count * 36)] };
        stream.Revision = batch.Revision;
        stream.UploadedVersion++;
        stream.Camera = _camera != null;
        stream.Tilt = _tilt;
        stream.Lo = new(float.MaxValue);
        stream.Hi = new(float.MinValue);
        stream.MinExtent = stream.MaxExtent = 0;
        var copy = batch.Spatial ? null : new Object3D { Model = o.Model };
        var local = _locals.AsSpan(0, 1);
        scene.Rest(local);
        var own = local[0].ToMatrix();
        var largest = 0f;
        for (int i = 0; i < batch.Count; i++)
        {
            var p = batch.Items[i];
            Matrix4x4 place, field;
            if (p.WorldMatrix is Matrix4x4 matrix)
            {
                place = matrix;
                field = Shaders3D.SwapYZ;
            }
            else
            {
                (copy.X, copy.Y, copy.Size, copy.Facing) = (p.X, p.Y, p.Size, p.Facing);
                place = Placement(copy);
                field = FieldSpace(copy);
            }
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

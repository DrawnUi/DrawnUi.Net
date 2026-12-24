using System.Numerics;

namespace DrawnUi.Add3d;

internal static class Finish3D
{
    internal static Vector3 Glass(float amount, float ior, float depth) =>
        float.IsFinite(amount) && float.IsFinite(ior) && float.IsFinite(depth)
        ? new(Math.Clamp(amount,0,1), Math.Max(ior,1), Math.Max(depth,0)) : default;

    /// <summary>A surface's clear coat (strength, roughness) and brushing (strength, radians), from code or the file's own; zero = neither shows.</summary>
    internal static Vector4 Of(Material3D material, in MaterialOverride changed)
    {
        var coat = changed.Clearcoat ?? material?.Clearcoat ?? default;
        var brush = changed.Anisotropy ?? material?.Anisotropy ?? default;
        return coat.X > 0 || brush.X > 0 ? new Vector4(coat, brush.X, brush.Y) : default;
    }

    internal static bool HasFinish(Scene3D scene) => scene.Materials.Any(m => m.Clearcoat.X > 0 || m.Anisotropy.X > 0);

    /// <summary>A surface's thin glass (amount, ior, thickness), from code or the file's own; zero = none.</summary>
    internal static Vector3 GlassOf(Material3D material, in MaterialOverride changed) => changed.Transmission ?? material?.Transmission ?? default;

    /// <summary>A surface of the frame is thin glass: what is behind it is copied once for it to show.</summary>
    internal static bool HasGlass(RenderItem[] items, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var materials = items[i].Scene.Materials;
            var edits = items[i].Materials;
            for (var j = 0; j < materials.Length; j++)
                if ((edits != null && j < edits.Length ? edits[j].Transmission ?? materials[j].Transmission : materials[j].Transmission).X > 0)
                    return true;
        }

        return false;
    }

    internal static Vector2 Clamp(Vector2 v, bool coat) => float.IsFinite(v.X) && float.IsFinite(v.Y)
        ? new(Math.Clamp(v.X, 0, 1), coat ? Math.Clamp(v.Y, 0, 1) : v.Y) : default;
}

#if !WORLD3D_STANDALONE
public partial class SkiaModel3D
{
    /// <summary>Resolve external URI references synchronously from caller-approved resources. No implicit file or network access.</summary>
    public static SkiaModel3D FromGltf(byte[] bytes, Func<string, byte[]> resolve, string variant = null)
        => new(Scene3D.Load(bytes, variant, resolve ?? throw new ArgumentNullException(nameof(resolve))), null);

    /// <summary>Enumerate named glTF finishes without decoding textures.</summary>
    public static string[] VariantNames(byte[] glb) => Scene3D.VariantNames(glb);
    /// <summary>Load named glTF finish. Reuse loaded model across frames.</summary>
    public SkiaModel3D(byte[] glb, string variant) : this(Scene3D.Load(glb, variant), null) { }

    /// <summary>Screen-space thin glass, on every platform. Null restores imported values.</summary>
    public bool SetMaterialTransmission(string material, (float Amount, float Ior, float Thickness)? value)
    {
        int i = _scene?.MaterialNamed(material) ?? -1;
        var overrides = _materials;
        if (i < 0) return false;
        overrides[i].Transmission = value is { } v ? Finish3D.Glass(v.Amount, v.Ior, v.Thickness) : null;
        Update();
        return true;
    }

    /// <summary>A clear coat (lacquer) over the surface in the Lit look, on every platform. Null restores imported values.</summary>
    public bool SetMaterialClearcoat(string material, (float Strength, float Roughness)? value)
    {
        int i = _scene?.MaterialNamed(material) ?? -1;
        var overrides = _materials;
        if (i < 0) return false;
        overrides[i].Clearcoat = value is { } v ? Finish3D.Clamp(new Vector2(v.Strength, v.Roughness), true) : null;
        _target.HasFinish |= value is { Strength: > 0 };
        Update();
        return true;
    }

    /// <summary>A brushed finish in the Lit look, on every platform. Null restores imported values.</summary>
    public bool SetMaterialAnisotropy(string material, (float Strength, float RotationRadians)? value)
    {
        int i = _scene?.MaterialNamed(material) ?? -1;
        var overrides = _materials;
        if (i < 0) return false;
        overrides[i].Anisotropy = value is { } v ? Finish3D.Clamp(new Vector2(v.Strength, v.RotationRadians), false) : null;
        _target.HasFinish |= value is { Strength: > 0 };
        Update();
        return true;
    }
}

public partial class SkiaScene3D
{
    /// <summary>Load glTF using caller-supplied URI resolver. Runs once per distinct external URI.</summary>
    public SkiaScene3D ModelFromGltf(string name, byte[] bytes, Func<string, byte[]> resolve, string variant = null)
    {
        AddModel(name, Scene3D.Load(bytes, variant, resolve ?? throw new ArgumentNullException(nameof(resolve))), null);
        return this;
    }

    /// <summary>Register independent named glTF finish before placing objects.</summary>
    public SkiaScene3D Model(string name, byte[] glb, string variant)
    {
        AddModel(name, Scene3D.Load(glb, variant), null);
        return this;
    }

    /// <summary>Screen-space thin glass, on every platform. Null restores imported values.</summary>
    public bool SetMaterialTransmission(string name, string material, (float Amount, float Ior, float Thickness)? value)
    {
        if (!_byName.TryGetValue(name, out var o) || o.Batch != null) return false;
        int i = o.Model.Scene.MaterialNamed(material);
        var overrides = o.Materials;
        if (i < 0) return false;
        overrides[i].Transmission = value is { } v ? Finish3D.Glass(v.Amount, v.Ior, v.Thickness) : null;
        Update();
        return true;
    }

    /// <summary>A clear coat (lacquer) over the surface in the Lit look, on every platform. Null restores imported values.</summary>
    public bool SetMaterialClearcoat(string name, string material, (float Strength, float Roughness)? value)
    {
        if (!_byName.TryGetValue(name, out var o) || o.Batch != null) return false;
        int i = o.Model.Scene.MaterialNamed(material);
        var overrides = o.Materials;
        if (i < 0) return false;
        overrides[i].Clearcoat = value is { } v ? Finish3D.Clamp(new Vector2(v.Strength, v.Roughness), true) : null;
        _target.HasFinish |= value is { Strength: > 0 };
        Update();
        return true;
    }

    /// <summary>A brushed finish in the Lit look, on every platform. Null restores imported values.</summary>
    public bool SetMaterialAnisotropy(string name, string material, (float Strength, float RotationRadians)? value)
    {
        if (!_byName.TryGetValue(name, out var o) || o.Batch != null) return false;
        int i = o.Model.Scene.MaterialNamed(material);
        var overrides = o.Materials;
        if (i < 0) return false;
        overrides[i].Anisotropy = value is { } v ? Finish3D.Clamp(new Vector2(v.Strength, v.RotationRadians), false) : null;
        _target.HasFinish |= value is { Strength: > 0 };
        Update();
        return true;
    }
}
#endif

using DrawnUi.Add3d;
using DrawnUi.Draw;
using Xunit;

namespace DrawnUi.Net.Tests.Add3d;

public class Lod3DTests
{
    [Fact]
    public async Task Each_level_is_simplified_against_the_original_surface()
    {
        var scene = new Model3D().Part("ball", Mesh3D.Sphere(1), Colors.White).ToScene();
        var mesh = scene.Meshes[0][0];
        var original = mesh.Indices.ToArray();
        await Lod3D.PrepareAsync(scene);
        Assert.True(mesh.Levels.Length >= 2);
        Assert.Equal(original, mesh.Indices);

        var positions = mesh.Positions.SelectMany(v => new[] { v.X, v.Y, v.Z }).ToArray();
        var attributes = mesh.Normals.SelectMany((n, i) =>
            new[] { n.X, n.Y, n.Z, mesh.Uvs[i].X, mesh.Uvs[i].Y }).ToArray();
        var count = original.Length;
        var error = 0f;
        foreach (var level in mesh.Levels)
        {
            var expected = Simplify3D.Simplify(original, positions, attributes, [0.5f, 0.5f, 0.5f, 1, 1],
                count / 6 * 3, 1, out var relative);
            error = MathF.Max(error, relative * Simplify3D.Scale(positions));
            var surface = level.Surface;
            Assert.Equal(expected.Select(v => mesh.Positions[v]), surface.Indices.Select(v => surface.Positions[v]));
            Assert.Equal(expected.Select(v => mesh.Normals[v]), surface.Indices.Select(v => surface.Normals[v]));
            Assert.Equal(expected.Select(v => mesh.Uvs[v]), surface.Indices.Select(v => surface.Uvs[v]));
            // only the vertices it uses, in the order it uses them
            Assert.Equal(expected.Distinct().Count(), surface.Positions.Length);
            Assert.Equal(Enumerable.Range(0, surface.Positions.Length).Select(v => (uint)v), surface.Indices.Distinct());
            Assert.Equal(error, level.Error);
            count = surface.Indices.Length;
        }
    }

    [Fact]
    public void A_shadow_map_draws_no_mesh_further_off_than_twice_its_bias()
    {
        var levels = new[] { 0.01f, 0.02f, 0.08f }.Select(e => new Lod3D.Level { Error = e }).ToArray();

        Assert.Equal(0, Lod3D.ChooseShadow(levels, 1, 0.004f));
        Assert.Equal(2, Lod3D.ChooseShadow(levels, 1, 0.0125f));
        Assert.Equal(3, Lod3D.ChooseShadow(levels, 1, 0.05f));
        // the same mesh three times larger stands three times further off
        Assert.Equal(1, Lod3D.ChooseShadow(levels, 3, 0.025f));
    }
}

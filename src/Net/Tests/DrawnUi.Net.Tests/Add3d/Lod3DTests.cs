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
            Assert.Equal(expected, level.Indices);
            Assert.Equal(error, level.Error);
            count = level.Indices.Length;
        }
    }
}

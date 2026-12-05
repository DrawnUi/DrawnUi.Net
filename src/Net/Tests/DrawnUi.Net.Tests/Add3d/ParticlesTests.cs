using System.Numerics;
using DrawnUi.Add3d;
using Xunit;

namespace DrawnUi.Net.Tests.Add3d;

public class ParticlesTests
{
    static readonly Vector3 Lo = Vector3.Zero, Hi = new(100, 50, 100);

    [Fact]
    public void MeshIsKeptWhileOnlyMotionChanges()
    {
        var a = Particles3D.Snow(10).Build(Lo, Hi, null);
        var b = Particles3D.Snow(10).Wind(5, 0).Build(Lo, Hi, a);
        Assert.Same(a, b);
        // rain has its own color: a new mesh
        Assert.NotSame(b, Particles3D.Rain(10).Build(Lo, Hi, b));
        // 10 particles on a 4 x 4 grid of cells, one quad each
        Assert.Equal(4, Mesh3D.ParticleGrid(10));
        Assert.Equal(40, Mesh3D.Particles(10).Positions.Count);
    }

    [Fact]
    public void QuadsFaceTheCamera()
    {
        var applied = new ShaderInputs();
        var snow = Particles3D.Snow(10).Size(2).Build(Lo, Hi, null);
        snow.Face(Matrix4x4.Identity);
        snow.Apply(applied);
        Assert.Equal(new[] { 1f, 0, 0 }, applied.Uniforms.First(u => u.Name == "iParticleRight").Values);
        Assert.Equal(new[] { 0f, 1, 0 }, applied.Uniforms.First(u => u.Name == "iParticleUp").Values);
        // a drop straight down, seen from the front: across the screen and up it
        var rain = Particles3D.Rain(10).Build(Lo, Hi, null);
        rain.Face(Matrix4x4.Identity);
        rain.Apply(applied);
        Assert.True(applied.Uniforms.First(u => u.Name == "iParticleRight").Values[0] > 0);
        Assert.True(applied.Uniforms.First(u => u.Name == "iParticleUp").Values[1] > 0);
    }

    [Fact]
    public void ParticleSlotsReplaceTheControls()
    {
        var control = Slots.Empty.Set(Slot.Color, "half4 main(float2 p) { return half4(1); }");
        var own = Particles3D.Materials[0].Shaders;
        var drawn = control.With(own);
        Assert.Null(drawn[Slot.Color]);
        Assert.NotNull(drawn[Slot.Movement]);
    }
}

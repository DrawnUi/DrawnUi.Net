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
        var own = Particles3D.Snow(1).Materials[0].Shaders;
        var drawn = control.With(own);
        Assert.Null(drawn[Slot.Color]);
        Assert.NotNull(drawn[Slot.Movement]);
    }

    [Fact]
    public void ConfettiHasItsOwnMeshColorsAndFlatStrips()
    {
        var snow = Particles3D.Snow(10).Build(Lo, Hi, null);
        // same count and color as the snow: a new mesh all the same, with the color slot
        var confetti = Particles3D.Confetti(10);
        var c = confetti.Build(Lo, Hi, snow);
        Assert.NotSame(snow, c);
        Assert.NotNull(confetti.Materials[0].Shaders[Slot.Color]);
        Assert.Null(Particles3D.Snow(10).Materials[0].Shaders[Slot.Color]);
        // a strip, wider than tall, facing the camera
        var applied = new ShaderInputs();
        c.Face(Matrix4x4.Identity);
        c.Apply(applied);
        Assert.Equal(2f, applied.Uniforms.First(u => u.Name == "iParticleLook").Values[1]);
        Assert.True(applied.Uniforms.First(u => u.Name == "iParticleRight").Values[0] > applied.Uniforms.First(u => u.Name == "iParticleUp").Values[1] * 2);
    }

    [Fact]
    public void FireRisesFromAColumnOnTheFloorAndGlows()
    {
        var applied = new ShaderInputs();
        var fire = Particles3D.Fire(10);
        var f = fire.Build(Lo, Hi, null);
        f.Face(Matrix4x4.Identity);
        f.Apply(applied);
        // a column a fifth of the scene wide, on its floor, in the middle
        Assert.Equal(new[] { 40f, 0, 40 }, applied.Uniforms.First(u => u.Name == "iParticleLow").Values);
        Assert.Equal(20f, applied.Uniforms.First(u => u.Name == "iParticleBox").Values[0]);
        Assert.Equal((float)ParticleKind.Fire, applied.Uniforms.First(u => u.Name == "iParticleLook").Values[1]);
        Assert.NotNull(fire.Materials[0].Shaders[Slot.Glow]);
        Assert.NotNull(fire.Materials[0].Shaders[Slot.Color]);
        // smoke keeps its own color: no color slot, no glow
        var smoke = Particles3D.Smoke(10).Materials[0].Shaders;
        Assert.Null(smoke[Slot.Glow]);
        Assert.Null(smoke[Slot.Color]);
    }
}

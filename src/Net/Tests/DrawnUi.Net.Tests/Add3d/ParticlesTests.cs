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
        Assert.Null(fire.Materials[0].Shaders[Slot.Color]);
        // smoke keeps its own color: no color slot, no glow
        var smoke = Particles3D.Smoke(10).Materials[0].Shaders;
        Assert.Null(smoke[Slot.Glow]);
        Assert.Null(smoke[Slot.Color]);
    }

    [Fact]
    public void JoinedKindsKeepTheirSettingsAndReadTheirOwnInputs()
    {
        var p = Particles3D.Fire(30).Wind(1, 0).And(Particles3D.Smoke(20).And(Particles3D.Rain(10)));
        Assert.Equal(3, p.Sets);
        Assert.Equal(new[] { ParticleKind.Fire, ParticleKind.Smoke, ParticleKind.Rain }, Enumerable.Range(0, 3).Select(i => p.Set(i).Kind));
        Assert.Equal(new[] { 30, 20, 10 }, Enumerable.Range(0, 3).Select(i => p.Set(i).Count));
        Assert.Equal(p, Particles3D.Fire(30).Wind(1, 0).And(Particles3D.Smoke(20)).And(Particles3D.Rain(10)));
        Assert.NotEqual(p, Particles3D.Fire(30).Wind(1, 0).And(Particles3D.Smoke(20)));
        var applied = new ShaderInputs();
        for (var i = 0; i < p.Sets; i++)
        {
            var b = p.Set(i).Build(Lo, Hi, null, i);
            b.Face(Matrix4x4.Identity);
            b.Apply(applied);
        }
        var names = applied.Uniforms.Select(u => u.Name).ToList();
        Assert.Equal(21, names.Distinct().Count());
        Assert.Contains("iParticleLow", names);
        Assert.Contains("iParticle2Motion", names);
        Assert.Contains("iParticle3Look", names);
        string Move(int i) => p.MaterialsAt(i)[0].Shaders[Slot.Movement];
        Assert.Contains("iParticleLow", Move(0));
        Assert.DoesNotContain("iParticle2", Move(0));
        Assert.Contains("iParticle2Low", Move(1));
        Assert.DoesNotContain("iParticleLow", Move(1));
        Assert.NotNull(p.MaterialsAt(0)[0].Shaders[Slot.Glow]);
        Assert.Same(p.MaterialsAt(1), p.MaterialsAt(1));
        Assert.Equal(3, p.Materials.Length);
        Assert.Same(p.Materials, p.Materials);
        var many = Enumerable.Range(0, 10).Aggregate(Particles3D.Snow(1), (a, _) => a.And(Particles3D.Rain(1)));
        Assert.Equal(Particles3D.MaxKinds, many.Sets);
        Assert.True(many.OverMax);
    }

    [Fact]
    public void FramesAllocateNothing()
    {
        // what a control does per frame with two particle sets, and the uniform lookups every program makes
        var p = Particles3D.Fire(700).And(Particles3D.Smoke(120));
        var inputs = new ShaderInputs();
        var built = new Particles3D.Built[Particles3D.MaxKinds];
        var control = Slots.Empty.Set(Slot.Color, "half4 main(float2 p) { return half4(1); }");
        var block = new Glsl3D.Block();
        block.Members["u_on_b"] = default;
        void Frame()
        {
            for (var i = 0; i < p.Sets; i++)
            {
                var b = built[i] = p.Set(i).Build(Vector3.Zero, new Vector3(100), built[i], i);
                b.Face(Matrix4x4.Identity);
                b.Apply(inputs);
                _ = control.With(p.MaterialsAt(i)[0].Shaders);
            }
            _ = p.Materials;
            _ = block.TryGet("u_missing", out _);
        }
        for (var k = 0; k < 10; k++)
            Frame();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var k = 0; k < 100; k++)
            Frame();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}

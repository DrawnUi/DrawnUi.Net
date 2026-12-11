using System.Numerics;
using DrawnUi.Add3d;
using Xunit;

namespace DrawnUi.Net.Tests.Add3d;

/// <summary>The animation player of the 3D add-on: cross-fades, once and back, holds, layers.</summary>
public class Player3DTests
{
    static readonly Scene3D Dragon = Scene3D.Shared(Add3dAssets.Dragon, out _);

    static NodeTransform[] Locals(Player3D player)
    {
        var local = new NodeTransform[Dragon.Nodes.Length];
        player.Locals(Dragon, local);
        return local;
    }

    static NodeTransform[] Posed(string animation, float time, bool looped = true)
    {
        var local = new NodeTransform[Dragon.Nodes.Length];
        Dragon.Rest(local);
        Dragon.Apply(new Track(Dragon.AnimationNamed(animation), time, looped), local);
        return local;
    }

    static float Distance(NodeTransform[] a, NodeTransform[] b) =>
        a.Zip(b).Sum(p => Vector3.Distance(p.First.T, p.Second.T) + (1 - MathF.Abs(Quaternion.Dot(p.First.R, p.Second.R))));

    [Fact]
    public void A_new_move_fades_in_from_the_old_one()
    {
        var player = new Player3D(Dragon) { Fade = 0.25f };
        player.Play(Dragon.AnimationNamed(Add3dAssets.Idle));
        player.FadeNow();
        player.Advance(Dragon, 0.5f);
        player.Play(Dragon.AnimationNamed(Add3dAssets.Punch));
        player.Advance(Dragon, 0.1f);
        var mid = Locals(player);
        var idle = Posed(Add3dAssets.Idle, 0.6f);
        var punch = Posed(Add3dAssets.Punch, 0.1f);
        Assert.True(Distance(mid, idle) > 1e-3f && Distance(mid, punch) > 1e-3f, "blended, neither pose alone");
        player.Advance(Dragon, 0.2f);
        Assert.True(Distance(Locals(player), Posed(Add3dAssets.Punch, 0.3f)) < 1e-3f, "the fade is over");
    }

    [Fact]
    public void Once_goes_back_to_the_loop_and_reports_its_end_once()
    {
        var player = new Player3D(Dragon) { Fade = 0 };
        var idle = Dragon.AnimationNamed(Add3dAssets.Idle);
        var punch = Dragon.AnimationNamed(Add3dAssets.Punch);
        player.Play(idle);
        player.PlayOnce(punch);
        var ended = new List<int>();
        for (var i = 0; i < 300; i++)
        {
            var e = player.Advance(Dragon, 1 / 60f);
            if (e >= 0)
                ended.Add(e);
        }
        Assert.Equal(new[] { punch }, ended);
        Assert.Equal(idle, player.Main.Animation);
        Assert.True(player.Busy);
    }

    [Fact]
    public void A_hold_with_no_loop_before_stays_and_stops()
    {
        var player = new Player3D(Dragon);
        var death = Dragon.AnimationNamed(Add3dAssets.Death);
        player.Hold(death);
        for (var i = 0; i < 300; i++)
            player.Advance(Dragon, 1 / 60f);
        Assert.Equal(death, player.Main.Animation);
        Assert.Equal(Dragon.Animations[death].Duration, player.Main.Time);
        Assert.False(player.Busy);
    }

    [Fact]
    public void A_layer_plays_on_top_and_keeps_the_frames_going()
    {
        var player = new Player3D(Dragon) { Fade = 0 };
        var death = Dragon.AnimationNamed(Add3dAssets.Death);
        player.Hold(death);
        player.AddLayer(Dragon.AnimationNamed(Add3dAssets.Punch));
        for (var i = 0; i < 300; i++)
            player.Advance(Dragon, 1 / 60f);
        Assert.True(player.Busy, "the layer still moves");
        Assert.True(Distance(Locals(player), Posed(Add3dAssets.Death, 100, looped: false)) > 1e-3f, "the layer changes the pose");
        player.RemoveLayer(Dragon.AnimationNamed(Add3dAssets.Punch));
        Assert.Equal(death, player.Main.Animation);
    }

    /// <summary>The dragon flying idle, a punch layered on top as <paramref name="set"/> says, at 0.4 s into both.</summary>
    static NodeTransform[] Mixed(Action<LayerMix> set)
    {
        var punch = Dragon.AnimationNamed(Add3dAssets.Punch);
        var player = new Player3D(Dragon) { Fade = 0 };
        player.Play(Dragon.AnimationNamed(Add3dAssets.Idle));
        player.AddLayer(punch);
        set?.Invoke(player.Mix(punch));
        player.Advance(Dragon, 0.4f);
        return Locals(player);
    }

    static bool Same(NodeTransform a, NodeTransform b) =>
        Vector3.Distance(a.T, b.T) < 1e-4f && MathF.Abs(Quaternion.Dot(a.R, b.R)) > 1 - 1e-5f && Vector3.Distance(a.S, b.S) < 1e-4f;

    [Fact]
    public void A_masked_layer_moves_its_bones_and_leaves_the_rest_to_the_main_animation()
    {
        var (idle, full) = (Mixed(m => m.Weight = 0), Mixed(null));
        var moved = Enumerable.Range(0, idle.Length).Where(i => !Same(idle[i], full[i])).ToList();
        Assert.True(moved.Count > 2, "the punch moves bones over the idle");
        var arm = Dragon.NodeNamed("UpperArm.R");
        var own = new bool[Dragon.Nodes.Length];
        own[arm] = true;
        var mask = new bool[own.Length];
        Dragon.Hidden(own, mask);
        var masked = Mixed(m => m.Mask = mask);
        for (var i = 0; i < idle.Length; i++)
            Assert.True(Same(masked[i], mask[i] ? full[i] : idle[i]), $"node {i} ({Dragon.Nodes[i].Name}) under the mask: {mask[i]}");
        Assert.Contains(moved, i => mask[i]);
        Assert.Contains(moved, i => !mask[i]);
    }

    [Fact]
    public void A_layer_at_half_weight_lands_halfway()
    {
        var (idle, full) = (Mixed(m => m.Weight = 0), Mixed(null));
        var half = Mixed(m => m.Weight = 0.5f);
        for (var i = 0; i < idle.Length; i++)
            Assert.True(Same(half[i], new NodeTransform(Vector3.Lerp(idle[i].T, full[i].T, 0.5f), Quaternion.Slerp(idle[i].R, full[i].R, 0.5f), Vector3.Lerp(idle[i].S, full[i].S, 0.5f))), $"node {i}");
    }

    [Fact]
    public void An_additive_layer_adds_its_change_from_its_first_frame()
    {
        var idle = Mixed(m => m.Weight = 0);
        var added = Mixed(m => m.Additive = true);
        var (first, now) = (Posed(Add3dAssets.Punch, 0, looped: false), Posed(Add3dAssets.Punch, 0.4f));
        var changed = 0;
        for (var i = 0; i < idle.Length; i++)
        {
            var want = new NodeTransform(idle[i].T + now[i].T - first[i].T, idle[i].R * (Quaternion.Inverse(first[i].R) * now[i].R), idle[i].S + now[i].S - first[i].S);
            Assert.True(Same(added[i], want), $"node {i}");
            changed += Same(added[i], idle[i]) ? 0 : 1;
        }
        Assert.True(changed > 2, "the punch's change shows over the idle");
    }

    [Fact]
    public void Layers_take_a_mask_a_weight_and_additive_by_name()
    {
        var model = new SkiaModel3D(Add3dAssets.Dragon);
        Assert.True(model.PlayLayer(Add3dAssets.Punch));
        Assert.True(model.SetLayerMask(Add3dAssets.Punch, "UpperArm.R", "UpperArm.L"));
        Assert.False(model.SetLayerMask(Add3dAssets.Punch, "UpperArm.R", "no such bone"));
        Assert.False(model.SetLayerMask("no such animation", "UpperArm.R"));
        Assert.True(model.SetLayerWeight(Add3dAssets.Punch, 0.5f));
        Assert.True(model.SetLayerAdditive(Add3dAssets.Punch, true));
        Assert.True(model.SetLayerMask(Add3dAssets.Punch));
    }
}

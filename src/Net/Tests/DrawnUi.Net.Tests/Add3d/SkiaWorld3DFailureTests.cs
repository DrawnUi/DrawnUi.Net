using System.Numerics;
using System.Runtime.CompilerServices;
using DrawnUi.Add3d;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>SkiaWorld3D: a mistake of the app throws, a failure of the device is told once and leaves the area empty.</summary>
public class SkiaWorld3DFailureTests
{
    public SkiaWorld3DFailureTests()
    {
        World3DGl.Reset();
    }

    /// <summary>Only its identity counts here: no GPU.</summary>
    private static GRContext Context()
    {
        var context = (GRContext)RuntimeHelpers.GetUninitializedObject(typeof(GRContext));
        GC.SuppressFinalize(context);
        return context;
    }

    private static SkiaWorld3D World(Action<World3DGl>? build = null) => new()
    {
        Build = build ?? (world => world.Add()),
    };

    private static void Draw(SkiaWorld3D view, GRContext gr) => view.RenderWorld(gr, 100, 100, 1);

    [Fact]
    public async Task Rejected_model_waits_for_corrected_input_or_new_context()
    {
        var gr = Context();
        int calls = 0;
        bool corrected = false;
        var view = World(w =>
        {
            calls++;
            if (!corrected) throw new InvalidDataException("bad GLB");
            w.Add();
        });
        var first = view.WarmUpAsync();
        var error = Assert.Throws<InvalidDataException>(() => Draw(view, gr));
        Assert.Same(error, await Assert.ThrowsAsync<InvalidDataException>(() => first));
        for (int i = 0; i < 50; ++i) Draw(view, gr);
        Assert.Equal((1, 1, 1, 0), (calls, World3DGl.Created, World3DGl.Disposed, World3DGl.Frames));
        var later = view.WarmUpAsync();
        Draw(view, gr);
        Assert.Same(error, await Assert.ThrowsAsync<InvalidDataException>(() => later));
        var other = Context();
        Assert.Throws<InvalidDataException>(() => Draw(view, other));
        corrected = true;
        view.Build = view.Build;
        Draw(view, other);
        Assert.Equal((3, 2, 1), (calls, World3DGl.Disposed, World3DGl.Frames));
    }

    [Fact]
    public void Empty_build_explains_missing_objects_once_and_can_recover()
    {
        var gr = Context();
        var view = World(_ => { });
        var error = Assert.Throws<ArgumentException>(() => Draw(view, gr));
        Assert.Contains("Build added no objects", error.Message);
        Draw(view, gr);
        Assert.Null(view.World);
        Assert.Equal(1, World3DGl.Created);
        view.Build = w => w.Add();
        Draw(view, gr);
        Assert.Equal(1, World3DGl.Frames);
    }

    [Fact]
    public void A_wrong_camera_throws_on_every_frame()
    {
        var good = new Camera3D(new(0, 0, 6), Vector3.Zero, 50, .05f, 500);
        Camera3D[] wrong =
        [
            good with { Position = new(float.NaN, 0, 6) },
            good with { LookAt = new(0, float.PositiveInfinity, 0) },
            good with { FovDeg = 0 },
            good with { FovDeg = 180 },
            good with { FovDeg = float.NaN },
            good with { Near = 0 },
            good with { Far = .05f },
            good with { Far = float.PositiveInfinity },
            good with { Position = new(0, 9, 0) }, // straight down
            good with { Position = Vector3.Zero },
        ];
        foreach (var camera in wrong)
        {
            var view = World();
            view.Camera = camera;
            var gr = Context();
            for (var i = 0; i < 2; i++)
            {
                var error = Assert.Throws<InvalidOperationException>(() => Draw(view, gr));
                Assert.Contains("camera", error.Message);
            }
        }

        Assert.Equal(0, World3DGl.Frames);
    }

    [Fact]
    public void A_wrong_time_or_transform_throws_and_names_it()
    {
        var gr = Context();
        var view = World(world =>
        {
            world.Add();
            world.Add();
        });
        view.SimulationTime = float.NaN;
        Assert.Contains("time", Assert.Throws<InvalidOperationException>(() => Draw(view, gr)).Message);

        view.SimulationTime = null;
        view.Transforms[1].M11 = float.NaN;
        Assert.Contains("transform 1", Assert.Throws<InvalidOperationException>(() => Draw(view, gr)).Message);

        view.Transforms[1].M11 = 1;
        Draw(view, gr); // put right, it draws on
        Assert.Equal(1, World3DGl.Created);
    }

    [Fact]
    public void Callbacks_and_an_empty_scene_throw()
    {
        Assert.Throws<ArgumentException>(() => Draw(World(_ => { }), Context()));
        Assert.Throws<InvalidOperationException>(() => Draw(World(_ => throw new InvalidOperationException("mine")), Context()));

        var view = World();
        view.Frame = (_, _) => throw new InvalidOperationException("mine");
        var gr = Context();
        Assert.Throws<InvalidOperationException>(() => Draw(view, gr));
        Assert.Throws<InvalidOperationException>(() => Draw(view, gr));
    }

    [Fact]
    public async Task A_failed_frame_is_not_tried_again_until_there_is_a_new_context()
    {
        var gr = Context();
        var calls = 0;
        var view = World();
        view.Frame = (_, _) => calls++;
        Draw(view, gr);
        World3DGl.FrameFails = true;
        for (var i = 0; i < 5; i++)
            Draw(view, gr);

        Assert.Equal((1, 2, 1, 2), (World3DGl.Created, World3DGl.Frames, World3DGl.Disposed, calls));
        Assert.Null(view.World);

        // a warm-up asked for now is told, it does not wait for ever
        var warm = view.WarmUpAsync();
        Draw(view, gr);
        await Assert.ThrowsAsync<World3DDeviceException>(() => warm);

        World3DGl.FrameFails = false;
        Draw(view, Context());
        Assert.Equal((2, 3), (World3DGl.Created, World3DGl.Frames));
        Assert.NotNull(view.World);
    }

    [Fact]
    public async Task A_warm_up_and_a_frame_failing_for_one_cause_are_one_line()
    {
        var was = Console.Out;
        var log = new StringWriter();
        Console.SetOut(TextWriter.Synchronized(log));
        try
        {
            World3DGl.WarmupFails = World3DGl.FrameFails = true;
            var view = World();
            var warm = view.WarmUpAsync();
            Draw(view, Context());
            await Assert.ThrowsAsync<World3DDeviceException>(() => warm);
            Assert.Null(view.World);

            // a failure of its own is told again
            World3DGl.WarmupFails = false;
            Draw(view, Context());
        }
        finally
        {
            Console.SetOut(was);
        }

        var text = log.ToString();
        Assert.Equal(1, text.Split("warm-up failed").Length - 1);
        Assert.Equal(1, text.Split("DeviceException: frame failed").Length - 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_world_that_cannot_be_created_is_tried_once_per_context(bool platform)
    {
        World3DGl.CreateError = platform ? new PlatformNotSupportedException("no GL") : new World3DDeviceException("no GL");
        var gr = Context();
        var view = World();
        Draw(view, gr);
        Draw(view, gr);
        Assert.Equal(1, World3DGl.Created);
        Draw(view, Context());
        Assert.Equal(2, World3DGl.Created);
    }

    [Fact]
    public void A_prepared_state_belongs_to_its_world_and_takes_the_controls_settings()
    {
        var view = World();
        Assert.Null(view.PrepareState(_ => { }));
        Assert.True(view.IsStateReady(null));

        var gr = Context();
        Draw(view, gr);
        view.Msaa = true;
        view.OrthoHeight = 7;
        float? seen = null;
        var state = view.PrepareState(world => seen = world.OrthoHeight, screenReflections: true);
        Assert.Equal(7, seen);
        Assert.Equal((true, true), view.World!.StateArguments);
        Assert.False(view.IsStateReady(state));

        World3DGl.StatesReady = true;
        Assert.True(view.IsStateReady(state));

        // a new GPU context makes a new world: nothing left to wait for
        World3DGl.StatesReady = false;
        Draw(view, Context());
        Assert.True(view.IsStateReady(state));

        state!.Dispose();
        state.Dispose();
        Assert.Equal(1, World3DGl.StatesFreed);
    }

    [Fact]
    public void An_app_that_sets_no_edge_smoothing_gets_MSAA_and_no_SMAA()
    {
        var view = World();
        Draw(view, Context());
        Assert.True(World3DGl.Edges.Msaa);
        Assert.NotEqual(true, World3DGl.Edges.Smaa);
    }
}

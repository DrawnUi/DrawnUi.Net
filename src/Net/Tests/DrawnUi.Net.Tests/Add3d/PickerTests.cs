using System.Numerics;
using DrawnUi.Add3d;
using Xunit;

namespace DrawnUi.Net.Tests.Add3d;

/// <summary>The pick queue of the 3D controls: GPU picks answered in the order asked, the CPU where the GPU does not pick.</summary>
public class PickerTests
{
    sealed class Hit(string name)
    {
        public string Name { get; } = name;
    }

    static readonly List<(int, int, int)> Surfaces = new() { (0, 3, 0) };

    static Picked At(float u) => new(0, 3, 0, Vector3.Zero, Vector3.UnitZ, new Vector2(u, 0));

    static Hit Found(Picked p) => new(FormattableString.Invariant($"gpu {p.Uv.X}"));

    static Hit Cpu(float fx, float fy) => new(FormattableString.Invariant($"cpu {fx}"));

    [Fact]
    public void GpuPicksKeepTheOrderAsked()
    {
        var picker = new Picker<Hit>();
        var report = new PickReport();
        picker.Ask(PickKind.Press, 0.1f, 0.5f);
        picker.Ask(PickKind.Move, 0.2f, 0.5f);
        // a move replaces the move still waiting
        picker.Ask(PickKind.Move, 0.3f, 0.5f);
        // the release comes while GPU picks wait: queued behind them
        picker.Answer(PickKind.Release, null, 0.3f, 0.5f);

        Assert.Equal(PickKind.Press, picker.Next(100, 100)?.Kind);
        report.Taken = true;
        picker.AfterDraw(true, report, 100, 100, Found, Cpu);

        // the press still being read: the GPU is busy with it, then answers it
        Assert.Equal(30f, picker.Next(100, 100)!.Value.X, 3);
        report.Taken = false;
        report.Answered.Add((new PickRequest(10, 50, PickKind.Press), false, At(0.1f)));
        picker.AfterDraw(true, report, 100, 100, Found, Cpu);

        Assert.Equal(PickKind.Move, picker.Next(100, 100)?.Kind);
        report.Taken = true;
        picker.AfterDraw(true, report, 100, 100, Found, Cpu);

        // the release waits for the move in flight
        Assert.Null(picker.Next(100, 100));
        report.Answered.Add((new PickRequest(30, 50, PickKind.Move), false, At(0.3f)));
        picker.AfterDraw(false, report, 100, 100, Found, Cpu);
        Assert.Null(picker.Next(100, 100));

        var done = picker.Take().Select(d => $"{d.Kind} {d.Hit?.Name}").ToArray();
        Assert.Equal(new[] { "Press gpu 0.1", "Move gpu 0.3", "Release " }, done);
        Assert.False(picker.Busy);
    }

    [Fact]
    public void NoGpuPickMeansTheCpuAnswers()
    {
        var picker = new Picker<Hit>();
        var report = new PickReport();
        picker.Ask(PickKind.Tap, 0.25f, 0.5f);
        Assert.NotNull(picker.Next(200, 100));
        // Taken null: this renderer does not pick
        picker.AfterDraw(true, report, 200, 100, Found, Cpu);
        var done = picker.Take();
        Assert.Single(done);
        Assert.Equal("cpu 0.25", done[0].Hit.Name);
    }

    [Fact]
    public void PickedDecodesTheTwoPixels()
    {
        // id 1 signed by the normal's z (negative: facing away), uv, normal x; point, normal y
        var p = Picked.From(Surfaces, new float[] { -1, 0.25f, 0.75f, 0.6f, 1, 2, 3, 0 });
        Assert.NotNull(p);
        Assert.Equal(3, p.Value.Node);
        Assert.Equal(new Vector2(0.25f, 0.75f), p.Value.Uv);
        Assert.Equal(new Vector3(1, 2, 3), p.Value.Point);
        Assert.Equal(-0.8f, p.Value.Normal.Z, 4);
        Assert.Null(Picked.From(Surfaces, new float[8]));
    }
}

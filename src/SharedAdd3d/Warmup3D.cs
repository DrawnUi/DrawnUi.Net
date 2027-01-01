#nullable disable
using DrawnUi.Views;
using SkiaSharp;

namespace DrawnUi.Add3d;

/// <summary>
/// One program to build ahead (<see cref="Add3dFluent.PrepareShaders"/>): the SkSL of the slots a surface will draw
/// with, as given to GlowShader, ColorShader, NormalShader, MovementShader and AlphaShader (a material's slots over its
/// control's: name the combination), and whether lights shine on it (Lights or UseAppLights). Each different set is a
/// program of its own. Same as DrawnUI for Rust's <c>ShaderSet</c>.
/// </summary>
public sealed class ShaderSet
{
    internal Slots Slots = Slots.Empty;

    public ShaderSet Glow(string sksl) => With(Slot.Glow, sksl);
    public ShaderSet Color(string sksl) => With(Slot.Color, sksl);
    public ShaderSet Normal(string sksl) => With(Slot.Normal, sksl);
    public ShaderSet Movement(string sksl) => With(Slot.Movement, sksl);
    public ShaderSet Alpha(string sksl) => With(Slot.Alpha, sksl);

    internal bool WithBloom;

    /// <summary>Also bloom's passes (Bloom or MotionBlur on a control): the first control with bloom then starts without building them.</summary>
    public ShaderSet Bloom(bool on = true)
    {
        WithBloom = on;
        return this;
    }

    /// <summary>Lit by lights (any light set on the control or the canvas).</summary>
    public ShaderSet Lit(bool on = true)
    {
        Slots = Slots.WithLit(on);
        return this;
    }

    ShaderSet With(Slot slot, string sksl)
    {
        Slots = Slots.Set(slot, sksl);
        return this;
    }
}

/// <summary>How far <see cref="Add3dFluent.PrepareShaders"/> got: a loading screen shows Built of Total and goes on once IsDone.</summary>
public sealed class ShaderWarmup
{
    readonly DrawnView _canvas;
    readonly Slots[] _slots;

    internal ShaderWarmup(DrawnView canvas, Slots[] slots)
    {
        _canvas = canvas;
        _slots = slots;
    }

    /// <summary>The programs asked for.</summary>
    public int Total => _slots.Length;

    /// <summary>The programs built so far (failed ones included: see <see cref="Errors"/>).</summary>
    public int Built => _slots.Count(s => Warmup3D.State(_canvas, s) != null);

    public bool IsDone => Built == Total;

    /// <summary>Why programs did not compile, one line each.</summary>
    public IReadOnlyList<string> Errors => _slots.Select(s => Warmup3D.State(_canvas, s)).Where(e => !string.IsNullOrEmpty(e)).ToArray();
}

/// <summary>Programs asked for ahead, per canvas.</summary>
internal static class Warmup3D
{
    sealed class Pending
    {
        public readonly List<Slots> Slots = new();
        /// <summary>Built: "" = compiled, else why not.</summary>
        public readonly Dictionary<Slots, string> Done = new();
        /// <summary>Bloom's passes asked for and not built yet.</summary>
        public bool Bloom;
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DrawnView, Pending> Canvases = new();

    public static ShaderWarmup Prepare(DrawnView canvas, ShaderSet[] sets)
    {
        var slots = sets.Where(s => s != null && !s.Slots.IsEmpty).Select(s => s.Slots).Distinct().ToArray();
        if (canvas == null)
            return new ShaderWarmup(null, slots);
        var pending = Canvases.GetValue(canvas, c =>
        {
            var p = new Pending();
            c.WasDrawn += (sender, _) => Tick(sender as DrawnView, p);
            return p;
        });
        foreach (var s in slots)
            if (!pending.Slots.Contains(s) && !pending.Done.ContainsKey(s))
                pending.Slots.Add(s);
        pending.Bloom |= sets.Any(s => s?.WithBloom == true);
        canvas.Update();
        return new ShaderWarmup(canvas, slots);
    }

    /// <summary>Null = not built yet; "" = compiled; else why not.</summary>
    public static string State(DrawnView canvas, Slots slots) =>
        canvas != null && Canvases.TryGetValue(canvas, out var p) && p.Done.TryGetValue(slots, out var e) ? e : null;

    /// <summary>
    /// After a frame: hands every pending program to the driver, then reads after each frame which are built. Nothing
    /// waits where the driver builds on its own (Vulkan, Metal, browsers, ANGLE).
    /// </summary>
    static void Tick(DrawnView canvas, Pending p)
    {
        if (canvas == null || p.Slots.Count == 0 && !p.Bloom)
            return;
        var gr = canvas.GetGRContext();
        if (gr == null)
            return;
        for (var i = p.Slots.Count - 1; i >= 0; i--)
        {
            if (!Renderer3D.SlotsSoon(canvas, gr, p.Slots[i], out var error))
                continue;
            p.Done[p.Slots[i]] = error ?? "";
            p.Slots.RemoveAt(i);
        }

        if (p.Bloom && Renderer3D.BloomSoon(canvas, gr))
            p.Bloom = false;
        // The loading screen shows how far it got, and the next frame asks again.
        canvas.Update();
    }
}

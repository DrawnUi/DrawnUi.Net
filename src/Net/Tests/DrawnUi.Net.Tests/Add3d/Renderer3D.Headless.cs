using System.Numerics;
using DrawnUi.Draw;
using DrawnUi.Views;
using SkiaSharp;

namespace DrawnUi.Add3d;

/// <summary>
/// The headless build of the 3D add-on: no GL, so the renderer draws nothing (the controls' CPU side, reading,
/// posing, animations and hit tests, is what the tests drive). The real renderer is SharedAdd3d/Renderer3D.cs.
/// </summary>
internal static class Renderer3D
{
    public static void Show(SkiaControl control, SKCanvas canvas, SKImage image, ref SKImage? copy, bool rendered, float x, float y, int w, int h) { }

    public static SKImage? Draw(DrawnView canvas, GRContext gr, RenderTarget target, RenderItem[] items, int count, in RenderStyle style, in Matrix4x4 viewProj, int w, int h) => null;

    /// <summary>No GPU here: every pick is left to the CPU (Taken stays null).</summary>
    public static PickReport Picks { get; } = new();

    public static bool SlotsSoon(DrawnView canvas, GRContext gr, Slots slots, out string? error)
    {
        error = null;
        return true;
    }

    public static bool BloomSoon(DrawnView canvas, GRContext gr) => true;

    public static string? SlotsError(GRContext gr, Slots slots) => null;

    public static void Release(RenderTarget target)
    {
    }

    public static void ReleaseNow(RenderTarget target)
    {
    }
}

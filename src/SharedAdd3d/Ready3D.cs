#nullable disable
using System.Numerics;

namespace DrawnUi.Add3d;

/// <summary>
/// What a control may draw while the GPU driver still builds some of its programs, so no frame waits for the driver:
/// an object shown for the first time is left out until its programs are there; when something already on screen needs
/// a new program, the control keeps its last picture until then. The control asks for frames while
/// <see cref="Waiting"/> and stops when everything is built.
/// </summary>
internal sealed class Ready3D
{
    /// <summary>Kept with an object from frame to frame: the last picture of its control it is in.</summary>
    internal sealed class Seen
    {
        public long Picture;
    }

    readonly List<int> _late = new();
    bool _frameLate;
    /// <summary>The number of the last picture drawn.</summary>
    long _picture = 1;

    /// <summary>The last frame left something out, or showed the picture before it: another frame is needed.</summary>
    public bool Waiting { get; private set; }

    /// <summary>The target's image holds a finished frame.</summary>
    public bool HasPicture;

    /// <summary>Nothing is late so far.</summary>
    public bool Complete => !_frameLate && _late.Count == 0;

    /// <summary>The picture is gone (another GPU context, its canvas left the screen): everything appears anew.</summary>
    public void Forget()
    {
        HasPicture = false;
        _picture++;
    }

    public void Begin()
    {
        _late.Clear();
        _frameLate = false;
    }

    /// <summary>A program of this item is not built yet.</summary>
    public void Late(int item) => _late.Add(item);

    /// <summary>A program the whole frame needs is not built yet (the shadow floor, a pass after the scene).</summary>
    public void FrameLate() => _frameLate = true;

    /// <summary>
    /// Once every program of this frame was asked for: true = draw it, what is not ready is hidden in the items;
    /// false = show the last picture again (none yet = nothing).
    /// </summary>
    public bool End(RenderItem[] items, int count)
    {
        Waiting = !Complete;
        if (_frameLate)
            return false;
        foreach (var o in _late)
            if (items[o].Seen.Picture == _picture)
                return false;
        _picture++;
        for (var o = 0; o < count; o++)
            items[o].Seen.Picture = _picture;
        foreach (var o in _late)
        {
            items[o].Seen.Picture = 0;
            items[o].Hidden = All(items[o].Scene.Nodes.Length);
        }

        return true;
    }

    /// <summary>The last program asked for: a crowd asks for the same one object after object.</summary>
    Slots _asked;

    /// <summary>
    /// Vulkan and Metal: asks for exactly the programs these surfaces are drawn with, before anything of the frame is
    /// drawn. <paramref name="soon"/> starts one the first time and says if it can be used now.
    /// </summary>
    public void Surfaces(RenderItem[] items, int count, in RenderStyle style, Slots slots, bool shadowed, Func<Slots, bool> soon)
    {
        _asked = null;
        for (var o = 0; o < count; o++)
        {
            var scene = items[o].Scene;
            var all = true;
            foreach (var (index, skinned, surface) in scene.Looks)
            {
                var material = index >= 0 && index < scene.Materials.Length ? scene.Materials[index] : null;
                var changed = items[o].Materials != null && index >= 0 && index < items[o].Materials.Length ? items[o].Materials[index] : default;
                if (changed.Hidden)
                    continue;
                var keyed = KeyOf(scene, material, changed, skinned, surface, slots, true, true, out _, out var finish, out var glass);
                if (!ReferenceEquals(keyed, _asked))
                {
                    if (soon(keyed))
                        _asked = keyed;
                    else
                        all = false;
                }

                // A mirror floor's image and the outline show glass as a usual surface.
                if (glass && (style.Mirror != null || style.Outline > 0))
                    all &= soon(KeyOf(scene, material, changed, skinned, surface, slots, true, false, out _, out _, out _));
                // Shadow maps and picks draw without a finish.
                if (finish != default && shadowed || (finish != default || glass) && style.Pick != null)
                    all &= soon(KeyOf(scene, material, changed, skinned, surface, slots, false, false, out _, out _, out _));
            }

            if (!all)
                Late(o);
        }
    }

    /// <summary>
    /// Vulkan and Metal: the program key of a surface in a view: of the <paramref name="frame"/> (not a shadow map or a
    /// pick), of the blended surfaces in front of what glass shows (<paramref name="glassView"/>); with its cut, its
    /// finish and whether it is drawn as glass there.
    /// </summary>
    public static Slots KeyOf(Scene3D scene, Material3D material, in MaterialOverride changed, bool skinned, Primitive3D surface, Slots slots, bool frame, bool glassView,
        out float cut, out Vector4 finish, out bool glass)
    {
        var keyed = changed.Shaders != null && !changed.Shaders.IsEmpty ? slots.With(changed.Shaders) : slots;
        cut = Shaders3D.CutOf(material, changed, scene, keyed);
        if (cut > 0)
            keyed = keyed.WithCut(true);
        keyed = keyed.Variant(skinned, slots.Shadows, slots.ShadowGrid);
        // Clear coat and brushing show in the frame only: shadow maps and picks keep one group whatever the finish.
        finish = frame ? Finish3D.Of(material, changed) : default;
        if (finish != default)
            keyed = keyed.WithFinish();
        glass = glassView && Finish3D.GlassOf(material, changed).X > 0;
        if (glass)
            keyed = keyed.WithFinish(glass: true);
        if (surface.HasOwnStreams)
            keyed = keyed.WithOwnStreams();
        if (surface.TargetCount > 0)
            keyed = keyed.WithMorph();
        return keyed;
    }

    /// <summary>Every node hidden; one array per length, never written.</summary>
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int, bool[]> Hidden = new();

    static bool[] All(int nodes) => Hidden.GetOrAdd(nodes, static n => Enumerable.Repeat(true, n).ToArray());
}

#nullable disable
using System.Numerics;

namespace DrawnUi.Add3d;

/// <summary>
/// What a control may draw while the GPU driver still builds some of its programs, so no frame waits for the driver:
/// an object shown for the first time is left out until its programs are there; one already on screen keeps its look
/// until the program or the picture of its new one is there, while everything goes on moving; when that look cannot be
/// drawn either (new lights, another antialiasing), the control keeps its last picture. The control asks for frames while
/// <see cref="Waiting"/> and stops when everything is built.
/// </summary>
internal sealed class Ready3D
{
    /// <summary>What a surface is drawn into in a frame: each can need a pipeline of its own.</summary>
    [Flags]
    internal enum Draws
    {
        /// <summary>The frame, as an opaque surface.</summary>
        Opaque = 1,
        /// <summary>The frame, blended over what is there.</summary>
        Blended = 2,
        /// <summary>A shadow map.</summary>
        Shadow = 4,
        /// <summary>The pixel of a tap.</summary>
        Pick = 8,
        /// <summary>With any of these: both its sides show.</summary>
        DoubleSided = 16,
    }

    /// <summary>Kept with an object from frame to frame: the last picture of its control it is in.</summary>
    internal sealed class Seen
    {
        public long Picture;
        /// <summary>The look of that picture, and the model it belongs to.</summary>
        public MaterialOverride[] Shown;
        public Scene3D Scene;
        /// <summary>The look before that one, to write the next one into.</summary>
        public MaterialOverride[] Spare;
        /// <summary>This frame draws it in that look: its new one is not there yet.</summary>
        public bool Keeps;

        /// <summary>
        /// A material to change: in a look of its own while the one it is drawn in is on screen (see <see cref="Shown"/>),
        /// so that one can still be drawn.
        /// </summary>
        public ref MaterialOverride Change(ref MaterialOverride[] materials, int index)
        {
            if (ReferenceEquals(materials, Shown))
            {
                var next = Spare != null && Spare.Length == materials.Length && !ReferenceEquals(Spare, Shown) ? Spare : new MaterialOverride[materials.Length];
                materials.CopyTo(next, 0);
                (materials, Spare) = (next, null);
            }

            return ref materials[index];
        }
    }

    readonly List<int> _late = new();
    bool _frameLate;
    /// <summary>The number of the last picture drawn.</summary>
    long _picture = 1;

    /// <summary>The last frame left something out, or showed the picture before it: another frame is needed.</summary>
    public bool Waiting { get; private set; }

    /// <summary>The target's image holds a finished frame.</summary>
    public bool HasPicture;

    /// <summary>The whole frame is late: nothing of it is drawn.</summary>
    public bool Skips => _frameLate;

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
            if (items[o].Seen.Picture == _picture && !items[o].Seen.Keeps)
                return false;
        _picture++;
        for (var o = 0; o < count; o++)
        {
            var seen = items[o].Seen;
            seen.Picture = _picture;
            if (!ReferenceEquals(seen.Shown, items[o].Materials))
                (seen.Spare, seen.Shown) = (seen.Shown, items[o].Materials);
            seen.Scene = items[o].Scene;
        }

        foreach (var o in _late)
        {
            if (items[o].Seen.Keeps)
                continue;
            items[o].Seen.Picture = 0;
            items[o].Hidden = All(items[o].Scene.Nodes.Length);
        }

        return true;
    }

    /// <summary>
    /// After everything of the frame was asked for, before <see cref="End"/>: an object on screen that waits for its new
    /// look is given the one of the last picture, if <paramref name="drawable"/> says that can be drawn in this frame.
    /// </summary>
    public void KeepLooks<T>(RenderItem[] items, ref T drawable) where T : struct, IDrawable
    {
        foreach (var o in _late)
            items[o].Seen.Keeps = false;
        if (_frameLate)
            return;
        foreach (var o in _late)
        {
            ref var item = ref items[o];
            var (seen, wanted) = (item.Seen, item.Materials);
            if (seen.Keeps || seen.Picture != _picture || seen.Shown == null || ReferenceEquals(seen.Shown, wanted) || !ReferenceEquals(seen.Scene, item.Scene))
                continue;
            item.Materials = seen.Shown;
            seen.Keeps = drawable.Ready(item);
            if (!seen.Keeps)
                item.Materials = wanted;
        }
    }

    internal interface IDrawable
    {
        /// <summary>The programs, the model and the pictures of this item are there.</summary>
        bool Ready(in RenderItem item);
    }

    /// <summary>Vulkan and Metal: what <see cref="Surfaces"/> and <see cref="Uploads"/> ask for, for one item.</summary>
    readonly struct Drawable(Ready3D ready, RenderStyle style, Slots slots, bool shadowed, Func<Slots, Draws, bool> soon, Func<Scene3D, bool> model,
        Func<Image3D, bool> picture) : IDrawable
    {
        public bool Ready(in RenderItem item) => ready.SurfacesOf(item, style, slots, shadowed, soon) && UploadsOf(item, model, picture);
    }

    public void KeepLooks(RenderItem[] items, in RenderStyle style, Slots slots, bool shadowed, Func<Slots, Draws, bool> soon, Func<Scene3D, bool> model,
        Func<Image3D, bool> picture)
    {
        if (_late.Count == 0)
            return;
        var drawable = new Drawable(this, style, slots, shadowed, soon, model, picture);
        KeepLooks(items, ref drawable);
    }

    /// <summary>The model and the pictures on the materials of one item are there.</summary>
    internal static bool UploadsOf(in RenderItem item, Func<Scene3D, bool> model, Func<Image3D, bool> picture) =>
        item.Scene.Prepared && model(item.Scene) & PicturesOf(item, picture);

    static bool PicturesOf(in RenderItem item, Func<Image3D, bool> picture)
    {
        var all = true;
        if (item.Materials != null)
            foreach (var m in item.Materials)
                if (m.Image != null)
                    all &= picture(m.Image.Pixels);
        return all;
    }

    /// <summary>
    /// Asks for the models and pictures of these items, and the pictures the shaders of the view read:
    /// <paramref name="model"/> and <paramref name="picture"/> hand over what this frame has time for and say if it is
    /// all there. Before the programs or after them, never while a frame is being drawn.
    /// </summary>
    public void Uploads(RenderItem[] items, int count, in RenderStyle style, Func<Scene3D, bool> model, Func<Image3D, bool> picture)
    {
        if (style.Shaders != null)
            foreach (var (_, image) in style.Shaders.Images)
                if (!picture(image.Pixels))
                    FrameLate();
        for (var o = 0; o < count; o++)
        {
            // A crowd: one model, asked for once.
            var all = o > 0 && ReferenceEquals(items[o - 1].Scene, items[o].Scene) ? !_modelLate : items[o].Scene.Prepared && model(items[o].Scene);
            _modelLate = !all;
            if (!(all & PicturesOf(items[o], picture)))
                Late(o);
        }
    }

    bool _modelLate;

    /// <summary>The last program asked for: a crowd asks for the same one object after object.</summary>
    Slots _asked;
    Draws _askedDraws;

    /// <summary>
    /// Vulkan and Metal: asks for exactly the programs these surfaces are drawn with, before anything of the frame is
    /// drawn. <paramref name="soon"/> starts one the first time, with what it is drawn into, and says if it can be used now.
    /// </summary>
    public void Surfaces(RenderItem[] items, int count, in RenderStyle style, Slots slots, bool shadowed, Func<Slots, Draws, bool> soon)
    {
        _asked = null;
        for (var o = 0; o < count; o++)
            if (!SurfacesOf(items[o], style, slots, shadowed, soon))
                Late(o);
    }

    bool SurfacesOf(in RenderItem item, in RenderStyle style, Slots slots, bool shadowed, Func<Slots, Draws, bool> soon)
    {
        var scene = item.Scene;
        var all = true;
        foreach (var (index, skinned, surface) in scene.Looks)
        {
            var material = index >= 0 && index < scene.Materials.Length ? scene.Materials[index] : null;
            var changed = item.Materials != null && index >= 0 && index < item.Materials.Length ? item.Materials[index] : default;
            if (changed.Hidden)
                continue;
            var keyed = KeyOf(scene, material, changed, skinned, surface, slots, true, true, out _, out var finish, out var glass);
            var blend = (material?.Blend ?? false) || keyed[Slot.Alpha] != null || Finish3D.GlassOf(material, changed).X > 0;
            // Blended surfaces cast no shadow.
            var others = (shadowed && !blend ? Draws.Shadow : 0) | (style.Pick != null ? Draws.Pick : 0);
            var sides = material?.DoubleSided ?? false ? Draws.DoubleSided : 0;
            // Shadow maps and picks draw without a finish and without glass.
            var plain = finish == default && !glass;
            var draws = (blend ? Draws.Blended : Draws.Opaque) | (plain ? others : 0) | sides;
            if (!ReferenceEquals(keyed, _asked) || draws != _askedDraws)
            {
                if (soon(keyed, draws))
                    (_asked, _askedDraws) = (keyed, draws);
                else
                    all = false;
            }

            // A mirror floor's image and the outline show glass as a usual surface.
            if (glass && (style.Mirror != null || style.Outline > 0))
                all &= soon(KeyOf(scene, material, changed, skinned, surface, slots, true, false, out _, out _, out _), Draws.Blended | sides);
            if (!plain && others != 0)
                all &= soon(KeyOf(scene, material, changed, skinned, surface, slots, false, false, out _, out _, out _), others | sides);
        }

        return all;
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

/// <summary>The app's shaders a GPU refused, with its reason. Nearly always empty.</summary>
internal sealed class Refused3D
{
    readonly List<(Slots Slots, string Error)> _all = new();

    public void Add(Slots slots, string error)
    {
        if (Of(slots) == null)
            _all.Add((slots, error));
    }

    /// <summary>Why the shaders of these slots were refused; null = they were not. The same texts in any variant: the surfaces draw with one of them.</summary>
    public string Of(Slots slots)
    {
        foreach (var (refused, error) in _all)
            if (refused.Texts.AsSpan().SequenceEqual(slots.Texts))
                return error;
        return null;
    }

    public void Clear() => _all.Clear();
}

/// <summary>
/// The time a renderer takes of a frame to hand models and pictures to the GPU: a few milliseconds, the rest follows in
/// the next frames while their control waits for them (<see cref="Ready3D"/>). Shared by all views of a canvas.
/// </summary>
internal sealed class UploadTime
{
    // 120 frames a second leave 8.3 ms: 3 for this, and a pause that tells the next frame from the next view.
    static readonly long Portion = System.Diagnostics.Stopwatch.Frequency * 3 / 1000, Pause = System.Diagnostics.Stopwatch.Frequency * 4 / 1000;
    long _start, _last;

    /// <summary>Tests that look at the first frame: everything goes into it.</summary>
    internal static bool Whole;

    /// <summary>One more piece goes into this frame.</summary>
    public bool Left()
    {
        if (Whole)
            return true;
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (now - _last > Pause)
            _start = _last = now;
        return now - _start < Portion;
    }

    /// <summary>A piece went over.</summary>
    public void Done() => _last = System.Diagnostics.Stopwatch.GetTimestamp();

    bool _wait;

    /// <summary>A new picture begins.</summary>
    public void Frame() => _wait = false;

    /// <summary>
    /// The levels of detail of one more surface go into this picture. Once some had to wait, all others wait too: every
    /// pass of a picture draws a surface in the same level.
    /// </summary>
    public bool Level() => !_wait && !(_wait = !Left());

    /// <summary>The rows of a picture in one piece: 2 MB, about a millisecond on a phone.</summary>
    public static int Rows(Image3D image, int from) => Math.Min(image.Height - from, Math.Max(1, (1 << 21) / (image.Width * 4)));
}

/// <summary>How much of a model is on the GPU: its pictures in order, the one under way by rows, then its surfaces.</summary>
internal abstract class Uploaded3D
{
    // ponytail: a surface goes over in one piece; split its streams if one of several million points ever shows.
    public int Image, Row, Mesh, Surface;

    public bool Complete(Scene3D scene) => Image >= scene.Images.Length && Mesh >= scene.Meshes.Length;

    /// <summary>To the next surface, past meshes without any.</summary>
    public void Next(Scene3D scene)
    {
        if (++Surface < scene.Meshes[Mesh].Length)
            return;
        Surface = 0;
        Mesh++;
        Skip(scene);
    }

    public void Skip(Scene3D scene)
    {
        while (Mesh < scene.Meshes.Length && scene.Meshes[Mesh].Length == 0)
            Mesh++;
    }
}

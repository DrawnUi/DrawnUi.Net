#nullable disable
using System.Numerics;
using AppoMobi.Gestures;
using DrawnUi;
using DrawnUi.Draw;
using SkiaSharp;

namespace DrawnUi.Add3d;

/// <summary>
/// A 3D layer over a 2D game field. Many objects, each a model with its own place, size, facing and animations, are
/// drawn in one pass into one texture; each model is read and uploaded once however many objects use it. Objects are
/// placed in the layer's own points, like sprites: (x, y) is where an object stands (the bottom center of its model),
/// size its height. An object lower on the field is drawn in front. The view is straight on, each object tilted
/// forward by <see cref="Tilt"/> degrees, so a game moves them as it moves 2D sprites. Needs an accelerated canvas.
/// </summary>
public partial class SkiaScene3D : SkiaControl, IPrefetch3D
{
    public SkiaScene3D()
    {
        Add3dSettings.Follow(this);
    }

    /// <summary>A model the layer can place: its scene, the point it stands on and its height at rest.</summary>
    sealed class ModelEntry
    {
        public string Name;
        public Scene3D Scene;
        public Vector3 Anchor;
        public float Height;
    }

    sealed class Object3D
    {
        public readonly Ready3D.Seen Seen = new();

        /// <summary>A material to change.</summary>
        public ref MaterialOverride MaterialAt(int material) => ref Seen.Change(ref Materials, material);
        public string Name;
        public ModelEntry Model;
        public InstancedMesh3D Batch;
        public float X, Y, Size, Facing;
        public bool Visible = true;
        public Player3D Player;
        public MaterialOverride[] Materials;
        public Matrix4x4[] Pose;
        /// <summary>Motion blur: its pose the frame before, null = it was not drawn then.</summary>
        public Matrix4x4[] Before;
        public bool[] Hidden;
        /// <summary>iMouse of its slots: only the touched object's slots see the pointer.</summary>
        public Vector4 Mouse;
        /// <summary>A blob shadow under it in place of its shadow in the maps (<see cref="SetBlobShadow"/>).</summary>
        public bool Blob;
        /// <summary>Placed in world units by <see cref="SetTransform"/> / <see cref="Attach"/>; null = it stands on the field.</summary>
        public Spatial3D Spatial;
        /// <summary>Nodes the app poses over the animation (<see cref="SetNodePose"/>): node, translation, rotation.</summary>
        public List<(int Node, Vector3? T, Quaternion? R)> Offsets;
        /// <summary>Its box in field space this frame (<see cref="BoxOf"/>), made in frame <see cref="BoxFrame"/>.</summary>
        public Vector3 BoxLo, BoxHi;
        public int BoxFrame;
#if BROWSER || OPENTK
        // Panning only changes translation. Reuse rotation and scale at the origin.
        public float CachedTilt = float.NaN, CachedSize, CachedFacing;
        public Matrix4x4 AtOrigin;
#endif
#if BROWSER
        public Vector3 OriginLo, OriginHi;
        public bool HasBounds;
#endif
    }

    sealed class Spatial3D
    {
        /// <summary>Its transform relative to its parent (or the world).</summary>
        public Matrix4x4 Local;
        /// <summary>The object it is attached to, null = none, and that object's node it hangs from (-1 = its origin).</summary>
        public string Parent;
        public int ParentNode = -1;
    }

    /// <summary>Counts renders: an object's box is made once per render however many shadows ask for it.</summary>
    int _boxFrame;

    /// <summary>The object's model box placed in field space, made once per render (the shadows read it per object).</summary>
    (Vector3 Lo, Vector3 Hi) BoxOf(Object3D o)
    {
        if (o.Batch != null)
            return o.Batch.Bounds();
        if (o.BoxFrame != _boxFrame)
        {
#if BROWSER
            if (o.Spatial != null)
            {
                var placement = Placement(o);
                var field = FieldSpace(o);
                Math3D.Multiply(in placement, in field, out var sm);
                (o.BoxLo, o.BoxHi) = Shadows3D.Moved(sm, o.Model.Scene.BoundsMin, o.Model.Scene.BoundsMax);
            }
            else
            {
            if (!o.HasBounds)
            {
                // Placement and FieldSpace have already prepared both turns in Render.
                Math3D.Multiply(in o.AtOrigin, in _fieldTurn, out var m);
                (o.OriginLo, o.OriginHi) = Shadows3D.Moved(m, o.Model.Scene.BoundsMin, o.Model.Scene.BoundsMax);
                o.HasBounds = true;
            }
            o.BoxLo = new(o.OriginLo.X + o.X, o.OriginLo.Y + o.Y, o.OriginLo.Z);
            o.BoxHi = new(o.OriginHi.X + o.X, o.OriginHi.Y + o.Y, o.OriginHi.Z);
            }
#else
            var placement = Placement(o);
            var field = FieldSpace(o);
            Math3D.Multiply(in placement, in field, out var m);
            (o.BoxLo, o.BoxHi) = Shadows3D.Moved(m, o.Model.Scene.BoundsMin, o.Model.Scene.BoundsMax);
#endif
            o.BoxFrame = _boxFrame;
        }
        return (o.BoxLo, o.BoxHi);
    }

    readonly List<ModelEntry> _models = new();
    readonly List<Object3D> _objects = new();
    readonly Dictionary<string, Object3D> _byName = new();
    readonly List<(string Model, string Error)> _errors = new();
    readonly RenderTarget _target = new(nameof(SkiaScene3D));
    RenderItem[] _items = new RenderItem[16];
    /// <summary>Motion blur: the camera of the frame before, null = none.</summary>
    Matrix4x4? _beforeCamera;
    NodeTransform[] _locals = Array.Empty<NodeTransform>();
    ActionOnTickAnimator _loop;
    long _lastNanos;
    /// <summary>Drawn since the last frame tick: a layer that was not (off screen) stops asking for frames.</summary>
    bool _painted;
    float _tilt = 15, _outlineWidth;
    bool _playing = true;
    Look _look;
    /// <summary>Smooth edges: this layer's own choice; null = the app's level.</summary>
    bool? _antialias;
    Color _outlineColor = Colors.Black;

    #region PROPERTIES

    /// <summary>Forward tilt of every object, degrees (15 by default): how much of its top the player sees.</summary>
    public float Tilt
    {
        get => _tilt;
        set
        {
            _tilt = value;
            Update();
        }
    }

    /// <summary>Combine compatible regular objects into instanced draws. Explicit
    /// InstancedMesh3D batches always use their own stream.</summary>
    public bool AutoInstance
    {
        get => _autoInstance;
        set { _autoInstance = value; Update(); }
    }
    bool _autoInstance = true;

    /// <summary>How objects are drawn: Lit (default), Toon or Flat.</summary>
    public Look Look
    {
        get => _look;
        set
        {
            _look = value;
            Update();
        }
    }

    /// <summary>
    /// Smooth 3D edges for this layer only, on or off, whatever the app's level (<see cref="Add3dSettings.Antialias"/>,
    /// 4x by default); see <see cref="SkiaModel3D.Antialias"/>. Reads true when this layer draws smooth edges.
    /// </summary>
    public bool Antialias
    {
        get => Add3dSettings.Samples(_antialias) > 0;
        set
        {
            if (_antialias == value)
                return;
            _antialias = value;
            Update();
        }
    }

    /// <summary>An outline around every shape, in points, like an illustration's stroke (0 = none).</summary>
    public float OutlineWidth
    {
        get => _outlineWidth;
        set
        {
            _outlineWidth = MathF.Max(0, value);
            Update();
        }
    }

    /// <summary>The outline's color (black by default).</summary>
    public Color OutlineColor
    {
        get => _outlineColor;
        set
        {
            _outlineColor = value ?? Colors.Black;
            Update();
        }
    }

    /// <summary>Plays every animation of the layer (on by default); off stops them where they are.</summary>
    public bool IsPlaying
    {
        get => _playing;
        set
        {
            _playing = value;
            Changed();
        }
    }

    /// <summary>The objects' names, in the order they were added.</summary>
    public IReadOnlyList<string> ObjectNames => _objects.Select(o => o.Name).ToArray();

    /// <summary>Models whose files could not be read: the model name and why.</summary>
    public IReadOnlyList<(string Model, string Error)> Errors => _errors;

    /// <summary>The main animation of an object, by name (null when none or no such object).</summary>
    public string CurrentAnimation(string obj)
    {
        if (!_byName.TryGetValue(obj, out var o))
            return null;
        var a = o.Player.Main.Animation;
        return a >= 0 && a < o.Model.Scene.Animations.Length ? o.Model.Scene.Animations[a].Name : null;
    }

    /// <summary>Whether the layer asks for frames now (something moves).</summary>
    public bool IsAnimating => WantsFrames;

    #endregion

    #region EVENTS

    /// <summary>An object's animation played with <see cref="PlayOnce"/> or <see cref="Hold"/> ended: the object's name and the animation's.</summary>
    public event EventHandler<SceneAnimationEnded> AnimationEnded;

    /// <summary>A tap landed on an object (the nearest one under the finger). Taps on empty field go to what is behind the layer.</summary>
    public event EventHandler<SceneHit> Tapped3D;

    #endregion

    #region MODELS

    /// <summary>
    /// A model objects can be made of, by name, from the bytes of a .glb. The same byte array used by other layers or
    /// <see cref="SkiaModel3D"/> controls is read once. A name given again replaces the model.
    /// </summary>
    public SkiaScene3D Model(string name, byte[] glb)
    {
        AddModel(name, Scene3D.Shared(glb, out var error), error);
        return this;
    }

    /// <summary>Prepare a registered model's levels of detail before displaying a large
    /// population. This avoids drawing every copy at full resolution on the first frame.</summary>
    public Task PrepareLevelsAsync(string model)
    {
        var entry = _models.Find(m => m.Name == model)
            ?? throw new ArgumentException("Register the model first.", nameof(model));
        return Lod3D.PrepareAsync(entry.Scene);
    }

    /// <summary>A model made in code (<see cref="Model3D"/>) objects can be made of, by name.</summary>
    public SkiaScene3D Model(string name, Model3D model)
    {
        AddModel(name, model?.ToScene(), model == null ? "no model" : null);
        return this;
    }

    void AddModel(string name, Scene3D scene, string error)
    {
        if (scene == null)
        {
            _errors.Add((name, error));
            Super.Log($"[SkiaScene3D] model {name}: {error}");
            return;
        }
        var (lo, hi) = (scene.BoundsMin, scene.BoundsMax);
        var entry = new ModelEntry
        {
            Name = name,
            Scene = scene,
            Anchor = new Vector3((lo.X + hi.X) * 0.5f, lo.Y, (lo.Z + hi.Z) * 0.5f),
            Height = MathF.Max(hi.Y - lo.Y, 1e-3f),
        };
        var at = _models.FindIndex(m => m.Name == name);
        if (at >= 0)
            _models[at] = entry;
        else
            _models.Add(entry);
        if (_locals.Length < scene.Nodes.Length)
            _locals = new NodeTransform[scene.Nodes.Length];
    }

    #endregion

    #region OBJECTS

    /// <summary>
    /// Places an object made of <paramref name="model"/> (a name given to <see cref="Model(string, byte[])"/>), standing
    /// at (x, y) of the layer in points, <paramref name="size"/> points tall; it loops its model's first animation. The
    /// same name replaces an object. False when there is no such model.
    /// </summary>
    public bool Add(string name, string model, float x, float y, float size)
    {
        var entry = _models.Find(m => m.Name == model);
        if (entry == null)
            return false;
        var scene = entry.Scene;
        var obj = new Object3D
        {
            Name = name,
            Model = entry,
            X = x,
            Y = y,
            Size = size,
            Player = new Player3D(scene),
            Materials = new MaterialOverride[scene.Materials.Length],
            Pose = new Matrix4x4[scene.Nodes.Length],
            Hidden = new bool[scene.Nodes.Length],
        };
        if (_byName.TryGetValue(name, out var old))
        {
            DetachChildren(name);
            _objects[_objects.IndexOf(old)] = obj;
        }
        else
            _objects.Add(obj);
        _byName[name] = obj;
        Changed();
        return true;
    }

    /// <summary>Removes an object; false when there is none such.</summary>
    public bool Remove(string name)
    {
        if (!_byName.ContainsKey(name))
            return false;
        DetachChildren(name);
        _byName.Remove(name, out var obj);
        _objects.Remove(obj);
        Changed();
        return true;
    }

    /// <summary>Removes every object (named so it does not hide SkiaControl.Clear).</summary>
    public void ClearObjects()
    {
        _objects.Clear();
        _byName.Clear();
        Changed();
    }

    /// <summary>Moves an object: where it stands, in the layer's points.</summary>
    public bool SetPosition(string name, float x, float y)
    {
        if (!_byName.TryGetValue(name, out var o) || o.Batch != null)
            return false;
        o.X = x;
        o.Y = y;
        Update();
        return true;
    }

    /// <summary>Turns an object around its vertical axis, degrees (0 = facing the player, 90 = to the right).</summary>
    public bool SetFacing(string name, float degrees)
    {
        if (!_byName.TryGetValue(name, out var o) || o.Batch != null)
            return false;
        o.Facing = degrees;
        Update();
        return true;
    }

    /// <summary>An object's height in points.</summary>
    public bool SetSize(string name, float size)
    {
        if (!_byName.TryGetValue(name, out var o) || o.Batch != null)
            return false;
        o.Size = size;
        Update();
        return true;
    }

    /// <summary>Shows or hides an object (a hidden one asks for no frames).</summary>
    /// <summary>
    /// A blob shadow for one object under <see cref="ShadowQuality3D.Maps"/> (with <c>Shadows</c> on): a soft dark disc on
    /// the ground under it, smaller and lighter as it rises, in place of its shadow from the lights. Under Blob every
    /// object has one, under Off none.
    /// </summary>
    public bool SetBlobShadow(string name, bool on)
    {
        if (!_byName.TryGetValue(name, out var o) || o.Batch != null)
            return false;
        o.Blob = on;
        Update();
        return true;
    }

    public bool SetVisible(string name, bool visible)
    {
        if (!_byName.TryGetValue(name, out var o))
            return false;
        o.Visible = visible;
        Changed();
        return true;
    }

    /// <summary>Loops an object's animation by name, blending into it.</summary>
    public bool Play(string name, string animation) => WithAnimation(name, animation, 0);

    /// <summary>Plays an object's animation once, then back to the loop it played before.</summary>
    public bool PlayOnce(string name, string animation) => WithAnimation(name, animation, 1);

    /// <summary>Plays an object's animation once and holds its last frame.</summary>
    public bool Hold(string name, string animation) => WithAnimation(name, animation, 2);

    /// <summary>An object's animation speed, 1 = as authored (vary it so a crowd does not move in step).</summary>
    public bool SetSpeed(string name, float speed)
    {
        if (!_byName.TryGetValue(name, out var o))
            return false;
        o.Player.Speed = speed;
        return true;
    }

    /// <summary>Recolors one material of one object; null = the file's color.</summary>
    public bool SetMaterialColor(string name, string material, Color color)
    {
        if (!_byName.TryGetValue(name, out var o) || o.Batch != null)
            return false;
        var i = o.Model.Scene.MaterialNamed(material);
        if (i < 0)
            return false;
        o.MaterialAt(i).HasColor = color != null;
        o.MaterialAt(i).Color = color != null ? Math3D.Linear(color) : default;
        Update();
        return true;
    }

    /// <summary>
    /// Puts an image on one material of one object (see <see cref="SkiaModel3D.SetMaterialImage"/>); null = the file's
    /// again. False when there is no such object or material.
    /// </summary>
    public bool SetMaterialImage(string name, string material, Texture3D image)
    {
        if (!_byName.TryGetValue(name, out var o))
            return false;
        var i = o.Model.Scene.MaterialNamed(material);
        if (i < 0)
            return false;
        o.MaterialAt(i).Image = image;
        Update();
        return true;
    }

    /// <summary>Stops or resumes every animation of the layer.</summary>
    public void SetPlaying(bool on) => IsPlaying = on;

    /// <summary>Hold main clip at absolute time in seconds. Play or Hold resumes playback.</summary>
    public bool PoseAt(string name, string animation, float seconds)
    {
        if (!float.IsFinite(seconds) || !_byName.TryGetValue(name, out var o)) return false;
        int index = o.Model.Scene.AnimationNamed(animation);
        if (index < 0) return false;
        var player = o.Player;
        player.Hold(index);
        player.FadeNow();
        player.Main.Time = Math.Clamp(seconds, 0, o.Model.Scene.Animations[index].Duration);
        player.Playing = false;
        Changed();
        return true;
    }

    bool WithAnimation(string name, string animation, int how)
    {
        if (!_byName.TryGetValue(name, out var o))
            return false;
        var a = o.Model.Scene.AnimationNamed(animation);
        if (a < 0)
            return false;
        switch (how)
        {
            case 0: o.Player.Play(a); break;
            case 1: o.Player.PlayOnce(a); break;
            default: o.Player.Hold(a); break;
        }
        Changed();
        return true;
    }

    #endregion

    #region FRAMES

    void Changed()
    {
        UpdateTicking();
        Update();
    }

    bool WantsFrames
    {
        get
        {
            if (SlotsAnimate() || _picks.Busy)
                return true;
            if (!_playing)
                return false;
            foreach (var o in _objects)
                if (Shown(o) && o.Player.Busy)
                    return true;
            return false;
        }
    }

    void UpdateTicking()
    {
        if (Superview == null || IsDisposed)
            return;
        if (WantsFrames)
        {
            _loop ??= new ActionOnTickAnimator(this, Tick);
            if (!_loop.IsRunning)
            {
                _lastNanos = 0;
                _painted = true;
                _loop.Start();
                Superview?.RequestNextFrame();
            }
        }
        else if (_loop is { IsRunning: true })
            _loop.Stop();
    }

    void Tick(long nanos)
    {
        if (!_painted)
        {
            // Not drawn since the last tick (scrolled off screen, under a hidden parent): no frames, time stands still.
            // Drawing it again starts the loop (Paint).
            _loop.Stop();
            return;
        }
        _painted = false;
        var delta = _lastNanos == 0 ? 0 : (nanos - _lastNanos) / 1_000_000_000f;
        _lastNanos = nanos;
        Advance(delta);
        HandlePicks();
        Update();
        if (!WantsFrames)
            _loop?.Stop();
    }

    /// <summary>The objects' animations advance by <paramref name="delta"/> seconds, then the app hears what ended.</summary>
    internal void Advance(float delta)
    {
        if (!_playing)
            return;
        // An index loop: a handler may add or remove objects.
        for (var i = 0; i < _objects.Count; i++)
        {
            var o = _objects[i];
            var ended = o.Player.Advance(o.Model.Scene, delta);
            if (ended >= 0)
                AnimationEnded?.Invoke(this, new SceneAnimationEnded(o.Name, o.Model.Scene.Animations[ended].Name));
        }
    }

    #endregion

    #region DRAWING

    /// <summary>The object's place in the layer: points, y down on the field, nearer the lower it stands.</summary>
    Matrix4x4 Placement(Object3D o)
    {
        if (o.Spatial != null)
            return SpatialPlacement(o);
#if BROWSER || OPENTK
        if (o.CachedTilt != _tilt || o.CachedSize != o.Size || o.CachedFacing != o.Facing)
        {
            o.CachedTilt = _tilt;
            o.CachedSize = o.Size;
            o.CachedFacing = o.Facing;
            o.AtOrigin = AtOrigin(o);
#if BROWSER
            o.HasBounds = false;
#endif
        }
        var b = o.AtOrigin;
#else
        var b = AtOrigin(o);
#endif
        b.M41 += o.X;
        b.M42 -= o.Y;
        b.M43 += o.Y;
        return b;
    }

    Matrix4x4 AtOrigin(Object3D o)
    {
        var scale = o.Size / o.Model.Height;
        // translate(-anchor) * scale * rotateY(facing) * rotateX(tilt) * translate(x, -y, y), multiplied in floats
        var m = Matrix4x4.CreateScale(scale);
        m.M41 = -o.Model.Anchor.X * scale;
        m.M42 = -o.Model.Anchor.Y * scale;
        m.M43 = -o.Model.Anchor.Z * scale;
        var ry = Matrix4x4.CreateRotationY(Math3D.Radians(o.Facing));
        var rx = Matrix4x4.CreateRotationX(Math3D.Radians(_tilt));
        Math3D.Multiply(in m, in ry, out var a);
        Math3D.Multiply(in a, in rx, out var b);
        return b;
    }

    /// <summary>Every node's world matrix of an object, its place included, into its own pose.</summary>
    void Pose(Object3D o)
    {
        var scene = o.Model.Scene;
        var locals = _locals.AsSpan(0, scene.Nodes.Length);
        o.Player.Locals(scene, locals);
        ApplyOffsets(o, locals);
        scene.World(locals, o.Pose, Placement(o));
    }

    /// <summary>A straight-on view of the layer in points, deep enough for any object.</summary>
    Matrix4x4 ViewProjection(float w, float h)
    {
        if (_camera is { } camera)
            return camera.ViewProj(w / MathF.Max(h, 0.001f));
        var depth = (w + h) * 4 + 10_000;
        return Math3D.OrthographicGl(0, w, -h, 0, -depth, depth);
    }

    (float W, float H) SizeInPoints()
    {
        var scale = RenderingScale > 0 ? RenderingScale : 1;
        if (DrawingRect.Width > 0)
            return (DrawingRect.Width / scale, DrawingRect.Height / scale);
        return ((float)MeasuredSize.Units.Width, (float)MeasuredSize.Units.Height);
    }

    /// <summary>The nearest object surface under a point of the layer (points from its corner), null when none.</summary>
    public SceneHit HitTest(float x, float y)
    {
        var (w, h) = SizeInPoints();
        if (w <= 0 || h <= 0)
            return null;
        var (from, dir) = Scene3D.Ray(ViewProjection(w, h), x / w, y / h);
        SceneHit best = null;
        var bestDistance = float.MaxValue;
        foreach (var o in _objects)
        {
            if (!Shown(o))
                continue;
            if (o.Batch != null)
                continue;
            Pose(o);
            var scene = o.Model.Scene;
            if (scene.RayHit(o.Pose, o.Hidden, o.Materials, from, dir, out var node, out var primitive, out var t, out var normal, out var uv, o.Player.Morph) && t < bestDistance)
            {
                bestDistance = t;
                best = new SceneHit(o.Name, scene.Nodes[node].Name, scene.MaterialOf(node, primitive)) { Normal = normal, Uv = uv };
            }
        }
        return best;
    }

    /// <summary>Where a gesture is inside this control, in points from its corner (as GetOffsetInsideControlInPoints).</summary>
    SKPoint PointInside(GestureEventProcessingInfo apply)
    {
        var offset = TranslateInputCoords(apply.ChildOffset, false);
        return new SKPoint((float)((apply.MappedLocation.X + offset.X) / RenderingScale - X), (float)((apply.MappedLocation.Y + offset.Y) / RenderingScale - Y));
    }

    /// <inheritdoc />
    public override ISkiaGestureListener ProcessGestures(SkiaGesturesParameters args, GestureEventProcessingInfo apply)
    {
        PointerForSlots(args, apply);
        if (Tapped3D != null && args.Type == TouchActionResult.Tapped)
        {
            var at = PointInside(apply);
            if (TapOnGpu(at))
                return this;
            var hit = HitTest(at.X, at.Y);
            if (hit != null)
            {
                Tapped3D?.Invoke(this, hit);
                return this;
            }
        }
        return base.ProcessGestures(args, apply);
    }

    /// <inheritdoc />
    protected override void Paint(DrawingContext ctx)
    {
        base.Paint(ctx);
        var dest = ctx.Destination;
        int w = (int)MathF.Round(dest.Width), h = (int)MathF.Round(dest.Height);
        if (w <= 0 || h <= 0 || _objects.Count == 0 && _particles == null)
            return;
        _painted = true;
        _frameNanos = ctx.Context.FrameTimeNanos;
        if (WantsFrames && _loop is not { IsRunning: true })
            UpdateTicking();
        var gr = Superview?.GetGRContext();
        if (gr == null)
            return;
        // Nothing changed since the last render (a parent redraws: the page scrolls, a sibling moves): its image
        // again, no 3D pass (as SkiaModel3D).
        var (rw, rh) = Add3dSettings.Scaled(w, h);
        if (!_stale && _target.Image != null && _target.Context == gr && _target.Width == rw && _target.Height == rh)
        {
            Renderer3D.Show(this, ctx.Context.Canvas, _target.Image, ref _copy, false, dest.Left, dest.Top, w, h);
            return;
        }
        var image = Render(gr, rw, rh, ctx.Scale * rw / w);
        if (image != null)
            Renderer3D.Show(this, ctx.Context.Canvas, image, ref _copy, true, dest.Left, dest.Top, w, h);
        else if (_target.NoView)
        {
            _target.NoView = false;
            _target.Missing.AskAgain(this);
        }

        // Another frame of it is needed.
        if (_stale)
            Surface3D.NextFrame(this);
    }

    SKImage Render(GRContext gr, int w, int h, float scale)
    {
        _stale = false;
        _gpuReady = true;
        _boxFrame++;
        var count = 0;
        // Motion blur: where each object was the frame before, if it was drawn then.
        var blur = _surface?.MotionBlur != null;
        for (var k = 0; k < _objects.Count; k++)
        {
            var o = _objects[k];
            if (!Shown(o))
                continue;
            if (o.Batch != null)
                PrepareInstances(o);
            else
                Pose(o);
            if (count == _items.Length)
                Array.Resize(ref _items, count * 2);
            _items[count++] = new RenderItem { Seen = o.Seen, Morph = o.Player.Morph, Batch = o.Batch, Scene = o.Model.Scene, Pose = o.Pose, Before = blur ? o.Before : null, Hidden = o.Hidden, Materials = o.Materials, Field = FieldSpace(o), Mouse = o.Mouse, Key = k, Blob = Blobbed(o) };
        }
        scale = MathF.Max(scale, 0.1f);
        var viewProj = ViewProjection(w / scale, h / scale);
        var selected = _selection is { } sel ? _objects.IndexOf(sel.Object) : -1;
        var style = DaylightStyle((selected >= 0 ? _selection.Value.Width : _outlineWidth) * scale, count, w, h, viewProj);
        if (selected >= 0)
        {
            style.OutlineColor = Math3D.Srgb(_selection.Value.Color);
            style.OutlineTarget = (selected, _selection.Value.Node);
        }
        style.DisableAutoInstance = !_autoInstance;
        // Taps and the pointer on moved surfaces: picked on the GPU after this frame, where they were drawn.
        var pick = _picks.Next(w, h);
        style.Pick = pick;
        style.Before = blur ? _beforeCamera : null;
        if (_particles != null)
            count = AddParticles(count, w / scale, h / scale, viewProj);
        var image = Renderer3D.Draw(Superview, gr, _target, _items, count, style, viewProj, w, h);
        // Nothing asked or in flight: no answers to take (no delegates made per frame).
        if (pick != null || _picks.Busy)
            AfterPick(pick, w, h);
        _surface?.Drawn(gr, LabeledMaterials());
        // A move blurred this frame: one more once it stops, so the still image is sharp. Programs still being built: what
        // is left out comes as soon as they are there.
        if (KeepBefore(blur, viewProj) | _target.Ready.Waiting)
            _stale = true;
        // The items keep no objects alive past the frame.
        Array.Clear(_items, 0, count);
        return image;
    }

    /// <summary>After a frame: keeps the camera and the drawn objects' poses (forgets them without blur); true when something moved.</summary>
    bool KeepBefore(bool blur, in Matrix4x4 viewProj)
    {
        var moved = blur && _beforeCamera is { } was && was != viewProj;
        _beforeCamera = blur ? viewProj : null;
        foreach (var o in _objects)
        {
            if (!blur || !Shown(o))
            {
                o.Before = null;
                continue;
            }
            moved |= o.Before != null && !o.Before.AsSpan().SequenceEqual(o.Pose);
            if (o.Before == null || o.Before.Length != o.Pose.Length)
                o.Before = new Matrix4x4[o.Pose.Length];
            o.Pose.CopyTo(o.Before, 0);
        }
        return moved;
    }

    bool _gpuReady, _queued;
    SKImage _copy;

    bool IPrefetch3D.GpuReady => _gpuReady;

    bool IPrefetch3D.Prefetch(GRContext gr)
    {
        int w = (int)MathF.Round(MeasuredSize.Pixels.Width), h = (int)MathF.Round(MeasuredSize.Pixels.Height);
        if ((_objects.Count > 0 || _particles != null) && !_gpuReady && w > 0 && h > 0 && !float.IsInfinity(MeasuredSize.Pixels.Width) && !float.IsInfinity(MeasuredSize.Pixels.Height))
        {
            var (rw, rh) = Add3dSettings.Scaled(w, h);
            Render(gr, rw, rh, RenderingScale * rw / w);
            // Nothing of it is missing any more, or once again after the next frame.
            _gpuReady = !_target.Ready.Waiting;
            return !_gpuReady;
        }

        return false;
    }

    /// <inheritdoc />
    protected override void OnMeasured()
    {
        base.OnMeasured();
        // Rendered ahead once it comes near the screen (Prefetch3D).
        if (!_queued && !_gpuReady)
            _queued = Prefetch3D.Add(this);
    }

    /// <summary>Something it draws changed since its last render: the next paint renders.</summary>
    bool _stale = true;

    /// <inheritdoc />
    public override void Update()
    {
        _stale = true;
        base.Update();
    }

    CanvasWatch _watch;

    /// <inheritdoc />
    public override void SuperViewChanged()
    {
        base.SuperViewChanged();
        // its GPU images go the moment its canvas leaves the screen
        (_watch ??= new CanvasWatch(_target, () => _stale = true)).Follow(Superview);
        _surface?.Follow(Superview);
    }

    /// <inheritdoc />
    public override void OnDisposing()
    {
        _watch?.Follow(null);
        _surface?.Follow(null);
        _loop?.Dispose();
        _loop = null;
        _copy?.Dispose();
        _copy = null;
        Renderer3D.Release(_target);
        base.OnDisposing();
    }

    #endregion
}

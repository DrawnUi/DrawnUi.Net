#nullable disable
using System.Net.Http;
using System.Numerics;
using AppoMobi.Gestures;
using DrawnUi;
using DrawnUi.Draw;
using SkiaSharp;

namespace DrawnUi.Add3d;

/// <summary>
/// A glTF 2.0 scene (.glb) drawn in real 3D inside a DrawnUI screen: depth buffer, a light, base colors and color
/// textures, skeleton animations. Drawn with the GPU context Skia uses into a texture the control then shows, so layout,
/// gestures and everything drawn around it work as for any control. The app drives it: animations looped
/// (<see cref="Play"/>), played once and back (<see cref="PlayOnce"/>), held (<see cref="Hold"/>), layered
/// (<see cref="PlayLayer"/>), cross-faded; nodes and materials by name; taps that tell what was hit
/// (<see cref="Tapped3D"/>). Drag to turn it. Needs an accelerated canvas (RenderingMode Accelerated), and no
/// image cache on it or above it.
/// </summary>
public partial class SkiaModel3D : SkiaControl, IPrefetch3D
{
    /// <summary>A node's own transform set from code: it replaces what the file and the animations give that part.</summary>
    struct NodeOverride
    {
        public bool HasT, HasR, HasS, Hidden;
        public Vector3 T, S;
        public Quaternion R;
    }

    Scene3D _scene;
    Player3D _player;
    readonly RenderTarget _target = new(nameof(SkiaModel3D));
    NodeOverride[] _nodes;
    MaterialOverride[] _materials;
    NodeTransform[] _locals;
    Matrix4x4[] _pose;
    bool[] _ownHidden, _hidden;
    string _source;
    int _loadVersion;
    /// <summary>The leaning toward the pointer (<see cref="TiltToPointer"/>): degrees at the edge, the pointer's place from -1 to 1, on or not.</summary>
    float _tilt, _tiltX, _tiltY;
    bool _tiltOn;
    /// <summary>The view at the last <see cref="ViewChanged"/>.</summary>
    float _shownYaw = float.NaN, _shownPitch, _shownZoom;
    readonly RenderItem[] _items = new RenderItem[1 + Particles3D.MaxKinds];
    readonly Ready3D.Seen _seen = new();

    /// <summary>A material to change.</summary>
    ref MaterialOverride MaterialAt(int material) => ref _seen.Change(ref _materials, material);
    readonly Before3D _before = new();
    bool _hiddenDirty = true;
    ActionOnTickAnimator _loop;
    long _lastNanos;
    bool _drawn;
    string _animation;
    float _yaw = 20, _pitch = 10, _autoRotate, _zoom = 1, _outlineWidth;
    bool _orbit = true;
    /// <summary>The view the app set last (the one <see cref="ResetView"/> glides back to).</summary>
    float _homeYaw = 20, _homePitch = 10, _homeZoom = 1;
    /// <summary>The glide back to the home view, 0 to 1 (1 = none running), and where it started.</summary>
    float _reset = 1, _fromYaw, _fromPitch, _fromZoom;
    bool _pinchZoom, _resetOnDoubleTap, _lockPitch;
    /// <summary>Turns on after a drag is let go (<see cref="Fling"/>): degrees per second, slowing as a scroll does.</summary>
    bool _fling;
    float _flingYaw, _flingPitch;
    /// <summary>The way the automatic turn goes: 1 as the app set it, -1 after a fling the other way (it follows the
    /// last swipe, so a fling slows into the turn instead of stopping and turning back).</summary>
    float _autoDirection = 1;
    bool _dragged;
    readonly VelocityAccumulator _velocity = new();
    float _minZoom = 0.5f, _maxZoom = 2.5f;
    /// <summary>This gesture's drag: 0 not decided yet, 1 turns the model, 2 left to the parent (vertical, pitch locked).</summary>
    int _panAxis;
    /// <summary>The pinch so far as one factor (0 = no pinch going on), and the zoom it started from.</summary>
    double _pinch;
    float _pinchFrom;
    /// <summary>The gesture going on has had two fingers or more.</summary>
    bool _multiTouch;
    long _lastTapNanos;
    /// <summary>Drawn since the last frame tick: a model that was not (off screen) stops asking for frames.</summary>
    bool _painted;
    /// <summary>Something changed since the last 3D render (every change calls Update); false = its image can be shown again.</summary>
    bool _stale = true;
    Look _look;
    /// <summary>Smooth edges: this control's own choice; null = the app's level.</summary>
    bool? _antialias;
    Color _outlineColor = Colors.Black;

    /// <summary>
    /// A scene from the bytes of a .glb (or a .gltf with its buffers embedded). It plays its first animation in a
    /// loop; drags turn it. Controls showing the same byte array share one copy, read once.
    /// </summary>
    public SkiaModel3D(byte[] glb) : this(Scene3D.Shared(glb, out var error), error)
    {
    }

    /// <summary>A model made in code (<see cref="Model3D"/>): smooth shapes, flat colors. Same as the other otherwise.</summary>
    public SkiaModel3D(Model3D model) : this(model?.ToScene(), model == null ? "no model" : null)
    {
    }

    /// <summary>An empty model that shows the .glb its <see cref="Source"/> names once it is loaded.</summary>
    public SkiaModel3D() : this((Scene3D)null, null)
    {
    }

    SkiaModel3D(Scene3D scene, string error)
    {
        _player = new Player3D(null);
        Add3dSettings.Follow(this);
        Attach(scene);
        Error = error;
        if (error != null)
            Super.Log($"[SkiaModel3D] {error}");
    }

    /// <summary>Shows a scene: its own pose, node and material slots; the playing state and speed carry over.</summary>
    void Attach(Scene3D scene)
    {
        var old = _player;
        _scene = scene;
        _player = new Player3D(scene) { Playing = old.Playing, Speed = old.Speed, Fade = old.Fade };
        var nodes = scene?.Nodes.Length ?? 0;
        _nodes = new NodeOverride[nodes];
        _locals = new NodeTransform[nodes];
        _pose = new Matrix4x4[nodes];
        _ownHidden = new bool[nodes];
        _hidden = new bool[nodes];
        _hiddenDirty = true;
        _materials = new MaterialOverride[scene?.Materials.Length ?? 0];
        if (scene != null && _animation != null && scene.AnimationNamed(_animation) is var a and >= 0)
        {
            _player.Play(a);
            _player.FadeNow();
        }
    }

    #region PROPERTIES

    /// <summary>The file could not be read, or loading <see cref="Source"/> failed: why (null when it was read).</summary>
    public string Error { get; private set; }

    /// <summary>
    /// The .glb to show, loaded in the background: a file shipped with the app (a name or path, as for images) or an
    /// http(s) address. <see cref="LoadState"/> and <see cref="LoadStateChanged"/> follow it; the app draws its own
    /// placeholder and error from them (the reason is in <see cref="Error"/>). Node and material changes made before
    /// the model is ready do not carry over: make them on Ready. Same as DrawnUI for Rust's source.
    /// </summary>
    public string Source
    {
        get => _source;
        set
        {
            _source = value;
            _ = Load(value, ++_loadVersion);
        }
    }

    /// <summary>Where loading <see cref="Source"/> stands; Ready for a model given as bytes or made in code,
    /// also when the bytes could not be read: check <see cref="Error"/> for those.</summary>
    public LoadState3D LoadState { get; private set; } = LoadState3D.Ready;

    /// <summary>Loading <see cref="Source"/> started (Loading), ended (Ready), or failed (Failed, the reason in <see cref="Error"/>).</summary>
    public event EventHandler<LoadState3D> LoadStateChanged;

    void SetLoadState(LoadState3D state)
    {
        if (LoadState == state)
            return;
        LoadState = state;
        LoadStateChanged?.Invoke(this, state);
    }

    /// <summary>Tests: the thread that read the last file from <see cref="Source"/>.</summary>
    internal static int ReadThread;

    static Scene3D Read(byte[] bytes, out string problem)
    {
        ReadThread = System.Environment.CurrentManagedThreadId;
        return Scene3D.Shared(bytes, out problem);
    }

    /// <summary>Files being read now: views that ask for the same one meanwhile wait for it and share its scene.</summary>
    static readonly Dictionary<string, Task<(Scene3D Scene, string Problem)>> Reading = new();

    static Task<(Scene3D Scene, string Problem)> ReadSource(string source)
    {
        // nothing to share: it says at once that there is no file
        if (source == null)
            return ReadFile(null);
        lock (Reading)
        {
            if (Reading.TryGetValue(source, out var running))
                return running;
            var task = ReadFile(source);
            if (task.IsCompleted)
                return task;
            Reading[source] = task;
            task.ContinueWith(_ =>
            {
                lock (Reading)
                    Reading.Remove(source);
            }, TaskContinuationOptions.ExecuteSynchronously);
            return task;
        }
    }

    static async Task<(Scene3D Scene, string Problem)> ReadFile(string source)
    {
        byte[] bytes = null;
        string problem = null;
        try
        {
            using var stream = await SkiaImageManager.OpenStreamAsync(source);
            if (stream == null)
                problem = "no file";
            else
            {
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy);
                bytes = copy.ToArray();
            }
        }
        catch (HttpRequestException e)
        {
            problem = e.StatusCode is { } code ? $"the server answered {(int)code} {code}" : "there was no answer from the server";
        }
        catch (Exception e)
        {
            problem = e.Message;
        }
        Scene3D scene = null;
        if (bytes != null)
        {
            // Read on a pool thread, never the UI thread (a city's textures take most of a second on a phone);
            // the browser has one thread and reads in place.
            if (OperatingSystem.IsBrowser())
                scene = Read(bytes, out problem);
            else
                (scene, problem) = await Task.Run(() => (Read(bytes, out var why), why));
            if (scene != null)
                scene.Name = source;
        }
        return (scene, problem);
    }

    async Task Load(string source, int version)
    {
        SetLoadState(LoadState3D.Loading);
        var (scene, problem) = await ReadSource(source);
        // The scene goes in before the next frame draws, on the drawing thread.
        SafeAction(() =>
        {
            if (version != _loadVersion || IsDisposed)
                return;
            if (scene == null)
            {
                Error = problem ?? "the file could not be read";
                Super.Log($"[SkiaModel3D] {source}: {Error}");
                Attach(null);
                SetLoadState(LoadState3D.Failed);
            }
            else
            {
                Error = null;
                Attach(scene);
                SetLoadState(LoadState3D.Ready);
            }
            Changed();
        });
    }

    /// <summary>
    /// Leans the model toward the mouse over it or the finger on it, up to this many degrees at the control's edge
    /// (0 = off, the default); it glides home when the pointer leaves or the finger lifts. On, drags do not turn it.
    /// The app may move the home view meanwhile (a card flip animates Yaw) and the lean follows.
    /// </summary>
    public float TiltToPointer
    {
        get => _tilt;
        set
        {
            _tilt = MathF.Max(0, value);
            ReceivesHover = _tilt > 0;
            if (_tilt == 0)
                _tiltOn = false;
            Changed();
        }
    }

    /// <summary>The names of the scene's animations, in file order.</summary>
    public IReadOnlyList<string> Animations => _scene?.Animations.Select(a => a.Name).ToArray() ?? Array.Empty<string>();

    /// <summary>The names of the scene's nodes (objects, bones, cameras), in file order.</summary>
    public IReadOnlyList<string> NodeNames => _scene?.Nodes.Select(n => n.Name).ToArray() ?? Array.Empty<string>();

    /// <summary>The names of the scene's materials (its parts by look), in file order.</summary>
    public IReadOnlyList<string> MaterialNames => _scene?.Materials.Select(m => m.Name).ToArray() ?? Array.Empty<string>();

    /// <summary>The main animation playing, by name (null when none).</summary>
    public string CurrentAnimation =>
        _scene != null && _player.Main.Animation >= 0 && _player.Main.Animation < _scene.Animations.Length
            ? _scene.Animations[_player.Main.Animation].Name
            : null;

    /// <summary>
    /// The animation it loops from the start, by name (glTF animation name); the first one when not set. Set later,
    /// it plays it, blending into it.
    /// </summary>
    public string Animation
    {
        get => _animation;
        set
        {
            _animation = value;
            var i = _scene?.AnimationNamed(value) ?? -1;
            if (i < 0)
                return;
            var playing = _player.Playing;
            _player.Play(i);
            if (!_drawn)
            {
                // The start pose: no fade, and playing only when the app did not say otherwise.
                _player.FadeNow();
                _player.Playing = playing;
            }
            Changed();
        }
    }

    /// <summary>Plays the animations (on by default); off stops them where they are.</summary>
    public bool IsPlaying
    {
        get => _player.Playing;
        set
        {
            _player.Playing = value;
            Changed();
        }
    }

    /// <summary>Animation speed, 1 = as authored.</summary>
    public float Speed
    {
        get => _player.Speed;
        set => _player.Speed = value;
    }

    /// <summary>How long one animation blends into the next, milliseconds (250 by default, 0 = cut).</summary>
    public float CrossfadeMs
    {
        get => _player.Fade * 1000;
        set => _player.Fade = MathF.Max(0, value) / 1000;
    }

    /// <summary>Turns the scene by itself, degrees per second (0 = still).</summary>
    public float AutoRotate
    {
        get => _autoRotate;
        set
        {
            _autoRotate = value;
            Changed();
        }
    }

    /// <summary>The view's turn around the vertical axis, degrees (20 by default).</summary>
    public float Yaw
    {
        get => _yaw;
        set
        {
            _yaw = _homeYaw = value;
            Update();
        }
    }

    /// <summary>The view's tilt, degrees (10 by default).</summary>
    public float Pitch
    {
        get => _pitch;
        set
        {
            _pitch = _homePitch = value;
            Update();
        }
    }

    /// <summary>Distance as a factor of the one that fits the scene (1 = fits, below 1: closer).</summary>
    public float Zoom
    {
        get => _zoom;
        set
        {
            _zoom = _homeZoom = MathF.Max(0.05f, value);
            Update();
        }
    }

    float _frameMargin;

    /// <summary>
    /// Room kept around the model's resting box, in the model's own units, for parts that move past it (dice that
    /// tumble and hop, a character's swinging arms): the view backs off so they stay in sight. 0 by default.
    /// </summary>
    public float FrameMargin
    {
        get => _frameMargin;
        set
        {
            _frameMargin = MathF.Max(0, value);
            Update();
        }
    }

    /// <summary>Drags turn the scene (on by default).</summary>
    public bool Orbit
    {
        get => _orbit;
        set => _orbit = value;
    }

    /// <summary>
    /// A drag that is let go keeps the model turning, slowing down as a scroll does after a swipe (off by default). A
    /// finger put down stops it.
    /// </summary>
    public bool Fling
    {
        get => _fling;
        set
        {
            _fling = value;
            if (!value)
                StopFling();
        }
    }

    /// <summary>Turns the model on by itself from these speeds (degrees per second) until it slows to a stop.</summary>
    internal void StartFling(float yawPerSecond, float pitchPerSecond)
    {
        if (_autoRotate != 0 && MathF.Abs(yawPerSecond) > MathF.Abs(_autoRotate))
            _autoDirection = MathF.Sign(yawPerSecond) * MathF.Sign(_autoRotate);
        _flingYaw = yawPerSecond - _autoDirection * _autoRotate;
        _flingPitch = _lockPitch ? 0 : pitchPerSecond;
        Changed();
    }

    void StopFling()
    {
        _flingYaw = 0;
        _flingPitch = 0;
    }

    /// <summary>The scroll's deceleration: the speed keeps this share of itself each millisecond.</summary>
    const float FlingDeceleration = 0.998f;

    /// <summary>
    /// Two fingers pinching and Ctrl (Cmd) + mouse wheel zoom the view, between <see cref="MinZoom"/> and
    /// <see cref="MaxZoom"/> (off by default). A plain wheel over the model still scrolls the page.
    /// </summary>
    public bool PinchZoom
    {
        get => _pinchZoom;
        set => _pinchZoom = value;
    }

    /// <summary>The nearest a pinch or the wheel brings the view, as a <see cref="Zoom"/> factor (0.5 by default).</summary>
    public float MinZoom
    {
        get => _minZoom;
        set => _minZoom = MathF.Max(0.05f, value);
    }

    /// <summary>The farthest a pinch or the wheel takes the view, as a <see cref="Zoom"/> factor (2.5 by default).</summary>
    public float MaxZoom
    {
        get => _maxZoom;
        set => _maxZoom = MathF.Max(0.05f, value);
    }

    /// <summary>Two taps in a row glide the view back home (<see cref="ResetView"/>); off by default.</summary>
    public bool ResetOnDoubleTap
    {
        get => _resetOnDoubleTap;
        set => _resetOnDoubleTap = value;
    }

    /// <summary>
    /// Drags turn the model only around its vertical axis, and a drag that starts vertical is left to the parent, also
    /// outside a scroll (off by default). Inside a vertical <see cref="SkiaScroll"/> a drag that starts vertical always
    /// scrolls; without LockPitch a sideways one turns and tilts the model.
    /// </summary>
    public bool LockPitch
    {
        get => _lockPitch;
        set => _lockPitch = value;
    }

    /// <summary>How it is drawn: Lit (default), Toon or Flat.</summary>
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
    /// Smooth 3D edges for this control only, on (4x multisampling, or the most the GPU offers) or off, whatever the
    /// app's level (<see cref="Add3dSettings.Antialias"/>, 4x by default). Reads true when this control draws smooth
    /// edges. On desktop and in the browser smoothing takes GPU memory (a 300 x 200 point control at 3x and 4x: about
    /// 13 MB more). Can be switched at any time.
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

    #endregion

    #region EVENTS

    /// <summary>An animation played with <see cref="PlayOnce"/> or <see cref="Hold"/> ended: its name.</summary>
    public event EventHandler<string> AnimationEnded;

    /// <summary>
    /// The view moved (turn, tilt or zoom: a drag, the auto rotation, a pinch, a reset, the app), at most once per
    /// frame, raised as the model draws: the place to move labels kept on its points (<see cref="ScreenPosition"/>).
    /// </summary>
    public event EventHandler ViewChanged;

    /// <summary>
    /// A tap landed on the scene's surface (not on empty space around it): the node, the material and the point it hit.
    /// </summary>
    public event EventHandler<ModelHit> Tapped3D;

    /// <summary>When a tap happened: its arrival from the platform, or now for a gesture made in code.</summary>
    static long TapTime(SkiaGesturesParameters args) => args.ArrivedTimeNanos != 0 ? args.ArrivedTimeNanos : Super.GetCurrentTimeNanos();

    #endregion

    #region METHODS

    /// <summary>Loops the animation with this name, blending into it; false when the scene has none such.</summary>
    public bool Play(string name) => WithAnimation(name, 0);

    /// <summary>
    /// Plays the animation with this name once, then blends back into the looping one that played before it (an
    /// attack, then idle again); <see cref="AnimationEnded"/> hears its end. With nothing looping before, it holds its
    /// last frame (a death). False when there is none such.
    /// </summary>
    public bool PlayOnce(string name) => WithAnimation(name, 1);

    /// <summary>Plays the animation once and stays on its last frame; nothing goes back. False when there is none such.</summary>
    public bool Hold(string name) => WithAnimation(name, 2);

    /// <summary>
    /// Loops another animation together with the main one (another object of the scene: a coin spinning while the
    /// boss attacks). False when the scene has none such.
    /// </summary>
    public bool PlayLayer(string name) => WithAnimation(name, 3);

    /// <summary>Stops an animation started with <see cref="PlayLayer"/>.</summary>
    public void StopLayer(string name) => WithAnimation(name, 4);

    /// <summary>
    /// Limits the layer playing this animation to these nodes (bones) and everything under them: a wing flap on the
    /// wings while the main animation walks. No nodes lifts the limit. Set before or while it plays. False when the
    /// scene has no such animation or a node is missing.
    /// </summary>
    public bool SetLayerMask(string name, params string[] nodes)
    {
        var scene = _scene;
        var animation = scene?.AnimationNamed(name) ?? -1;
        if (animation < 0)
            return false;
        bool[] mask = null;
        if (nodes is { Length: > 0 })
        {
            var own = new bool[scene.Nodes.Length];
            foreach (var node in nodes)
            {
                var i = scene.NodeNamed(node);
                if (i < 0)
                    return false;
                own[i] = true;
            }
            mask = new bool[own.Length];
            scene.Hidden(own, mask);
        }
        _player.Mix(animation).Mask = mask;
        Changed();
        return true;
    }

    /// <summary>How much of the layer playing this animation shows over what plays below, 0 to 1 (1 = all).</summary>
    public bool SetLayerWeight(string name, float weight) => WithMix(name, m => m.Weight = weight);

    /// <summary>
    /// Adds the layer playing this animation to what plays below: its change from its own first frame (a breath or a
    /// lean over any walk), as three.js' additive clips.
    /// </summary>
    public bool SetLayerAdditive(string name, bool additive) => WithMix(name, m => m.Additive = additive);

    bool WithMix(string name, Action<LayerMix> set)
    {
        var i = _scene?.AnimationNamed(name) ?? -1;
        if (i < 0)
            return false;
        set(_player.Mix(i));
        Changed();
        return true;
    }

    /// <summary>
    /// Glides the view (turn, tilt, zoom) back to the one the app set last through <see cref="Yaw"/>, <see cref="Pitch"/>
    /// and <see cref="Zoom"/>, in 300 ms; drags and pinches never change that home view.
    /// </summary>
    public void ResetView()
    {
        _fromYaw = _yaw;
        _fromPitch = _pitch;
        _fromZoom = _zoom;
        _reset = 0;
        Changed();
    }

    /// <summary>
    /// Where a point of the scene (scene units, the space of <see cref="ModelHit.Point"/>) shows in this control now:
    /// points from its top left, and <see cref="PointOnScreen.Occluded"/> when the model's own surface hides it (a ray
    /// from the eye to the point meets the model first). Null with no scene, before the control has a size, or for a
    /// point behind the eye. Call it each frame to keep a label on a point of a turning model.
    /// </summary>
    public PointOnScreen? ScreenPosition(Vector3 point)
    {
        if (_scene == null)
            return null;
        var (w, h) = SizeInPoints();
        if (w <= 0 || h <= 0)
            return null;
        var camera = ViewCamera(w, h);
        var clip = Math3D.Transform(new Vector4(point, 1), camera);
        if (clip.W <= 1e-6f)
            return null;
        float fx = (clip.X / clip.W + 1) * 0.5f, fy = (1 - clip.Y / clip.W) * 0.5f;
        ComputePose();
        var (from, dir) = Scene3D.Ray(camera, fx, fy);
        // A point on the surface must not hide behind itself: half a percent of the model's size.
        var near = (_scene.BoundsMax - _scene.BoundsMin).Length() * 0.005f;
        var occluded = _scene.RayBlocked(_pose, _hidden, _materials, from, dir, Vector3.Distance(from, point) - near);
        return new PointOnScreen(fx * w, fy * h, occluded);
    }

    /// <summary>Shows or hides a node by name, with what hangs under it. False when there is none such.</summary>
    public bool SetNodeVisible(string name, bool visible)
    {
        var i = NodeIndex(name);
        if (i < 0)
            return false;
        _nodes[i].Hidden = !visible;
        _hiddenDirty = true;
        Update();
        return true;
    }

    /// <summary>Moves a node by name: its own position, in its parent's units. It replaces what the file and the animations give it.</summary>
    public bool SetNodeTranslation(string name, float x, float y, float z)
    {
        var i = NodeIndex(name);
        if (i < 0)
            return false;
        _nodes[i].HasT = true;
        _nodes[i].T = new Vector3(x, y, z);
        Update();
        return true;
    }

    /// <summary>Turns a node by name: rotations around x, y, z in degrees (applied in that order).</summary>
    public bool SetNodeRotation(string name, float x, float y, float z)
    {
        var i = NodeIndex(name);
        if (i < 0)
            return false;
        _nodes[i].HasR = true;
        _nodes[i].R = Math3D.Euler(x, y, z);
        Update();
        return true;
    }

    /// <summary>Turns a node by name with a quaternion (a turn worked out in code, such as a physics step).</summary>
    public bool SetNodeRotation(string name, Quaternion rotation)
    {
        var i = NodeIndex(name);
        if (i < 0)
            return false;
        _nodes[i].HasR = true;
        _nodes[i].R = rotation;
        Update();
        return true;
    }

    /// <summary>Scales a node by name.</summary>
    public bool SetNodeScale(string name, float x, float y, float z)
    {
        var i = NodeIndex(name);
        if (i < 0)
            return false;
        _nodes[i].HasS = true;
        _nodes[i].S = new Vector3(x, y, z);
        Update();
        return true;
    }

    /// <summary>Gives a node back what the file and the animations say: position, turn, scale, shown.</summary>
    public bool ResetNode(string name)
    {
        var i = NodeIndex(name);
        if (i < 0)
            return false;
        _nodes[i] = default;
        _hiddenDirty = true;
        Update();
        return true;
    }

    /// <summary>
    /// Recolors a material by name (a part of the model: skin, armor); null = the file's color. A texture is tinted by
    /// it. False when there is none such.
    /// </summary>
    public bool SetMaterialColor(string name, Color color)
    {
        var i = _scene?.MaterialNamed(name) ?? -1;
        if (i < 0)
            return false;
        MaterialAt(i).HasColor = color != null;
        MaterialAt(i).Color = color != null ? Math3D.Linear(color) : default;
        Update();
        return true;
    }

    /// <summary>
    /// Puts an image on a material (a skin, a label, a photo, a pattern) in place of the file's own; null = the file's
    /// again. The image is multiplied by the material's color: a white material (or SetMaterialColor(name,
    /// Colors.White)) shows it as it is. False when there is no such material.
    /// </summary>
    public bool SetMaterialImage(string name, Texture3D image)
    {
        var i = _scene?.MaterialNamed(name) ?? -1;
        if (i < 0)
            return false;
        MaterialAt(i).Image = image;
        Update();
        return true;
    }

    /// <summary>
    /// How matte a material is, 0 (glossy: leather, lacquer) to 1 (matte: no highlight, the default); null = the
    /// file's own roughness. Lit look only. False when there is no such material.
    /// </summary>
    public bool SetMaterialRoughness(string name, float? roughness)
    {
        var i = _scene?.MaterialNamed(name) ?? -1;
        if (i < 0)
            return false;
        MaterialAt(i).HasRoughness = roughness.HasValue;
        MaterialAt(i).Roughness = Math.Clamp(roughness ?? 1, 0, 1);
        Update();
        return true;
    }

    /// <summary>Shows or hides every surface with this material. False when there is none such.</summary>
    public bool SetMaterialVisible(string name, bool visible)
    {
        var i = _scene?.MaterialNamed(name) ?? -1;
        if (i < 0)
            return false;
        MaterialAt(i).Hidden = !visible;
        Update();
        return true;
    }

    #endregion

    bool WithAnimation(string name, int how)
    {
        var i = _scene?.AnimationNamed(name) ?? -1;
        if (i < 0)
            return false;
        switch (how)
        {
            case 0: _player.Play(i); break;
            case 1: _player.PlayOnce(i); break;
            case 2: _player.Hold(i); break;
            case 3: _player.AddLayer(i); break;
            default: _player.RemoveLayer(i); break;
        }
        Changed();
        return true;
    }

    int NodeIndex(string name) => _scene?.NodeNamed(name) ?? -1;

    /// <summary>Something that may start or stop the motion changed: frames on or off, and one redraw.</summary>
    void Changed()
    {
        UpdateTicking();
        Update();
    }

    bool WantsFrames => _scene != null && (_autoRotate != 0 || _reset < 1 || _player.Busy || TiltMoving || _flingYaw != 0 || _flingPitch != 0
                                         // a slot reading iTime moves with time
                                         || _surface != null && _surface.Animates(_materials)
                                         // snow or rain falling
                                         || _particles != null
                                         // picks waiting for the GPU, or answers for the next frame
                                         || _picks.Busy);

    /// <summary>The lean toward the pointer has not reached where the pointer says.</summary>
    bool TiltMoving
    {
        get
        {
            if (_tilt <= 0)
                return false;
            var (yaw, pitch) = TiltTarget();
            return MathF.Abs(yaw - _yaw) > 0.02f || MathF.Abs(pitch - _pitch) > 0.02f;
        }
    }

    (float Yaw, float Pitch) TiltTarget() => _tiltOn ? (_homeYaw - _tiltX * _tilt, _homePitch + _tiltY * _tilt) : (_homeYaw, _homePitch);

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

    /// <summary>One frame: time moves on, an animation played once that ended is reported.</summary>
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

    /// <summary>Advances the animations and the auto rotation by <paramref name="delta"/> seconds.</summary>
    internal void Advance(float delta)
    {
        if (_scene == null)
            return;
        _yaw = (_yaw + _autoRotate * _autoDirection * delta) % 360;
        if (_flingYaw != 0 || _flingPitch != 0)
        {
            _yaw = (_yaw + _flingYaw * delta) % 360;
            if (_flingPitch != 0)
                _pitch = Math.Clamp(_pitch + _flingPitch * delta, MinPitch, MaxPitch);
            var keep = MathF.Pow(FlingDeceleration, delta * 1000);
            _flingYaw *= keep;
            _flingPitch *= keep;
            // Under a degree and a half per second it no longer reads as moving.
            if (MathF.Abs(_flingYaw) < 1.5f && MathF.Abs(_flingPitch) < 1.5f)
                StopFling();
        }
        if (_tilt > 0)
        {
            // Pointer moves come in bursts: the lean chases where they point, reaching it in about 0.15 s.
            var (yaw, pitch) = TiltTarget();
            var k = MathF.Min(1, delta * 14);
            _yaw += (yaw - _yaw) * k;
            _pitch += (pitch - _pitch) * k;
        }
        if (_reset < 1)
        {
            _reset = MathF.Min(1, _reset + delta / 0.3f);
            var e = 1 - MathF.Pow(1 - _reset, 3);
            // The yaw goes the short way round.
            var turn = ((_homeYaw - _fromYaw) % 360 + 540) % 360 - 180;
            _yaw = _fromYaw + turn * e;
            _pitch = _fromPitch + (_homePitch - _fromPitch) * e;
            _zoom = _fromZoom + (_homeZoom - _fromZoom) * e;
        }
        var ended = _player.Advance(_scene, delta);
        if (ended >= 0)
            AnimationEnded?.Invoke(this, _scene.Animations[ended].Name);
    }

    /// <summary>Whether the control asks for frames now (it moves).</summary>
    public bool IsAnimating => WantsFrames;

    /// <summary>Every node's world matrix for this frame: the animations', then what code set.</summary>
    void ComputePose()
    {
        _player.Locals(_scene, _locals);
        for (var i = 0; i < _locals.Length; i++)
        {
            ref readonly var o = ref _nodes[i];
            if (o.HasT)
                _locals[i].T = o.T;
            if (o.HasR)
                _locals[i].R = o.R;
            if (o.HasS)
                _locals[i].S = o.S;
        }
        _scene.World(_locals, _pose, Matrix4x4.Identity);
        if (_hiddenDirty)
        {
            for (var i = 0; i < _nodes.Length; i++)
                _ownHidden[i] = _nodes[i].Hidden;
            _scene.Hidden(_ownHidden, _hidden);
            _hiddenDirty = false;
        }
    }

    // a view nobody turns (no drag, no tilt, no auto turn) is fitted exactly as it is seen
    Matrix4x4 ViewCamera(float width, float height)
    {
        if (_camera is { } app)
            return app.ViewProj(width / MathF.Max(height, 1));
        var aspect = width / MathF.Max(height, 1);
        var (min, max) = FrameBox();
        if (!_orbit && _tilt == 0 && _autoRotate == 0)
            return _scene.CameraAsSeen(min, max, _yaw, _pitch, _zoom, aspect, _frameMargin);

        // turned by the user: fitted for any yaw at this pitch, by the model's outline (a ball keeps its size at
        // every tilt); a lean toward the pointer is fitted over its whole range, so hovering never moves the camera
        var outline = FrameOutline();
        var axis = _scene.ProfileOf(-1).Axis;
        var center = new Vector3(axis.X, (min.Y + max.Y) / 2, axis.Y);
        float from, to;
        if (_tilt > 0)
            (from, to) = (_homePitch - _tilt, _homePitch + _tilt);
        else
            (from, to) = (_pitch, _pitch);
        if (aspect != _fitAspect || from != _fitFrom || to != _fitTo || _frameMargin != _fitMargin || _fitOutline != outline)
        {
            (_fitAspect, _fitFrom, _fitTo, _fitMargin, _fitOutline) = (aspect, from, to, _frameMargin, outline);
            _fit = Scene3D.OutlineFit(outline, center.Y, from, to, aspect, _frameMargin);
        }
        return Scene3D.CameraAt(center, (max - min).Length() * 0.5f + _frameMargin, _fit * _zoom, _yaw, _pitch, aspect);
    }

    const float MinPitch = -60, MaxPitch = 80;
    float _fit, _fitAspect = float.NaN, _fitFrom, _fitTo, _fitMargin;
    List<Vector2> _fitOutline;

    Scene3D _frameScene;
    (Vector3 Min, Vector3 Max) _frameBox;
    List<Vector2> _outline;

    /// <summary>The box the view keeps in frame: the model at rest and through <see cref="FrameAnimations"/>.</summary>
    (Vector3 Min, Vector3 Max) FrameBox()
    {
        EnsureFraming();
        return _frameBox;
    }

    /// <summary>The outline the view keeps in frame (reach from the vertical axis, height), worked out once.</summary>
    List<Vector2> FrameOutline()
    {
        EnsureFraming();
        if (_outline == null)
        {
            _outline = new List<Vector2>();
            _scene.ProfileOf(-1).Points(_outline);
            for (var a = 0; a < _scene.Animations.Length; a++)
                if (_frameAnimations == null || _frameAnimations.Contains(_scene.Animations[a].Name))
                    _scene.ProfileOf(a).Points(_outline);
        }
        return _outline;
    }

    void EnsureFraming()
    {
        if (ReferenceEquals(_frameScene, _scene))
            return;
        _frameScene = _scene;
        _outline = null;
        if (_frameAnimations == null)
        {
            _frameBox = (_scene.PlayMin, _scene.PlayMax);
            return;
        }
        _frameBox = (_scene.BoundsMin, _scene.BoundsMax);
        foreach (var name in _frameAnimations)
        {
            var a = _scene.AnimationNamed(name);
            if (a < 0)
                continue;
            var (lo, hi) = _scene.AnimationBounds(a);
            _frameBox = (Vector3.Min(_frameBox.Min, lo), Vector3.Max(_frameBox.Max, hi));
        }
    }

    IReadOnlyList<string> _frameAnimations;

    /// <summary>
    /// The animations the view keeps in frame, besides the model at rest. Null (the default): every animation of the
    /// file, so playing any of them never cuts the model. Name only the ones the app plays when the file has bigger
    /// ones it never uses (a jump, a fall): the model then shows larger.
    /// </summary>
    public IReadOnlyList<string> FrameAnimations
    {
        get => _frameAnimations;
        set
        {
            _frameAnimations = value;
            _frameScene = null;
            _outline = null;
            Update();
        }
    }

    /// <summary>What the ray through this point of the control (in points from its corner) meets first, null when nothing.</summary>
    public ModelHit HitTest(float x, float y)
    {
        if (_scene == null)
            return null;
        var (w, h) = SizeInPoints();
        if (w <= 0 || h <= 0)
            return null;
        ComputePose();
        var (from, dir) = Scene3D.Ray(ViewCamera(w, h), x / w, y / h);
        if (!_scene.RayHit(_pose, _hidden, _materials, from, dir, out var node, out var primitive, out var t, out var normal, out var uv, _player.Morph))
            return null;
        return new ModelHit(_scene.Nodes[node].Name, _scene.MaterialOf(node, primitive), from + dir * t) { Normal = normal, Uv = uv };
    }

    (float W, float H) SizeInPoints()
    {
        var scale = RenderingScale > 0 ? RenderingScale : 1;
        if (DrawingRect.Width > 0)
            return (DrawingRect.Width / scale, DrawingRect.Height / scale);
        return ((float)MeasuredSize.Units.Width, (float)MeasuredSize.Units.Height);
    }

    /// <summary>Where a gesture is inside this control, in points from its corner (as GetOffsetInsideControlInPoints).</summary>
    SKPoint PointInside(GestureEventProcessingInfo apply)
    {
        var offset = TranslateInputCoords(apply.ChildOffset, false);
        return new SKPoint((float)((apply.MappedLocation.X + offset.X) / RenderingScale - X), (float)((apply.MappedLocation.Y + offset.Y) / RenderingScale - Y));
    }

    /// <summary>
    /// Which way the drag goes, decided once per drag: 1 = this model's (sideways, or any drag when nothing around it
    /// scrolls vertically), 2 = the parent's (it started mostly vertical inside a vertical scroll, or with
    /// <see cref="LockPitch"/>), 0 = not moved past the slop yet. As Google's model-viewer (touch-action pan-y): a
    /// model inside a scrolling page never traps the vertical drags that scroll it.
    /// </summary>
    int DragAxis(SkiaGesturesParameters args)
    {
        if (_panAxis != 0)
            return _panAxis;
        if (!_lockPitch && !InVerticalScroll())
            return _panAxis = 1;
        var total = args.Event.Distance.Total;
        if (MathF.Abs(total.X) + MathF.Abs(total.Y) < 2)
            return 0;
        return _panAxis = MathF.Abs(total.Y) > MathF.Abs(total.X) ? 2 : 1;
    }

    bool InVerticalScroll()
    {
        for (var parent = Parent as SkiaControl; parent != null; parent = parent.Parent as SkiaControl)
            if (parent is SkiaScroll { Orientation: ScrollOrientation.Vertical or ScrollOrientation.Both })
                return true;
        return false;
    }

    /// <inheritdoc />
    public override ISkiaGestureListener ProcessGestures(SkiaGesturesParameters args, GestureEventProcessingInfo apply)
    {
        if (_scene != null)
        {
            PointerForSlots(args, apply);
            if (args.Type is TouchActionResult.Down or TouchActionResult.Up)
                _pinch = 0;
            if (args.Type == TouchActionResult.Down)
            {
                // a finger put down catches the model
                StopFling();
                _velocity.Clear();
                _dragged = false;
            }
            else if (args.Type == TouchActionResult.Up && _fling && _dragged && !_multiTouch)
            {
                _dragged = false;
                // the drag's speed when let go, in points per second, turned the way the drag turns the model
                var v = _velocity.CalculateFinalVelocity(4000);
                StartFling(-v.X * 0.5f, v.Y * 0.3f);
            }
            // A gesture that had two fingers on it never turns the model, up to its last finger: the jump between the
            // fingers' events and the move of the finger left after the other lifted are not a drag.
            if (args.Event.NumberOfTouches > 1)
                _multiTouch = true;
            else if (args.Type == TouchActionResult.Down)
                _multiTouch = false;
            switch (args.Type)
            {
                // An app camera: only taps hit, the rest goes to the page around.
                case TouchActionResult.Down when _camera != null && Tapped3D != null:
                    base.ProcessGestures(args, apply);
                    return this;
                case TouchActionResult.Tapped when _camera != null && Tapped3D != null:
                    {
                        var p = PointInside(apply);
                        if (TapOnGpu(p))
                            return this;
                        if (HitTest(p.X, p.Y) is { } h3)
                        {
                            Tapped3D.Invoke(this, h3);
                            return this;
                        }
                        break;
                    }
                case not TouchActionResult.Tapped when _camera != null:
                    break;
                case TouchActionResult.Pointer or TouchActionResult.Down or TouchActionResult.Panning when _tilt > 0:
                    {
                        if (args.Type == TouchActionResult.Down)
                            _panAxis = 0;
                        else if (args.Type == TouchActionResult.Panning)
                        {
                            var axis = DragAxis(args);
                            if (axis == 0)
                                return this;
                            if (axis == 2)
                            {
                                _tiltOn = false;
                                Changed();
                                return null;
                            }
                        }
                        var pointer = PointInside(apply);
                        var (w, h) = SizeInPoints();
                        if (w > 0 && h > 0)
                        {
                            _tiltX = Math.Clamp(pointer.X / w * 2 - 1, -1, 1);
                            _tiltY = Math.Clamp(pointer.Y / h * 2 - 1, -1, 1);
                            _tiltOn = true;
                            Changed();
                        }
                        if (args.Type == TouchActionResult.Pointer)
                            break;
                        base.ProcessGestures(args, apply);
                        return this;
                    }
                case TouchActionResult.Up when _tilt > 0:
                    _tiltOn = false;
                    Changed();
                    break;
                case TouchActionResult.Down when _orbit || _pinchZoom || _resetOnDoubleTap || Tapped3D != null:
                    _panAxis = 0;
                    base.ProcessGestures(args, apply);
                    return this;
                case TouchActionResult.Panning when _pinchZoom && args.Event.Manipulation != null:
                    _reset = 1;
                    // The whole pinch from where it started, clamped only at the end: spreading the fingers past the
                    // nearest zoom and back returns to the start (each step clamped on its own would lose what passed
                    // the limit).
                    if (_pinch <= 0)
                    {
                        _pinch = 1;
                        _pinchFrom = _zoom;
                    }
                    _pinch *= Math.Max(0.2, 1 + args.Event.Manipulation.Scale);
                    _zoom = Math.Clamp(_pinchFrom / (float)_pinch, _minZoom, _maxZoom);
                    Update();
                    return this;
                case TouchActionResult.Panning when _orbit:
                    if (_multiTouch)
                        return this;
                    switch (DragAxis(args))
                    {
                        case 0:
                            return this;
                        case 2:
                            return null;
                    }
                    var scale = MathF.Max(RenderingScale, 0.1f);
                    _reset = 1;
                    // The surface follows the finger: a drag to the right turns the near side to the right (the camera
                    // goes the other way round), in points whatever the density. Same as DrawnUI for Rust.
                    _yaw -= args.Event.Distance.Delta.X / scale * 0.5f;
                    if (_fling)
                    {
                        _dragged = true;
                        _velocity.CaptureVelocity(new Vector2(args.Event.Distance.Velocity.X, args.Event.Distance.Velocity.Y) / scale, args.ArrivedTimeNanos);
                    }
                    if (!_lockPitch)
                        _pitch = Math.Clamp(_pitch + args.Event.Distance.Delta.Y / scale * 0.3f, MinPitch, MaxPitch);
                    Update();
                    return this;
                // A plain wheel scrolls the page; Ctrl (Cmd) + wheel or a touchpad pinch zooms, as maps and Google's
                // model-viewer (a browser reports the pinch as a Ctrl wheel with no key held: IsZoom).
                case TouchActionResult.Wheel when _pinchZoom && args.Event.Wheel != null
                                                  && (args.Event.Wheel.IsZoom || KeyboardManager.IsControlPressed || KeyboardManager.IsMetaPressed):
                    var perNotch = Superview?.WheelDeltaPerNotch ?? 0;
                    var notches = perNotch > 0 ? args.Event.Wheel.Delta / perNotch : MathF.Sign(args.Event.Wheel.Delta);
                    _reset = 1;
                    _zoom = Math.Clamp(_zoom * MathF.Pow(0.88f, notches), _minZoom, _maxZoom);
                    Update();
                    return this;
                // two taps 300 ms apart by when they happened, not when a frame got to them (a slow frame drains both
                // late, far apart or together; see SkiaGesturesParameters.ArrivedTimeNanos)
                case TouchActionResult.Tapped when _resetOnDoubleTap && _lastTapNanos != 0 && TapTime(args) - _lastTapNanos < 300_000_000:
                    _lastTapNanos = 0;
                    ResetView();
                    return this;
                case TouchActionResult.Tapped when _resetOnDoubleTap || Tapped3D != null:
                    if (_resetOnDoubleTap)
                        _lastTapNanos = TapTime(args);
                    if (Tapped3D == null)
                        return this;
                    var at = PointInside(apply);
                    if (TapOnGpu(at))
                        return this;
                    var hit = HitTest(at.X, at.Y);
                    if (hit != null)
                    {
                        Tapped3D?.Invoke(this, hit);
                        return this;
                    }
                    break;
            }
        }
        return base.ProcessGestures(args, apply);
    }

    /// <inheritdoc />
    protected override void Paint(DrawingContext ctx)
    {
        base.Paint(ctx);
        if (_scene == null)
            return;
        var dest = ctx.Destination;
        int w = (int)MathF.Round(dest.Width), h = (int)MathF.Round(dest.Height);
        if (w <= 0 || h <= 0)
            return;
        _drawn = true;
        _painted = true;
        _frameNanos = ctx.Context.FrameTimeNanos;
        if (WantsFrames && _loop is not { IsRunning: true })
            UpdateTicking();
        if (_yaw != _shownYaw || _pitch != _shownPitch || _zoom != _shownZoom)
        {
            _shownYaw = _yaw;
            _shownPitch = _pitch;
            _shownZoom = _zoom;
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }
        var gr = Superview?.GetGRContext();
        if (gr == null)
            return;
        // Nothing changed since the last render (a parent redraws: the page scrolls, a sibling changes): its image
        // again, no 3D pass. Every renderer (GL, Vulkan, Metal) keeps one image per control until a resize or a new
        // device, and records the context it belongs to.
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
        ComputePose();
        var style = DaylightStyle(_look, _outlineWidth * scale, _outlineColor, _antialias, w, h, out var field);
        // Taps and the pointer on moved surfaces: picked on the GPU after this frame, where they were drawn.
        var pick = _picks.Next(w, h);
        style.Pick = pick;
        var viewProj = ViewCamera(w, h);
        // Motion blur: where the surfaces were the frame before (none yet = where they are).
        var blur = _surface?.MotionBlur != null;
        style.Before = blur && _before.Pose != null ? _before.ViewProj : null;
        _items[0] = new RenderItem { Seen = _seen, Morph = _player.Morph, Scene = _scene, Pose = _pose, Before = blur ? _before.Pose : null, Hidden = _hidden, Materials = _materials, Field = field, Mouse = _mouse };
        var count = 1;
        if (_particles != null)
        {
            // Snow, rain, fire...: one more object per kind over the scene, falling through the box around it.
            for (var i = 0; i < _particles.Sets; i++)
            {
                var b = _builtParticles[i] = _particles.Set(i).Build(_scene.BoundsMin, _scene.BoundsMax, _builtParticles[i], i);
                b.Face(viewProj);
                b.Apply(Surface.Shaders);
                _items[count++] = new RenderItem { Seen = b.Seen, Scene = b.Scene, Pose = b.Pose, Hidden = b.Hidden, Materials = _particles.MaterialsAt(i), Field = field, Key = Particles3D.Key };
            }
        }
        var image = Renderer3D.Draw(Superview, gr, _target, _items, count, style, viewProj, w, h);
        // A move blurred this frame: one more once it stops, so the still image is sharp. Programs still being built: what
        // is left out comes as soon as they are there.
        if (_before.Keep(blur, viewProj, _pose) | _target.Ready.Waiting)
            _stale = true;
        // Nothing asked or in flight: no answers to take (no delegates made per frame).
        if (pick != null || _picks.Busy)
            AfterPick(pick, w, h);
        _surface?.Drawn(gr, _scene.Materials.Select((m, i) => ($"material '{m.Name}'", _materials[i]))
            .Concat(_particles != null ? _particles.Materials.Select(m => ("particles", m)) : Enumerable.Empty<(string, MaterialOverride)>()));
        return image;
    }

    bool _gpuReady, _queued;
    SKImage _copy;

    bool IPrefetch3D.GpuReady => _gpuReady;

    bool IPrefetch3D.Prefetch(GRContext gr)
    {
        int w = (int)MathF.Round(MeasuredSize.Pixels.Width), h = (int)MathF.Round(MeasuredSize.Pixels.Height);
        if (_scene != null && !_gpuReady && w > 0 && h > 0 && !float.IsInfinity(MeasuredSize.Pixels.Width) && !float.IsInfinity(MeasuredSize.Pixels.Height))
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

    /// <inheritdoc />
    public override bool OnHover(bool state)
    {
        if (!state && _tiltOn)
        {
            // The pointer left: the lean glides home.
            _tiltOn = false;
            Changed();
        }
        return base.OnHover(state);
    }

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
}

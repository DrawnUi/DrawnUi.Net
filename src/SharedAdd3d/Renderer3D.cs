#nullable disable
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using DrawnUi.Draw;
using DrawnUi.Views;
using SkiaSharp;
using static DrawnUi.Add3d.Programs3D;

namespace DrawnUi.Add3d;

/// <summary>
/// The GPU side: shader programs and one copy of each model per GL context (one renderer each, used only on that
/// context's thread), shared by every control of that context; each control draws its objects in one pass into its
/// own texture, which Skia then shows. GL calls go through the head's <c>Gl</c> binding; the shader texts are the ones
/// of DrawnUI for Rust (render.rs), so both engines draw the same. One program per distinct set of SkSL slots
/// (<see cref="Slots"/>; none = the plain program).
/// </summary>
internal sealed unsafe partial class Renderer3D
{
    static readonly Vector3 Light = Shadows3D.OwnLight;

    /// <summary>
    /// Where the light's highlight is seen from, for the shader: the eye as a point (w = 1) for a perspective camera,
    /// else the direction toward the viewer (w = 0, orthographic: SkiaScene3D). The same rule as DrawnUI for Rust.
    /// </summary>
    internal static Vector4 Eye(in Matrix4x4 viewProj) => Math3D.Eye(viewProj);

    [ThreadStatic] static PickReport _picks;

    /// <summary>What the last Draw on this thread did with its pick (RenderStyle.Pick) and the picks answered since.</summary>
    internal static PickReport Picks => _picks ??= new PickReport();

#if !(IOS || MACCATALYST || MACOS)
    // Apple heads draw with Metal only (MetalRenderer3D): no GL code is compiled there, so the app links no OpenGLES
    // (Mac Catalyst has none).
    const uint ARRAY_BUFFER = 0x8892, ELEMENT_ARRAY_BUFFER = 0x8893, STATIC_DRAW = 0x88E4, DYNAMIC_DRAW = 0x88E8, STREAM_DRAW = 0x88E0;
    const uint FLOAT = 0x1406, UNSIGNED_BYTE = 0x1401, UNSIGNED_INT = 0x1405;
    const uint TEXTURE_2D = 0x0DE1, RGBA = 0x1908, RGBA8 = 0x8058, DEPTH_COMPONENT = 0x1902;
    const uint FRAMEBUFFER = 0x8D40, RENDERBUFFER = 0x8D41, COLOR_ATTACHMENT0 = 0x8CE0, DEPTH_ATTACHMENT = 0x8D00, DEPTH_COMPONENT24 = 0x81A6, DEPTH_COMPONENT16 = 0x81A5;
    const uint DEPTH_TEST = 0x0B71, CULL_FACE = 0x0B44, BLEND = 0x0BE2, SCISSOR_TEST = 0x0C11, STENCIL_TEST = 0x0B90, POLYGON_OFFSET_FILL = 0x8037;
    const uint TRIANGLES = 0x0004, TRIANGLE_FAN = 0x0006, TRIANGLE_STRIP = 0x0005, LESS = 0x0201, LEQUAL = 0x0203, BACK = 0x0405, FRONT = 0x0404, CCW = 0x0901;
    const uint ONE = 1, ONE_MINUS_SRC_ALPHA = 0x0303, ONE_MINUS_DST_ALPHA = 0x0305, CW = 0x0900, TEXTURE0 = 0x84C0, UNPACK_ALIGNMENT = 0x0CF5;
    const uint COLOR_BUFFER_BIT = 0x4000, DEPTH_BUFFER_BIT = 0x0100;
    const uint TEXTURE_MIN_FILTER = 0x2801, TEXTURE_MAG_FILTER = 0x2800, TEXTURE_WRAP_S = 0x2802, TEXTURE_WRAP_T = 0x2803, CLAMP_TO_EDGE = 0x812F;
    const uint LINEAR = 0x2601, LINEAR_MIPMAP_LINEAR = 0x2703, TEXTURE_COMPARE_MODE = 0x884C, COMPARE_REF_TO_TEXTURE = 0x884E, TEXTURE_COMPARE_FUNC = 0x884D;
    const uint READ_FRAMEBUFFER = 0x8CA8, DRAW_FRAMEBUFFER = 0x8CA9, NEAREST = 0x2600, MAX_SAMPLES = 0x8D57;
    const uint VERTEX_SHADER = 0x8B31, FRAGMENT_SHADER = 0x8B30, COMPILE_STATUS = 0x8B81, LINK_STATUS = 0x8B82;

    /// <summary>The first texture unit of a material's maps: normal, metallic-roughness, emissive, occlusion.</summary>
    // ponytail: below ShadowUnit, above the slots' children while a slot reads at most 6 images.
    const uint MapUnit = 10;

    /// <summary>The environment's panorama (<c>u_env</c>) and its rough bands (<c>u_env_rough</c>), under the maps and over the slots' children.</summary>
    const uint EnvUnit = 9, EnvRoughUnit = 8;
    /// <summary>The units under the environment's, from 1, for the slots' children: their images, then an empty unit (a child without an image), then iMaterialImage when a slot reads it.</summary>
    internal const uint ChildUnits = EnvRoughUnit - 1;

    // Every fixed unit keeps its own place within GL ES 3's 16 fragment units (a broken layout does not compile).
    const byte UnitsInPlace = ChildUnits + 1 == EnvRoughUnit && EnvUnit == EnvRoughUnit + 1 && MapUnit == EnvUnit + 1
        && MapUnit + 4 <= ShadowUnit && ShadowUnit + Shadows3D.MaxCasters <= 16 ? 0 : 256;

    /// <summary>A slot reads iMaterialImage (its own unit, after the children's).</summary>
    static bool ReadsMaterialImage(Slots s) => s != null && s.Texts.Any(t => t != null && t.Contains("iMaterialImage"));

    /// <summary>The first texture unit of the shadow maps: above the material's, the slots' children and iMaterialImage.</summary>
    const uint ShadowUnit = 14;

    struct Uniforms
    {
        public int Coat, Aniso, Transmission, TransmitMap, TransmitVp;
        public int Model, ViewProj, Joints, Color, Textured, Texture, Light, Rough, Cut, Eye, Look, Tone, Exposure, Hdr, Velocity, Before, Fog, FogColor, FogRange;
        public int Outline, Viewport, OutlinePass, OutlineColor, Field, Pick, PickId, Material, MaterialImage, MaterialImageResolution, Mouse;
        public int ShadowCount, ShadowVp, ShadowLight, ShadowBias, ShadowSoft, Shadow0, Shadow1;
        public int MorphData, MorphWeights, MorphCount;
        public int Maps, NormalMap, NormalScale, MrMap, Metal, Emissive, EmissiveMap, OcclusionMap, OcclusionStrength;
        public int Env, EnvRough, EnvOn, EnvSh, EnvLook;
        public int Instanced, JointRows, Mirror, MirrorFade;
    }

    /// <summary>One program: the plain one (no slots) or one set of SkSL slots, and where its SkSL's inputs are (-1: not declared).</summary>
    sealed class Program3D
    {
        public uint Id, Vs, Fs;
        /// <summary>The same program without the per-copy inputs (<c>DUI_INSTANCING</c>), for surfaces drawn one at a time:
        /// ANGLE (D3D11) fetches every declared vertex input per vertex, even one whose array is off. Each of the two is
        /// built when a surface first needs it, and draws for the other meanwhile. Where the driver builds programs one after
        /// another in the frame it is made only for surfaces with streams of their own (<see cref="Primitive3D.HasOwnStreams"/>,
        /// at the places of the per-copy inputs): this one draws the rest there.</summary>
        public Program3D Single;
        /// <summary>What it is built from: its slots, for a scene with a mirror floor, without the per-copy inputs, with animated shapes.</summary>
        public Slots Slots;
        public bool Mirror, One, Morph;
        /// <summary>It writes no color (<see cref="DepthOf"/>), and the one of this program that does not.</summary>
        public bool DepthOnly;
        public Program3D Depth;
        /// <summary>It writes only the scene's second image (<see cref="MovesOf"/>), and the one of this program that does.</summary>
        public bool MovesOnly;
        public Program3D Moves;
        /// <summary>When the driver got it (0 = not yet).</summary>
        public long Started;
        public bool Ready;
        string _error;
        /// <summary>Why it did not compile; null = it did (or is not built yet).</summary>
        public string Error
        {
            get => _error ?? Single?._error;
            set => _error = value;
        }
        public List<Decl> Decls;
        public Uniforms U;
        public int Size, Time, Resolution, ImageResolution, Offset;
        public (string Name, int At, int Components, bool Ints, int Length)[] Values = Array.Empty<(string, int, int, bool, int)>();
        public (string Name, int At)[] Children = Array.Empty<(string, int)>();
        /// <summary>An alpha slot: its surfaces go to the blended pass.</summary>
        public bool Blend;
        /// <summary>The run that last wrote its per-run uniforms.</summary>
        public int Primed;
        // The values its per-surface uniforms hold now: written again only when they change (a crowd of one model
        // repeats the same materials object after object, and each write is a call into the driver).
        public Vector3 LastTransmission = new(float.NaN);
        public Vector2 LastCoat = new(float.NaN), LastAniso = new(float.NaN);
        public Vector4 LastColor = new(float.NaN);
        public float LastRough = float.NaN, LastCut = float.NaN, LastNormalScale = float.NaN, LastMetal = float.NaN, LastOcclusion = float.NaN;
        public int LastMaps = int.MinValue, LastMaterial = int.MinValue;
        public Vector3 LastEmissive = new(float.NaN);
        public Matrix4x4 LastField = new(float.NaN, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        public Vector4 LastMouse = new(float.NaN);
    }

    /// <summary>One model on the GPU: per mesh, per primitive its vertex array and index count; its textures.</summary>
    sealed class GpuModel : Uploaded3D
    {
        public Dictionary<Primitive3D,uint> Morph;
        public uint[][] Vaos;
        public int[][] Counts;
        public uint[] Textures;
        /// <summary>Per mesh, per primitive its index buffer (bound back after a level of detail is drawn).</summary>
        public uint[][] Elements;
        /// <summary>Per mesh, per primitive its levels of detail (<see cref="Lod3D"/>): their indices in one buffer, per level its byte offset and count; uploaded once made.</summary>
        public LodBuffer[][] Lods;
    }

    sealed class LodBuffer
    {
        public uint Buffer;
        public int[] Offsets, Counts;
    }

    /// <summary>The frame's camera and size: what every pass's levels of detail are measured with.</summary>
    Matrix4x4 _frameVp;
    int _frameW, _frameH;

    /// <summary>A primitive's levels of detail on the GPU, uploaded the first time they are asked for once made; null before.</summary>
    /// <summary>The most indices a surface's level may have to be drawn instanced on ANGLE (Direct3D), as in DrawnUI for Rust.</summary>
    // ponytail: one cut between the two measured meshes (1700 fine, 9000 slow); measure more GPUs to move it.
    const int AngleBatchMax = 4096;

    bool? _angleD3d;

#if BROWSER
    /// <summary>
    /// Shadow maps in 16-bit depth instead of 24: the browsers of iPhone and iPad, where the phones up to A16
    /// compare a finer map without smoothing (small steps along shadow edges). 16 bits are smooth on all.
    /// </summary>
    static readonly bool CoarseShadows = OnIos();

    static bool OnIos()
    {
        try
        {
            using var navigator = System.Runtime.InteropServices.JavaScript.JSHost.GlobalThis.GetPropertyAsJSObject("navigator");
            var agent = navigator?.GetPropertyAsString("userAgent") ?? "";
            // An iPad asking for desktop sites says MacIntel, with touch points.
            return agent.Contains("iPhone") || agent.Contains("iPad")
                || navigator?.GetPropertyAsString("platform") == "MacIntel" && navigator.GetPropertyAsInt32("maxTouchPoints") > 1;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// The context is ANGLE on Direct3D. WebGL masks GL_RENDERER ("WebKit WebGL"): the browser's unmasked renderer
    /// (WEBGL_debug_renderer_info) tells it, read from a context of its own.
    /// </summary>
    bool AngleD3d => _angleD3d ??= UnmaskedRenderer().Contains("Direct3D");

    [System.Runtime.InteropServices.JavaScript.JSImport("globalThis.eval")]
    private static partial string Eval(string code);

    static string UnmaskedRenderer()
    {
        try
        {
            return Eval("(()=>{try{const g=document.createElement('canvas').getContext('webgl2'),e=g&&g.getExtension('WEBGL_debug_renderer_info'),r=e?g.getParameter(e.UNMASKED_RENDERER_WEBGL):'';g&&g.getExtension('WEBGL_lose_context')?.loseContext();return String(r||'')}catch(_){return ''}})()") ?? "";
        }
        catch
        {
            return "";
        }
    }
#else
    const bool CoarseShadows = false;

    /// <summary>The context is ANGLE on Direct3D (GL_RENDERER "ANGLE (... Direct3D11 ...)").</summary>
    bool AngleD3d => _angleD3d ??= System.Runtime.InteropServices.Marshal.PtrToStringAnsi((nint)Gl.glGetString(0x1F01))?.Contains("Direct3D") == true;
#endif

    static LodBuffer LodOf(GpuModel model, int mesh, int prim, Primitive3D p)
    {
        if (model.Lods[mesh][prim] is { } done)
            return done;
        if (p.Levels is not { Length: > 0 } levels)
            return null;
        var all = new List<uint>();
        var lod = new LodBuffer { Offsets = new int[levels.Length], Counts = new int[levels.Length] };
        for (var l = 0; l < levels.Length; l++)
        {
            (lod.Offsets[l], lod.Counts[l]) = (all.Count * 4, levels[l].Indices.Length);
            all.AddRange(levels[l].Indices);
        }
        // Not through a vertex array: an element buffer bound under one would become its own.
        Gl.glBindVertexArray(0);
        lod.Buffer = Buffer(ELEMENT_ARRAY_BUFFER, all.ToArray());
        Gl.glBindBuffer(ELEMENT_ARRAY_BUFFER, 0);
        return model.Lods[mesh][prim] = lod;
    }

    /// <summary>One renderer per GL context: two canvases (each with its own context, maybe its own thread) never share GL objects.</summary>
    static readonly ConditionalWeakTable<GRContext, Renderer3D> Renderers = new();

    /// <summary>Programs by their slots; <see cref="Slots.Empty"/> = the plain one.</summary>
    readonly Dictionary<Slots, Program3D> _programs = new();
    /// <summary>The programs of scenes with a mirror floor: only they keep its clipping (see <see cref="_mirrorScene"/>).</summary>
    readonly Dictionary<Slots, Program3D> _mirrorPrograms = new();
    /// <summary>The scene being drawn has a mirror floor. Scenes without one draw programs with no mirror clipping:
    /// a discard, even behind a uniform branch, can turn off early depth tests on tiled GPUs (Apple, Mali, Adreno).</summary>
    bool _mirrorScene;
    bool _ready;
    /// <summary>The most samples per pixel this context offers (GL_MAX_SAMPLES).</summary>
    int _maxSamples = 1;
    /// <summary>The sampler the slots' children read through (linear, clamped), as 2D effects sample.</summary>
    uint _childSampler;
    /// <summary>A 1 x 1 depth texture on the shadow units of surfaces drawn without shadows.</summary>
    uint _noShadow;
    /// <summary>The floors showing the shadows, one per shadow filter (<see cref="Slots.ShadowGrid"/> 0 to 4): program, vertex array and buffer.</summary>
    readonly (uint Program, Uniforms U, int ToWorld, int Darkness, uint Vao, uint Vbo)[] _grounds = new (uint, Uniforms, int, int, uint, uint)[5];
    /// <summary>Blob shadows' program (Blobs3D), made the first time a frame has blobs; it draws as the floor does.</summary>
    uint _blobProgram, _blobVao, _blobVbo;
    Uniforms _blobU;
    int _blobToWorld, _blobZ;
    /// <summary>1 x 1 textures of a color (sRGB), for iMaterialImage on surfaces without a texture.</summary>
    readonly Dictionary<uint, uint> _colorTextures = new();
    int _run;

    // ponytail: a model whose scene is gone keeps its GL buffers until the context goes; delete them when apps load
    // and drop many different models.
    readonly ConditionalWeakTable<Scene3D, GpuModel> _models = new();

    /// <summary>A texture of an image put on a material from code (<see cref="Texture3D"/>).</summary>
    sealed class GpuImage
    {
        public uint Texture;
        /// <summary>The rows on the GPU so far; all of them = it can be drawn.</summary>
        public int Row;
    }

    // ponytail: like models, the texture of an image that is gone is deleted only when the context goes.
    /// <summary>Images put on materials from code, by their pixels: uploaded once per context.</summary>
    readonly ConditionalWeakTable<Image3D, GpuImage> _images = new();

    /// <summary>Targets of disposed controls, deleted at the next draw (on the GL thread, context current).</summary>
    readonly List<RenderTarget> _released = new();

    readonly Matrix4x4[] _joints = new Matrix4x4[MaxJoints];

    static int _glJoints;

    /// <summary>
    /// Joint matrices the GL joints array holds: as many as the device's vertex uniforms keep past the other uniforms
    /// (128 vectors for them), 64 at least, 256 at most (224 at 1024 vectors, 256 at 4096), as DrawnUI for Rust.
    /// </summary>
    static int GlJoints()
    {
        if (_glJoints == 0)
        {
            int components;
            Gl.glGetIntegerv(0x8B4A, &components); // MAX_VERTEX_UNIFORM_COMPONENTS
            _glJoints = Math.Clamp((Math.Max(components, 0) / 4 - 128) / 4, 64, MaxJoints);
        }
        return _glJoints;
    }

    // Instancing (DrawnUI for Rust's): equal surfaces of several objects (same model, primitive, program and material
    // values but their place and color) drawn in one call per pass.
    /// <summary>Floats per object in the instance buffer: its matrix's 3 rows, its color, its field space's place (and one unused), its matrix the frame before.</summary>
    const int InstanceFloats = 36;
    /// <summary>DRAWNUI_3D_DEBUG=noinst draws every surface on its own (as DrawnUI for Rust's flag).</summary>
    static readonly bool NoInstancing = Environment.GetEnvironmentVariable("DRAWNUI_3D_DEBUG")?.Contains("noinst") == true;

    /// <summary>
    /// The frame's opaque surfaces write their depth first, then each pixel is lit once, as the Vulkan renderer does: a
    /// tiled phone GPU otherwise lights every surface behind the nearest one. Desktop and browser GPUs draw in one step.
    /// </summary>
    internal static bool Prepass = OperatingSystem.IsAndroid();

    /// <summary>Shadow-map taps per side without a count from the app: 4 samples on Android, as with Vulkan there, else 16.</summary>
    static readonly int DefaultShadowGrid = OperatingSystem.IsAndroid() ? 2 : 4;

    /// <summary>The texture unit of the joint rows, read by the vertex shader (above the shadow maps).</summary>
    const uint JointUnit = 16, MorphUnit = 17;
    /// <summary>Texels a row of the joint texture holds (a joint matrix is 4 of them), and the rows it may have (the least every GL ES 3 device has).</summary>
    const int JointRow = 1024, JointRowsMax = 2048;
    uint _instanceBuffer, _jointTexture;

    readonly List<(WeakReference<InstanceStream3D> Owner, uint Buffer, int Version)> _streams = new();

    uint InstanceBuffer(InstanceStream3D stream)
    {
        for (int i = _streams.Count - 1; i >= 0; i--)
        {
            var (owner, id, version) = _streams[i];
            if (!owner.TryGetTarget(out var live))
            {
                Gl.glDeleteBuffers(1, &id);
                _streams.RemoveAt(i);
            }
            else if (live == stream)
            {
                if (version != stream.UploadedVersion)
                {
                    Gl.glBindBuffer(ARRAY_BUFFER, id);
                    fixed (float* data = stream.Rows)
                        Gl.glBufferData(ARRAY_BUFFER, stream.Rows.Length * sizeof(float), data, STREAM_DRAW);
                    _streams[i] = (owner,id,stream.UploadedVersion);
                }
                return id;
            }
        }
        var buffer = Buffer(ARRAY_BUFFER, stream.Rows);
        _streams.Add((new(stream), buffer, stream.UploadedVersion));
        return buffer;
    }
    int _jointHeight;
    float[] _instances = new float[InstanceFloats * 256];
    /// <summary>The skinned objects' joint matrices of the frame: where each (item, skin) starts (in joints), the floats, how many the texture holds.</summary>
    float[] _jointData = new float[JointRow * 4];
    int _jointFloats, _jointSent;
    /// <summary>Keyed by <see cref="JointKey"/>.</summary>
    readonly Dictionary<long, int> _jointAt = new();
    /// <summary>The pass's instanced surfaces: per leading one its copies (start, count), the others count 0 (their leader draws them).</summary>
    /// <summary>Keyed by <see cref="SurfaceKey"/>.</summary>
    readonly Dictionary<long, (int Start, int Count)> _batch = new();
    // Single-surface followers have nothing left to draw after batching.
    bool[] _followers = Array.Empty<bool>();

    /// <summary>An item's surface as one number (a value-tuple key allocates per lookup on the WebAssembly interpreter).</summary>
    static long SurfaceKey(int item, int node, int primitive) => ((long)item << 40) | ((long)(uint)node << 20) | (uint)primitive;

    /// <summary>An item's skin as one number.</summary>
    static long JointKey(int item, int skin) => ((long)item << 32) | (uint)skin;
    /// <summary>
    /// The groups of one pass by their key: the first group with a key's hash, the keys and the next group with the same
    /// hash. Looked up through BatchKey's own Equals: a dictionary keyed by the struct allocated on every lookup on the
    /// WebAssembly interpreter (its generic comparer).
    /// </summary>
    readonly Dictionary<int, int> _groupOf = new();
    BatchKey[] _groupKeys = new BatchKey[16];
    int[] _groupNext = new int[16];

    /// <summary>The group of <paramref name="key"/> among the first <paramref name="groups"/>, or a new one (true).</summary>
    int GroupOf(in BatchKey key, ref int groups, out bool added)
    {
        // Consecutive copies normally share one group. Avoid a dictionary lookup for each.
        if (groups > 0 && BatchKey.Same(_groupKeys[groups - 1], key))
        {
            added = false;
            return groups - 1;
        }
        var hash = BatchKey.Hash(key);
        var head = _groupOf.TryGetValue(hash, out var g) ? g : -1;
        for (g = head; g >= 0; g = _groupNext[g])
            if (BatchKey.Same(_groupKeys[g], key))
            {
                added = false;
                return g;
            }
        g = groups++;
        if (g == _groupKeys.Length)
        {
            Array.Resize(ref _groupKeys, g * 2);
            Array.Resize(ref _groupNext, g * 2);
        }
        _groupKeys[g] = key;
        _groupNext[g] = head;
        _groupOf[hash] = g;
        added = true;
        return g;
    }
    /// <summary>Per group its surfaces and their colors (kept from the grouping: the instance rows need no second program lookup).</summary>
    readonly List<List<(int Item, int Node, int Primitive, Vector4 Color)>> _groups = new();
    /// <summary>The program of each group.</summary>
    readonly List<Program3D> _groupPrograms = new();

    /// <summary>What surfaces drawn in one instanced call share: all but their place and color (the color too when a slot reads it as iMaterialImage).</summary>
    readonly record struct BatchKey(Scene3D Scene, int Mesh, int Primitive, int Level, Program3D Program, float Cut, float Rough, Vector2? Coat, Vector2? Aniso, object Image, Vector4 Color, int Skin, Vector4 Mouse, Matrix4x4 Turn)
    {
        // Written out (Math3D.Same): the generated equality allocates on the WebAssembly interpreter.
        public bool Equals(BatchKey o) => Same(this, o);

        public static bool Same(in BatchKey a, in BatchKey o) => ReferenceEquals(a.Scene, o.Scene) && a.Mesh == o.Mesh && a.Primitive == o.Primitive && a.Level == o.Level
            && ReferenceEquals(a.Program, o.Program) && a.Cut.Equals(o.Cut) && a.Rough.Equals(o.Rough) && a.Coat == o.Coat && a.Aniso == o.Aniso && Equals(a.Image, o.Image) && a.Skin == o.Skin
            && Math3D.Same(a.Color, o.Color) && Math3D.Same(a.Mouse, o.Mouse) && Math3D.Same(a.Turn, o.Turn);

        /// <summary>The surface and its program only: keys that differ in color or place share a hash and are told apart by <see cref="Same"/>.</summary>
        public override int GetHashCode() => Hash(this);

        /// <summary>As <see cref="GetHashCode"/>, called directly: the interpreter boxed the key for the override's call.</summary>
        public static int Hash(in BatchKey k) => Math3D.Mix(Math3D.Mix(Math3D.Mix(RuntimeHelpers.GetHashCode(k.Scene), k.Mesh), k.Primitive), RuntimeHelpers.GetHashCode(k.Program));
    }
    readonly Matrix4x4[] _shadowVp = new Matrix4x4[Shadows3D.MaxCasters];
    readonly int[] _shadowLight = new int[Shadows3D.MaxCasters];
    readonly float[] _shadowBias = new float[Shadows3D.MaxCasters];

    /// <summary>GL state set during one draw, 0 = not set yet (Skia's state is unknown after it ran).</summary>
    struct DrawState
    {
        /// <summary>1 = cull on, 2 = off.</summary>
        public int Cull;
        /// <summary>The texture bound on unit 0 + 1.</summary>
        public uint Texture;
    }

    DrawState _state;
#endif

    /// <summary>
    /// Frees a control's GPU images now, because its canvas left the screen (its window closed). On Vulkan they are
    /// destroyed at once; on Metal released at once (as <see cref="Release"/>); GL objects belong to the view's GL
    /// context and go with it, anything left is deleted at that context's next draw.
    /// </summary>
    public static void ReleaseNow(RenderTarget target)
    {
        if (target == null)
            return;
#if ANDROID
        if (target.Native != null)
        {
            VulkanRenderer3D.ReleaseNow(target);
            return;
        }
#endif
        Release(target);
    }

    /// <summary>Frees a control's texture and buffers at the next draw.</summary>
    public static void Release(RenderTarget target)
    {
        if (target == null)
            return;
#if ANDROID
        if (target.Native != null)
        {
            VulkanRenderer3D.Release(target);
            return;
        }
#elif IOS || MACCATALYST || MACOS
        if (target.Native != null)
        {
            MetalRenderer3D.Release(target);
            return;
        }
#endif
        target.Image?.Dispose();
        target.Image = null;
#if !(IOS || MACCATALYST || MACOS)
        // Its GL objects are deleted by the renderer of the context that made them, at its next draw.
        if (target.Context is GRContext gr && Renderers.TryGetValue(gr, out var owner))
            lock (owner._released)
                owner._released.Add(target);
#endif
    }

#if IOS || MACCATALYST || MACOS
    /// <inheritdoc cref="MetalRenderer3D.SlotsSoon"/>
    internal static bool SlotsSoon(DrawnView canvas, GRContext gr, Slots slots, out string error)
    {
        error = null;
        return gr?.Backend != GRBackend.Metal || MetalRenderer3D.SlotsSoon(canvas, gr, slots, out error);
    }

    internal static string SlotsError(GRContext gr, Slots slots) => gr?.Backend == GRBackend.Metal ? MetalRenderer3D.SlotsError(gr, slots) : null;

    internal static bool BloomSoon(DrawnView canvas, GRContext gr) => gr?.Backend != GRBackend.Metal || MetalRenderer3D.BloomSoon(canvas, gr);

#else
    /// <summary>
    /// What desktop GLSL 330 lacks of GLSL ES 300. Half-float packing came with GLSL 4.20: drivers that keep strictly to
    /// the version (Mesa on Linux) offer it as an extension, and where there is none (macOS) the two functions are written
    /// out, for the normal range, which is what the shaders pack.
    /// </summary>
    // Quoted line by line: a GLSL #endif at the start of a line would end the C# #if around this code on the heads that skip it.
    const string DesktopHeader =
        "#version 330 core\n" +
        "#extension GL_ARB_shading_language_packing : enable\n" +
        "#ifndef GL_ARB_shading_language_packing\n" +
        "uint dui_half(float f) {\n" +
        "    uint bits = floatBitsToUint(f);\n" +
        "    uint sign = (bits >> 16) & 0x8000u;\n" +
        "    int e = int((bits >> 23) & 0xFFu) - 112;\n" +
        "    if (e <= 0) return sign;\n" +
        "    if (e >= 31) return sign | 0x7C00u;\n" +
        "    return sign | (uint(e) << 10) | ((bits >> 13) & 0x3FFu);\n" +
        "}\n" +
        "float dui_unhalf(uint h) {\n" +
        "    uint e = (h >> 10) & 31u;\n" +
        "    if (e == 0u) return 0.0;\n" +
        "    return uintBitsToFloat(((h & 0x8000u) << 16) | ((e + 112u) << 23) | ((h & 0x3FFu) << 13));\n" +
        "}\n" +
        "uint packHalf2x16(vec2 v) { return dui_half(v.x) | (dui_half(v.y) << 16); }\n" +
        "vec2 unpackHalf2x16(uint p) { return vec2(dui_unhalf(p & 0xFFFFu), dui_unhalf(p >> 16)); }\n" +
        "#endif";

    static uint Shader(uint kind, string source)
    {
        var s = Gl.glCreateShader(kind);
        // Desktop OpenGL compiles the same program as GLSL 330 core (precision qualifiers are accepted and ignored there).
        if (Gl.Desktop)
            source = source.Replace("#version 300 es", DesktopHeader);
        var bytes = Encoding.UTF8.GetBytes(source);
        fixed (byte* p = bytes)
        {
            var ptr = p;
            var len = bytes.Length;
            Gl.glShaderSource(s, 1, &ptr, &len);
        }
        Gl.glCompileShader(s);
        return s;
    }

    /// <summary>A shader's compile log when it failed, null when it compiled; the first status query waits for the compile to end.</summary>
    static string Failed(uint s)
    {
        int ok;
        Gl.glGetShaderiv(s, COMPILE_STATUS, &ok);
        if (ok != 0)
            return null;
        var log = new byte[4096];
        int n;
        fixed (byte* p = log)
            Gl.glGetShaderInfoLog(s, log.Length, &n, p);
        return Encoding.UTF8.GetString(log, 0, Math.Max(0, n)).Trim();
    }

    static int Location(uint program, string name)
    {
        var bytes = Encoding.UTF8.GetBytes(name + "\0");
        fixed (byte* p = bytes)
            return Gl.glGetUniformLocation(program, p);
    }

    // A uniform written only when its value changes; NaN / MinValue = never written.
    static void Uniform(int at, ref float last, float value)
    {
        if (at < 0 || last == value)
            return;
        last = value;
        Gl.glUniform1f(at, value);
    }

    static void Uniform(int at, ref int last, int value)
    {
        if (at < 0 || last == value)
            return;
        last = value;
        Gl.glUniform1i(at, value);
    }

    static void Uniform(int at, ref Vector3 last, Vector3 value)
    {
        if (at < 0 || last == value)
            return;
        last = value;
        Gl.glUniform3fv(at, 1, (float*)&value);
    }

    static void Uniform(int at, ref Vector4 last, Vector4 value)
    {
        if (at < 0 || last == value)
            return;
        last = value;
        Gl.glUniform4fv(at, 1, (float*)&value);
    }

#if !BROWSER
    /// <summary>Programs handed to the driver and not checked yet, with the file each is kept in (<see cref="KeptPrograms"/>).</summary>
    readonly Dictionary<uint, string> _keep = new();
#endif

    uint Link(string vs, string fs, out uint v, out uint f)
    {
#if !BROWSER
        var kept = KeptPrograms.Find(vs, fs, out var file);
        if (kept != 0)
        {
            v = f = 0;
            _keep.Remove(kept);
            return kept;
        }

#endif
        v = Shader(VERTEX_SHADER, vs);
        f = Shader(FRAGMENT_SHADER, fs);
        var program = Gl.glCreateProgram();
        Gl.glAttachShader(program, v);
        Gl.glAttachShader(program, f);
        Gl.glLinkProgram(program);
#if !BROWSER
        if (file != null)
            _keep[program] = file;
#endif
        return program;
    }

    /// <summary>The program is built and the driver took it; waits for the driver.</summary>
    bool Linked(uint program)
    {
        int ok;
        Gl.glGetProgramiv(program, LINK_STATUS, &ok);
#if !BROWSER
        if (_keep.Remove(program, out var file) && ok != 0)
            KeptPrograms.Save(program, file);
#endif
        return ok != 0;
    }

    // Keep ordinary draws on their existing program. Only animated surfaces fetch deltas.
    readonly Dictionary<(Slots, bool), Program3D> _morphPrograms = new();

    /// <summary>The program of these slots for surfaces with animated shapes; not built yet.</summary>
    Program3D MorphProgram(Slots slots, bool mirror)
    {
        if (_morphPrograms.TryGetValue((slots, mirror), out var cached))
            return cached;
        return _morphPrograms[(slots, mirror)] = new Program3D { Slots = slots, Mirror = mirror, One = true, Morph = true, Blend = slots[Slot.Alpha] != null };
    }

    /// <summary>The program of these slots; not built yet (<see cref="Soon"/>).</summary>
    Program3D Of(Slots slots, bool mirror = false)
    {
        var programs = mirror ? _mirrorPrograms : _programs;
        if (programs.TryGetValue(slots, out var program))
            return program;
        program = new Program3D { Slots = slots, Mirror = mirror, Blend = slots[Slot.Alpha] != null };
        if (SideBySide)
            program.Single = One(program);
        return programs[slots] = program;
    }

    static Program3D One(Program3D p) => new() { Slots = p.Slots, Mirror = p.Mirror, One = true, Blend = p.Blend, DepthOnly = p.DepthOnly, MovesOnly = p.MovesOnly };

    readonly Dictionary<(Slots, bool), Program3D> _depthPrograms = new();

    /// <summary>
    /// The program that draws the surfaces of <paramref name="p"/> into a shadow map. ANGLE builds a shader for its first
    /// color target when it links, on its own threads. Drawn into a frame without color, it is built again inside that
    /// draw: one that declares no color is not.
    /// </summary>
    Program3D DepthOf(Program3D p)
    {
        if (!AngleD3d)
            return p;
        if (p.Depth == null)
        {
            var slots = p.Slots.Variant(p.Slots.Skinned, 0);
            if (!_depthPrograms.TryGetValue((slots, p.Morph), out var depth))
            {
                depth = new Program3D { Slots = slots, One = p.Morph, Morph = p.Morph, Blend = p.Blend, DepthOnly = true };
                if (!p.Morph && SideBySide)
                    depth.Single = One(depth);
                _depthPrograms[(slots, p.Morph)] = depth;
            }

            p.Depth = depth;
        }

        return p.Depth.Error == null ? p.Depth : p;
    }

    readonly Dictionary<(Slots, bool, bool), Program3D> _movesPrograms = new();

    /// <summary>
    /// The program that draws the surfaces of <paramref name="p"/> into the second image alone: how far they moved and
    /// their depth. ANGLE builds a shader for its first color target ahead, and again inside the first draw into two: there
    /// the surfaces write their color, and this image is drawn on its own.
    /// </summary>
    Program3D MovesOf(Program3D p)
    {
        if (p.Moves == null)
        {
            var slots = p.Slots.Variant(p.Slots.Skinned, 0);
            if (!_movesPrograms.TryGetValue((slots, p.Morph, p.Mirror), out var moves))
            {
                moves = new Program3D { Slots = slots, Mirror = p.Mirror, One = p.Morph, Morph = p.Morph, Blend = p.Blend, MovesOnly = true };
                if (!p.Morph && SideBySide)
                    moves.Single = One(moves);
                _movesPrograms[(slots, p.Morph, p.Mirror)] = moves;
            }

            p.Moves = moves;
        }

        return p.Moves.Error == null ? p.Moves : p;
    }

    bool? _sideBySide;

    /// <summary>
    /// The driver builds programs on threads of its own and tells when one is done (KHR / ARB_parallel_shader_compile:
    /// browsers, ANGLE): nothing waits for it. Without it a program is built where it is first needed, in the frame.
    /// </summary>
    bool SideBySide => _sideBySide ??= Busy != null || HasExtension("parallel_shader_compile");

    /// <summary>Tests: a driver building side by side that is never done (true) or as fast as it can be (false); null = the real one.</summary>
    internal static bool? Busy;

    static bool HasExtension(string part)
    {
        int n;
        Gl.glGetIntegerv(0x821D, &n); // NUM_EXTENSIONS
        for (var i = 0u; i < n; i++)
            if (System.Runtime.InteropServices.Marshal.PtrToStringAnsi((nint)Gl.glGetStringi(0x1F03, i))?.Contains(part, StringComparison.Ordinal) == true)
                return true;
        return false;
    }

    /// <summary>A program is needed in the middle of the frame: waited for.</summary>
    bool _wait;

    /// <summary>A driver that never answers: waited for after this long, as if it built one after another.</summary>
    static readonly long Patience = System.Diagnostics.Stopwatch.Frequency * 20;

    /// <summary>The driver is done with a program, built or refused.</summary>
    bool Done(uint id, long started)
    {
        if (_startOnly || Busy == true && !_wait)
            return false;
        if (_wait || !SideBySide || Busy == false || System.Diagnostics.Stopwatch.GetTimestamp() - started > Patience)
            return true;
        int done;
        Gl.glGetProgramiv(id, 0x91B1, &done); // COMPLETION_STATUS
        return done != 0;
    }

    /// <summary>A surface can be drawn with this program now. Starts it the first time; waits only where the driver cannot build on its own.</summary>
    bool Soon(Program3D p)
    {
        if (p.Ready)
            return true;
        // Building the text and looking up what it takes cost a few milliseconds a program: what a frame has time for.
        var spread = !_wait && Busy == null && SideBySide;
        if (p.Started == 0)
        {
            if (spread && !_uploads.Left())
                return false;
            var (vs, fs, decls) = SlotTexts(p.Slots, instancing: !p.One, mirrorClip: p.Mirror, glSurface: true);
            if (p.Morph)
                vs = vs.Replace("#version 300 es\n", "#version 300 es\n#define DUI_MORPH\n");
            if (p.DepthOnly)
                fs = fs.Replace("layout(location=0) out vec4 o_color;", "vec4 o_color;").Replace("layout(location=1) out vec4 o_velocity;", "vec4 o_velocity;");
            if (p.MovesOnly)
                // Cut surfaces keep their holes; nothing after them is needed here, and the compiler drops it.
                fs = fs.Replace("layout(location=0) out vec4 o_color;", "vec4 o_color;").Replace("layout(location=1) out vec4 o_velocity;", "layout(location=0) out vec4 o_velocity;")
                    .Replace("if (u_pick == 3) { o_color = vec4(0.0); return; }", "o_color = vec4(0.0); return;");
            p.Decls = decls;
            p.Started = System.Diagnostics.Stopwatch.GetTimestamp();
            p.Id = Link(WithJoints(vs, GlJoints()), fs, out p.Vs, out p.Fs);
            _uploads.Done();
        }

        if (!Done(p.Id, p.Started) || spread && !_uploads.Left())
            return false;
        // the lookups capture p: kept in their own method, so the call on every draw allocates nothing
        Finish(p);
        _uploads.Done();
        if (p.Error is { } error)
            _refused.Add(p.Slots, error);
        return true;
    }

    /// <summary>
    /// A surface of these slots can be drawn now, with the program for copies (<paramref name="many"/>) or the one for a
    /// single surface. When the other one is built already it draws meanwhile; not for a surface with streams of its
    /// own (<paramref name="own"/>), which only the single one reads.
    /// </summary>
    bool Soon(Program3D p, bool many, bool own)
    {
        if (own && !p.One)
            return Soon(p.Single ??= One(p));
        var (want, other) = many || p.Single == null ? (p, p.Single) : (p.Single, p);
        return want.Ready || Soon(want) || other is { Ready: true, Error: null };
    }

    /// <summary>The program of the two to draw with: the one asked for, or the other while it is not there.</summary>
    Program3D Use(Program3D p, bool many, bool own)
    {
        if (own && !p.One)
            p = p.Single ??= One(p);
        else if (p.Single is { } single && !many && (single.Ready || Soon(single) || !p.Ready))
            p = single;
        if (!p.Ready)
        {
            // Not asked for before the frame: waited for, as it cannot be left out any more.
            _wait = true;
            Soon(p);
            _wait = false;
        }

        return p;
    }

    /// <summary>The programs the driver refused, with its reason.</summary>
    readonly Refused3D _refused = new();

    /// <summary>Programs of whole passes handed to the driver ahead of the code that uses them, by their fragment text.</summary>
    readonly Dictionary<string, (uint Id, uint Vs, uint Fs, long Started)> _early = new();

    /// <summary>A pass's program is there, or can be built at once; starts it the first time.</summary>
    bool PassSoon(string vs, string fs)
    {
        if (!SideBySide)
            return true;
        if (!_early.TryGetValue(fs, out var p))
        {
            if (Busy == null && !_uploads.Left())
                return false;
            p.Started = System.Diagnostics.Stopwatch.GetTimestamp();
            p.Id = Link(vs, fs, out p.Vs, out p.Fs);
            _early[fs] = p;
            _uploads.Done();
        }

        return Done(p.Id, p.Started);
    }

    /// <summary>A pass's program, started ahead (<see cref="PassSoon"/>) or now.</summary>
    uint PassProgram(string vs, string fs, out uint v, out uint f)
    {
        if (!_early.Remove(fs, out var p))
            return Link(vs, fs, out v, out f);
        (v, f) = (p.Vs, p.Fs);
        return p.Id;
    }

    /// <summary>The program key of a surface, and its cut.</summary>
    static Slots KeyOf(Scene3D scene, Material3D material, in MaterialOverride changed, bool skinned, Slots slots, out float cut)
    {
        var keyed = changed.Shaders != null && !changed.Shaders.IsEmpty ? slots.With(changed.Shaders) : slots;
        cut = Shaders3D.CutOf(material, changed, scene, keyed);
        if (cut > 0)
            keyed = keyed.WithCut(true);
        return keyed.Variant(skinned, slots.Shadows, slots.ShadowGrid);
    }

    /// <summary>The program drawing a surface whose own one the driver refused.</summary>
    Program3D Fallback(Slots keyed) => Of(Slots.Empty.Variant(keyed.Skinned, keyed.Shadows, keyed.ShadowGrid), _mirrorScene);

    /// <summary>
    /// Asks for every program this frame draws with, before anything of it is drawn: exactly those its surfaces and its
    /// passes use, and for its models and pictures. What is not there yet is late (<see cref="Ready3D.End"/>).
    /// </summary>
    void Programs(RenderTarget target, RenderItem[] items, int count, in RenderStyle style, Slots slots, int grid, bool floor)
    {
        var ready = target.Ready;
        // Where the driver builds in the frame: all are handed to it first, then waited for.
        _startOnly = !SideBySide;
        Ask(ready, items, count, style, slots, grid, floor);
        if (_startOnly && !ready.Complete)
        {
            _startOnly = false;
            Ask(ready, items, count, style, slots, grid, floor);
        }

        _startOnly = false;
        ready.Uploads(items, count, style, _modelSoon ??= ModelSoon, _imageSoon ??= ImageSoon);
    }

    Func<Scene3D, bool> _modelSoon;
    Func<Image3D, bool> _imageSoon;

    /// <summary>Programs are only handed to the driver now, not waited for.</summary>
    bool _startOnly;

    /// <summary>The last surface asked for: a crowd asks for the same one object after object.</summary>
    Slots _askedSlots;
    bool _askedMany, _askedCasts;

    void Ask(Ready3D ready, RenderItem[] items, int count, in RenderStyle style, Slots slots, int grid, bool floor)
    {
        ready.Begin();
        _askedSlots = null;
        var casts = style.Shadows is { Casters.Length: > 0 };
        if (!PassesSoon(style, grid, floor))
            ready.FrameLate();
        for (var o = 0; o < count; o++)
        {
            var scene = items[o].Scene;
            var copies = o > 0 && ReferenceEquals(items[o - 1].Scene, scene) || o + 1 < count && ReferenceEquals(items[o + 1].Scene, scene);
            if (!SurfacesSoon(items[o], slots, copies, casts && !items[o].Blob && items[o].Key != Particles3D.Key))
                ready.Late(o);
        }
    }

    readonly struct KeptLook(Renderer3D renderer, Slots slots, bool casts) : Ready3D.IDrawable
    {
        // As one of several copies and alone: which of them it is drawn as depends on its neighbors.
        public bool Ready(in RenderItem item)
        {
            var own = casts && !item.Blob && item.Key != Particles3D.Key;
            return renderer.SurfacesSoon(item, slots, false, own) & renderer.SurfacesSoon(item, slots, true, own)
                && Ready3D.UploadsOf(item, renderer._modelSoon, renderer._imageSoon);
        }
    }

    bool SurfacesSoon(in RenderItem item, Slots slots, bool copies, bool casts)
    {
        var scene = item.Scene;
        var all = true;
        foreach (var (index, skinned, surface) in scene.Looks)
        {
            var material = index >= 0 && index < scene.Materials.Length ? scene.Materials[index] : null;
            var changed = item.Materials != null && index >= 0 && index < item.Materials.Length ? item.Materials[index] : default;
            if (changed.Hidden)
                continue;
            var keyed = KeyOf(scene, material, changed, skinned, slots, out _);
            var morph = surface.TargetCount > 0;
            var own = surface.HasOwnStreams && item.Batch == null;
            // Surfaces moved by joints are drawn one at a time.
            var many = item.Batch != null || copies && !morph && !skinned && !own;
            if (!morph && !own && ReferenceEquals(keyed, _askedSlots) && many == _askedMany && casts == _askedCasts)
                continue;
            var program = morph ? MorphProgram(keyed, _mirrorScene) : Of(keyed, _mirrorScene);
            // Animated shapes draw at rest with the usual program where their own is refused.
            if (morph && program.Error != null)
                program = Of(keyed, _mirrorScene);
            var ready = Soon(program, many, own) && (item.Batch == null || program.Ready);
            if (ready && program.Error != null)
                ready = Soon(program = Fallback(keyed), many, own);
            if (casts)
                ready &= Soon(DepthOf(program), many, own);
            if (_movesApart && !program.Blend && !(material?.Blend ?? false))
                ready &= Soon(MovesOf(program), many, own);
            all &= ready;
            if (ready && !morph && !own)
                (_askedSlots, _askedMany, _askedCasts) = (keyed, many, casts);
        }

        return all;
    }

    /// <summary>The programs of the passes around the surfaces: the shadow floor, blob shadows, the environment, what comes after the scene.</summary>
    bool PassesSoon(in RenderStyle style, int grid, bool floor)
    {
        var all = true;
        if (floor && _grounds[grid].Program == 0)
            all &= PassSoon(GroundVs, GroundFsOf(grid));
        if (style.Blobs is { Corners: > 0 } && _blobProgram == 0)
            all &= PassSoon(BlobVs, BlobFs);
        if (style.Env is { } env)
        {
            if (!env.Filtered && _envPrefilter == 0 && !_noHalfFloat && !_noPrefilter && !_envs.ContainsKey(env.Id))
                all &= PassSoon(PostVs, EnvPrefilterFs);
            if (_envBack == 0 && style.Environment is { Background: true })
                all &= PassSoon(PostVs, EnvBackgroundFs);
        }

        if (!_noHalfFloat && (style.WantsPost || style.PostChain != null || style.DepthOfField.HasValue))
            all &= PostSoon(style);
        return all;
    }

    Program3D Finish(Program3D p)
    {
        p.Ready = true;
        if (!Linked(p.Id))
        {
            p.Error = Failed(p.Vs) ?? Failed(p.Fs) ?? "the program did not link";
            Super.Log($"[SkiaModel3D] shader: {p.Error}");
            return p;
        }
        p.U = Locations(p.Id);
        int Loc(string name) => Location(p.Id, name);
        p.Size = Loc("u_shader_size");
        p.Time = Loc("iTime");
        p.Resolution = Loc("iResolution");
        p.ImageResolution = Loc("iImageResolution");
        p.Offset = Loc("iOffset");
        var standard = new[] { "iTime", "iResolution", "iImageResolution", "iOffset", "iMouse", "iPosition", "iNormal", "iViewDirection", "iMaterialIndex", "iMaterialImageResolution" };
        p.Values = p.Decls.Where(d => !standard.Contains(d.Name) && Shaders3D.Kind(d.Type) != null)
            .Select(d =>
            {
                var kind = Shaders3D.Kind(d.Type).Value;
                return (d.Name, Loc(d.Name), kind.Components, kind.Ints, int.TryParse(d.Array.Trim('[', ']'), out var n) ? n : 1);
            }).ToArray();
        p.Children = p.Decls.Where(d => d.Type == "shader").Select(d => (d.Name, Loc(d.Name))).ToArray();
        return p;
    }

    static Uniforms Locations(uint program)
    {
        int Loc(string name) => Location(program, name);
        return new Uniforms
        {
            Model = Loc("u_model"),
            ViewProj = Loc("u_view_proj"),
            Joints = Loc("u_joints"),
            Color = Loc("u_color"),
            Textured = Loc("u_textured"),
            Texture = Loc("u_texture"),
            Light = Loc("u_light"),
            Transmission = Loc("u_transmission"), TransmitMap = Loc("u_transmit_map"), TransmitVp = Loc("u_transmit_vp"),
            Coat = Loc("u_clearcoat"), Aniso = Loc("u_anisotropy"),
            Rough = Loc("u_rough"),
            Cut = Loc("u_cut"),
            Eye = Loc("u_eye"),
            Look = Loc("u_look"),
            Tone = Loc("u_tone"),
            Exposure = Loc("u_exposure"),
            Hdr = Loc("u_hdr"),
            Velocity = Loc("u_velocity"),
            Mirror = Loc("u_mirror"),
            MirrorFade = Loc("u_mirror_fade"),
            Before = Loc("u_before"),
            Fog = Loc("u_fog"),
            FogColor = Loc("u_fog_color"),
            FogRange = Loc("u_fog_range"),
            Outline = Loc("u_outline"),
            Viewport = Loc("u_viewport"),
            OutlinePass = Loc("u_outline_pass"),
            OutlineColor = Loc("u_outline_color"),
            // Instanced programs keep the field's turn in u_field_one (u_field is per copy there).
            Field = Loc("u_field_one") is var one and >= 0 ? one : Loc("u_field"),
            Instanced = Loc("u_instanced"),
            JointRows = Loc("u_joint_rows"),
            Pick = Loc("u_pick"),
            PickId = Loc("u_pick_id"),
            Material = Loc("iMaterialIndex"),
            MaterialImage = Loc("iMaterialImage"),
            MaterialImageResolution = Loc("iMaterialImageResolution"),
            Mouse = Loc("iMouse"),
            ShadowCount = Loc("u_shadow_count"),
            ShadowVp = Loc("u_shadow_vp"),
            ShadowLight = Loc("u_shadow_light"),
            ShadowBias = Loc("u_shadow_bias"),
            ShadowSoft = Loc("u_shadow_soft"),
            Shadow0 = Loc("u_shadow0"),
            Shadow1 = Loc("u_shadow1"),
            Maps = Loc("u_maps"),
            MorphData = Loc("u_morph_data"), MorphCount = Loc("u_morph_count"), MorphWeights = Loc("u_morph_weights[0]"),
            NormalMap = Loc("u_normal_map"),
            NormalScale = Loc("u_normal_scale"),
            MrMap = Loc("u_mr_map"),
            Metal = Loc("u_metal"),
            Emissive = Loc("u_emissive"),
            EmissiveMap = Loc("u_emissive_map"),
            OcclusionMap = Loc("u_occlusion_map"),
            OcclusionStrength = Loc("u_occlusion_strength"),
            Env = Loc("u_env"),
            EnvRough = Loc("u_env_rough"),
            EnvOn = Loc("u_env_on"),
            EnvSh = Loc("u_env_sh"),
            EnvLook = Loc("u_env_look"),
        };
    }

    /// <summary>
    /// The program of these slots is built on this context, or why it is not (<paramref name="error"/>); false = not done
    /// yet. Starts it the first time, ahead of the frame that first draws it; never waits where the GPU driver builds on its own.
    /// </summary>
    internal static bool SlotsSoon(DrawnView canvas, GRContext gr, Slots slots, out string error)
    {
#if ANDROID
        if (gr?.Backend == GRBackend.Vulkan)
            return VulkanRenderer3D.SlotsSoon(canvas, gr, slots, out error);
#endif
        error = null;
        if (gr?.Backend != GRBackend.OpenGL)
            return true;
        var renderer = Renderers.GetValue(gr, _ => new Renderer3D());
        var program = renderer.Of(slots);
        if (!renderer.Soon(program, false, false))
            return false;
        error = program.Error;
        return true;
    }

    /// <summary>Bloom's passes are built on this context (<see cref="ShaderSet.Bloom"/>); started the first time, as <see cref="SlotsSoon"/>.</summary>
    internal static bool BloomSoon(DrawnView canvas, GRContext gr)
    {
#if ANDROID
        if (gr?.Backend == GRBackend.Vulkan)
            return VulkanRenderer3D.BloomSoon(canvas, gr);
#endif
        if (gr?.Backend != GRBackend.OpenGL || _noHalfFloat)
            return true;
        // GL's scene in half floats uses the same programs: the passes are all bloom adds.
        var renderer = Renderers.GetValue(gr, _ => new Renderer3D());
        if (!renderer.PostSoon(true, false, false, false))
            return false;
        renderer.PostPrograms(true, false, false, false, false);
        return true;
    }

    /// <summary>Why the program of these slots did not compile on this context; null when it did or is not built yet.</summary>
    internal static string SlotsError(GRContext gr, Slots slots)
    {
#if ANDROID
        if (gr?.Backend == GRBackend.Vulkan)
            return VulkanRenderer3D.SlotsError(gr, slots);
#endif
        return gr != null && Renderers.TryGetValue(gr, out var r) ? r._refused.Of(slots) : null;
    }

    /// <summary>
    /// The most samples <paramref name="format"/> takes as a renderbuffer, at most <paramref name="asked"/>; 0 = none.
    /// A GPU may store a count it lacks with more samples (Mali: 2 as 4), so the HDR cap asks the list. Asked once per count.
    /// </summary>
    int CountsBelow(uint format, int asked)
    {
        if (_countsBelow.TryGetValue((format, asked), out var known))
            return known;
        const uint SAMPLES = 0x80A9, NUM_SAMPLE_COUNTS = 0x9380;
        var n = 0;
        var counts = stackalloc int[8];
        try
        {
            Gl.glGetInternalformativ(RENDERBUFFER, format, NUM_SAMPLE_COUNTS, 1, &n);
            n = Math.Clamp(n, 0, 8);
            if (n > 0)
                Gl.glGetInternalformativ(RENDERBUFFER, format, SAMPLES, n, counts);
        }
        catch (EntryPointNotFoundException)
        {
            n = 0;
        }
        var best = n == 0 ? asked : 0;
        for (var i = 0; i < n; i++)
            if (counts[i] <= asked)
                best = Math.Max(best, counts[i]);
        return _countsBelow[(format, asked)] = best;
    }

    readonly Dictionary<(uint, int), int> _countsBelow = new();

    /// <summary>The context's own objects, made at the first draw.</summary>
    void FirstDraw()
    {
        _ready = true;
        int max;
        Gl.glGetIntegerv(MAX_SAMPLES, &max);
        _maxSamples = Math.Max(1, max);
        uint sampler;
        Gl.glGenSamplers(1, &sampler);
        Gl.glSamplerParameteri(sampler, TEXTURE_MIN_FILTER, (int)LINEAR);
        Gl.glSamplerParameteri(sampler, TEXTURE_MAG_FILTER, (int)LINEAR);
        Gl.glSamplerParameteri(sampler, TEXTURE_WRAP_S, (int)CLAMP_TO_EDGE);
        Gl.glSamplerParameteri(sampler, TEXTURE_WRAP_T, (int)CLAMP_TO_EDGE);
        _childSampler = sampler;
        _noShadow = DepthTexture(1);
    }

    void GroundProgram(int grid)
    {
        if (_grounds[grid].Program == 0)
            _grounds[grid] = FloorProgram(GroundVs, GroundFsOf(grid), "u_ground");
    }

    void BlobProgram() => (_blobProgram, _blobU, _blobToWorld, _blobZ, _blobVao, _blobVbo) = FloorProgram(BlobVs, BlobFs, "u_blob_z");

    /// <summary>A program drawing points of the ground (a_pos, 3 floats): the shadow floor's, the blobs' (<paramref name="value"/> names its float uniform).</summary>
    (uint Program, Uniforms U, int ToWorld, int Value, uint Vao, uint Vbo) FloorProgram(string vsText, string fsText, string value)
    {
        var program = PassProgram(vsText, fsText, out var vs, out var fs);
        if (!Linked(program))
            Super.Log($"[SkiaModel3D] shader: {Failed(vs) ?? Failed(fs) ?? "the ground program did not link"}");
        uint vao, vbo;
        Gl.glGenVertexArrays(1, &vao);
        Gl.glGenBuffers(1, &vbo);
        Gl.glBindVertexArray(vao);
        Gl.glBindBuffer(ARRAY_BUFFER, vbo);
        Gl.glEnableVertexAttribArray(0);
        Gl.glVertexAttribPointer(0, 3, FLOAT, 0, 12, 0);
        Gl.glBindVertexArray(0);
        Gl.glBindBuffer(ARRAY_BUFFER, 0);
        return (program, Locations(program), Location(program, "u_ground_to_world"), Location(program, value), vao, vbo);
    }

    /// <summary>A square depth texture that texture() compares (sampler2DShadow, linear: a 2 x 2 comparison per read); unbound again after.</summary>
    static uint DepthTexture(int size)
    {
        uint depth;
        Gl.glGenTextures(1, &depth);
        Gl.glBindTexture(TEXTURE_2D, depth);
        Gl.glTexImage2D(TEXTURE_2D, 0, (int)(CoarseShadows ? DEPTH_COMPONENT16 : DEPTH_COMPONENT24), size, size, 0, DEPTH_COMPONENT, UNSIGNED_INT, null);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MIN_FILTER, (int)LINEAR);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MAG_FILTER, (int)LINEAR);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_WRAP_S, (int)CLAMP_TO_EDGE);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_WRAP_T, (int)CLAMP_TO_EDGE);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_COMPARE_MODE, (int)COMPARE_REF_TO_TEXTURE);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_COMPARE_FUNC, (int)LEQUAL);
        Gl.glBindTexture(TEXTURE_2D, 0);
        return depth;
    }

    /// <summary>A depth map and the frame drawing into it (depth only); the frame is left bound.</summary>
    static (uint Frame, uint Depth) ShadowMap(int size)
    {
        var depth = DepthTexture(size);
        uint frame;
        Gl.glGenFramebuffers(1, &frame);
        Gl.glBindFramebuffer(FRAMEBUFFER, frame);
        Gl.glFramebufferTexture2D(FRAMEBUFFER, DEPTH_ATTACHMENT, TEXTURE_2D, depth, 0);
        // Depth only: no color to draw into (desktop GL calls a frame without one incomplete otherwise).
        uint none = 0;
        Gl.glDrawBuffers(1, &none);
        return (frame, depth);
    }

    static uint Buffer<T>(uint target, T[] data) where T : unmanaged
    {
        uint b;
        Gl.glGenBuffers(1, &b);
        Gl.glBindBuffer(target, b);
        fixed (T* p = data)
            Gl.glBufferData(target, data.Length * sizeof(T), p, STATIC_DRAW);
        return b;
    }

    static void Attribute<T>(uint index, T[] data, int size) where T : unmanaged
    {
        if (data == null || data.Length == 0)
            return;
        Buffer(ARRAY_BUFFER, data);
        Gl.glEnableVertexAttribArray(index);
        Gl.glVertexAttribPointer(index, size, FLOAT, 0, 0, 0);
    }

    /// <summary>One RGBA image as a mipmapped texture, a piece of it at a time (<see cref="UploadTime"/>); true = it is complete.</summary>
    static bool Texture(Image3D image, ref uint texture, ref int row)
    {
        Gl.glPixelStorei(UNPACK_ALIGNMENT, 4);
        var rows = UploadTime.Rows(image, row);
        if (row == 0)
        {
            uint t;
            Gl.glGenTextures(1, &t);
            texture = t;
        }

        Gl.glBindTexture(TEXTURE_2D, texture);
        fixed (byte* p = image.Rgba)
        {
            if (rows == image.Height)
                Gl.glTexImage2D(TEXTURE_2D, 0, (int)RGBA8, image.Width, image.Height, 0, RGBA, UNSIGNED_BYTE, p);
            else
            {
                if (row == 0)
                    Gl.glTexImage2D(TEXTURE_2D, 0, (int)RGBA8, image.Width, image.Height, 0, RGBA, UNSIGNED_BYTE, null);
                Gl.glTexSubImage2D(TEXTURE_2D, 0, 0, row, image.Width, rows, RGBA, UNSIGNED_BYTE, p + (long)row * image.Width * 4);
            }
        }

        GC.KeepAlive(image);
        row += rows;
        if (row < image.Height)
            return false;
        Gl.glGenerateMipmap(TEXTURE_2D);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MIN_FILTER, (int)LINEAR_MIPMAP_LINEAR);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MAG_FILTER, (int)LINEAR);
        // Text and fine lines on a surface at an angle (a tilted card) stay sharp.
        var most = Anisotropy();
        if (most > 1)
            Gl.glTexParameteri(TEXTURE_2D, 0x84FE, most); // TEXTURE_MAX_ANISOTROPY_EXT (whole samples)
        return true;
    }

    /// <summary>A small picture as a texture, at once.</summary>
    static uint Texture(Image3D image)
    {
        uint texture = 0;
        var row = 0;
        while (!Texture(image, ref texture, ref row))
        {
        }

        return texture;
    }

    static int _anisotropy = -1;

    /// <summary>
    /// How sharp a texture stays seen at a slant (anisotropic filtering, up to 8 samples); 0 when the GPU has no such
    /// filtering (the query then leaves 0). Asked once. The same as DrawnUI for Rust.
    /// </summary>
    static int Anisotropy()
    {
        if (_anisotropy >= 0)
            return _anisotropy;
        // ponytail: asked without reading the extension list (that needs another GL import on the web heads); a GPU
        // without the extension answers nothing and the texture keeps plain trilinear filtering.
        int max = 0;
        Gl.glGetIntegerv(0x84FF, &max); // MAX_TEXTURE_MAX_ANISOTROPY_EXT
        _anisotropy = Math.Clamp(max, 0, 8);
        return _anisotropy;
    }

    readonly UploadTime _uploads = new();
    /// <summary>Something went to the GPU outside of a frame: Skia has to read the state of the context again.</summary>
    bool _touched;

    /// <summary>Hands over the texture of an image as far as this frame has time; true = it can be drawn.</summary>
    bool ImageSoon(Image3D image) => ImageSoon(image, false);

    bool ImageSoon(Image3D image, bool now)
    {
        if (!_images.TryGetValue(image, out var gpu))
            _images.AddOrUpdate(image, gpu = new GpuImage());
        while (gpu.Row < image.Height)
        {
            if (!now && !_uploads.Left())
                return false;
            _touched = true;
            Texture(image, ref gpu.Texture, ref gpu.Row);
            _uploads.Done();
        }

        return true;
    }

    /// <summary>The texture of an image put on a material or given to a slot, uploaded before the first frame that draws it in this context.</summary>
    uint ImageTexture(Image3D image)
    {
        if (!_images.TryGetValue(image, out var gpu) || gpu.Row < image.Height)
        {
            ImageSoon(image, true);
            _images.TryGetValue(image, out gpu);
        }
        return gpu.Texture;
    }

    /// <summary>A linear color as 8-bit sRGB (how images are stored), alpha as it is, packed RGBA.</summary>
    static uint Srgb8(Vector4 c)
    {
        static uint E(float v) => (uint)MathF.Round(MathF.Pow(Math.Clamp(v, 0, 1), 1 / 2.2f) * 255);
        return E(c.X) | E(c.Y) << 8 | E(c.Z) << 16 | (uint)MathF.Round(Math.Clamp(c.W, 0, 1) * 255) << 24;
    }

    /// <summary>A 1 x 1 texture of this color (sRGB), made the first time.</summary>
    uint ColorTexture(Vector4 color)
    {
        var key = Srgb8(color);
        if (!_colorTextures.TryGetValue(key, out var t))
        {
            var rgba = BitConverter.GetBytes(key);
            t = Texture(new Image3D(1, 1, rgba));
            _colorTextures[key] = t;
        }
        return t;
    }

    static GpuModel Begin(Scene3D scene)
    {
        var model = new GpuModel
        {
            Textures = new uint[scene.Images.Length],
            Vaos = scene.Meshes.Select(m => new uint[m.Length]).ToArray(),
            Counts = scene.Meshes.Select(m => new int[m.Length]).ToArray(),
            Elements = scene.Meshes.Select(m => new uint[m.Length]).ToArray(),
            Lods = scene.Meshes.Select(m => new LodBuffer[m.Length]).ToArray(),
        };
        model.Skip(scene);
        return model;
    }

    /// <summary>The next piece of a model: some rows of a picture, or a surface.</summary>
    static void Upload(Scene3D scene, GpuModel model)
    {
        if (model.Image < scene.Images.Length)
        {
            if (Texture(scene.Images[model.Image], ref model.Textures[model.Image], ref model.Row))
                (model.Image, model.Row) = (model.Image + 1, 0);
        }
        else
        {
            var (m, k) = (model.Mesh, model.Surface);
            var p = scene.Meshes[m][k];
            uint vao;
            Gl.glGenVertexArrays(1, &vao);
            Gl.glBindVertexArray(vao);
            if (p.TargetCount > 0)
            {
                uint id;
                Gl.glGenTextures(1, &id);
                Gl.glActiveTexture(TEXTURE0 + MorphUnit);
                Gl.glBindTexture(TEXTURE_2D, id);
                fixed (Vector4* ptr = p.Deltas)
                    Gl.glTexImage2D(TEXTURE_2D, 0, (int)RGBA32F, 2048, p.Deltas.Length / 2048, 0, RGBA, FLOAT, ptr);
                Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MIN_FILTER, (int)NEAREST);
                Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MAG_FILTER, (int)NEAREST);
                Gl.glBindTexture(TEXTURE_2D, 0);
                Gl.glActiveTexture(TEXTURE0);
                (model.Morph ??= new())[p] = id;
            }
            Attribute(0, p.Positions, 3);
            Attribute(1, p.Normals, 3);
            Attribute(2, p.Uvs, 2);
            Attribute(3, p.Joints, 4);
            Attribute(4, p.Weights, 4);
            Attribute(5, p.OutlineDirections(), 3);
            Attribute(6, p.Tangents, 4);
            Attribute(7, p.Colors, 4);
            Attribute(8, p.NormalMetalUvs, 4);
            Attribute(9, p.EmissionOcclusionUvs, 4);
            model.Elements[m][k] = Buffer(ELEMENT_ARRAY_BUFFER, p.Indices);
            Gl.glBindVertexArray(0);
            model.Vaos[m][k] = vao;
            model.Counts[m][k] = p.Indices.Length;
            model.Next(scene);
        }

        if (model.Complete(scene))
            Lod3D.Start(scene);
    }

    /// <summary>Hands over a model as far as this frame has time; true = it can be drawn.</summary>
    bool ModelSoon(Scene3D scene) => ModelSoon(scene, false);

    bool ModelSoon(Scene3D scene, bool now)
    {
        if (!_models.TryGetValue(scene, out var model))
            _models.AddOrUpdate(scene, model = Begin(scene));
        while (!model.Complete(scene))
        {
            if (!now && !_uploads.Left())
                return false;
            _touched = true;
            Upload(scene, model);
            _uploads.Done();
        }

        return true;
    }

    GpuModel Model(Scene3D scene)
    {
        if (!_models.TryGetValue(scene, out var model) || !model.Complete(scene))
        {
            ModelSoon(scene, true);
            _models.TryGetValue(scene, out model);
        }

        return model;
    }

    void EnsureTarget(GRContext gr, RenderTarget target, int w, int h, int samplesWanted, bool hdr, uint second, bool down = false)
    {
        if (target.Context != gr)
        {
            // A new context: the old objects are left to the old one (deleted there, or gone with it).
            if (target.Context is GRContext old && Renderers.TryGetValue(old, out var owner))
                lock (owner._released)
                    owner._released.Add(new RenderTarget { Context = old, Post = target.Post, Behind = target.Behind, Frame = target.Frame, Color = target.Color, Depth = target.Depth, MsaaFrame = target.MsaaFrame, MsaaColor = target.MsaaColor, MsaaVelocity = target.MsaaVelocity, ShadowFrames = target.ShadowFrames, ShadowDepths = target.ShadowDepths, PickPending = target.PickPending, PickBuffer = target.PickBuffer });
            // A pick the old context was reading: the CPU answers it.
            if (target.PickPending is PickPending lost)
                Picks.Answered.Add((lost.Request, true, null));
            target.PickPending = null;
            target.PickBuffer = 0;
            target.MsaaFrame = target.MsaaColor = target.MsaaVelocity = 0;
            target.Post = target.Behind = null;
            target.ShadowFrames = target.ShadowDepths = null;
            target.ShadowMapSize = 0;
            target.ShadowKey = null;
            target.Image?.Dispose();
            target.Image = null;
            target.Context = gr;
            uint id;
            Gl.glGenFramebuffers(1, &id);
            target.Frame = id;
            Gl.glGenTextures(1, &id);
            target.Color = id;
            Gl.glGenRenderbuffers(1, &id);
            target.Depth = id;
            target.Width = target.Height = 0;
        }
        var samples = samplesWanted > 1 ? Math.Max(1, Math.Min(samplesWanted, Math3D.MsaaSamples(_maxSamples))) : 1;
        if (down && samples > 1)
            samples = Math.Max(1, CountsBelow(RGBA16F, samples));
        if (target.Width == w && target.Height == h && target.SamplesAsked == samples && target.Hdr == hdr && target.Second == second && target.Image != null)
            return;
        target.Image?.Dispose();
        target.Image = null;
        target.SamplesAsked = samples;
        Gl.glBindTexture(TEXTURE_2D, target.Color);
        Gl.glTexImage2D(TEXTURE_2D, 0, (int)RGBA8, w, h, 0, RGBA, UNSIGNED_BYTE, null);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MIN_FILTER, (int)LINEAR);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MAG_FILTER, (int)LINEAR);
        Gl.glBindRenderbuffer(RENDERBUFFER, target.Depth);
        Gl.glBindFramebuffer(FRAMEBUFFER, target.Frame);
        Gl.glFramebufferTexture2D(FRAMEBUFFER, COLOR_ATTACHMENT0, TEXTURE_2D, target.Color, 0);
        if (samples > 1)
        {
            // Smooth edges: drawn into a multisampled color and depth, then resolved into the texture.
            uint id;
            if (target.MsaaFrame == 0)
            {
                Gl.glGenFramebuffers(1, &id);
                target.MsaaFrame = id;
                Gl.glGenRenderbuffers(1, &id);
                target.MsaaColor = id;
            }
            Gl.glRenderbufferStorageMultisample(RENDERBUFFER, samples, DEPTH_COMPONENT24, w, h);
            Gl.glFramebufferRenderbuffer(FRAMEBUFFER, DEPTH_ATTACHMENT, RENDERBUFFER, 0);
            Gl.glBindRenderbuffer(RENDERBUFFER, target.MsaaColor);
            // With bloom the scene is half floats, resolved into the half-float scene frame.
            Gl.glRenderbufferStorageMultisample(RENDERBUFFER, samples, hdr ? RGBA16F : RGBA8, w, h);
            Gl.glBindFramebuffer(FRAMEBUFFER, target.MsaaFrame);
            Gl.glFramebufferRenderbuffer(FRAMEBUFFER, COLOR_ATTACHMENT0, RENDERBUFFER, target.MsaaColor);
            Gl.glFramebufferRenderbuffer(FRAMEBUFFER, DEPTH_ATTACHMENT, RENDERBUFFER, target.Depth);
            // The second target (velocity, depth), multisampled as the color; averaged on the resolve.
            if (second != 0)
            {
                if (target.MsaaVelocity == 0)
                {
                    Gl.glGenRenderbuffers(1, &id);
                    target.MsaaVelocity = id;
                }
                Gl.glBindRenderbuffer(RENDERBUFFER, target.MsaaVelocity);
                Gl.glRenderbufferStorageMultisample(RENDERBUFFER, samples, second, w, h);
                Gl.glFramebufferRenderbuffer(FRAMEBUFFER, COLOR_ATTACHMENT1, RENDERBUFFER, target.MsaaVelocity);
                var both = stackalloc uint[] { COLOR_ATTACHMENT0, COLOR_ATTACHMENT1 };
                Gl.glDrawBuffers(2, both);
            }
            else if (target.MsaaVelocity != 0)
            {
                Gl.glFramebufferRenderbuffer(FRAMEBUFFER, COLOR_ATTACHMENT1, RENDERBUFFER, 0);
                id = target.MsaaVelocity;
                Gl.glDeleteRenderbuffers(1, &id);
                target.MsaaVelocity = 0;
                var one = COLOR_ATTACHMENT0;
                Gl.glDrawBuffers(1, &one);
            }
            if (hdr && !Drawable(second, samples, w, h))
            {
                // No multisampled half floats here: drawn without, the last pass smooths the edges (FXAA).
                samples = 1;
                Gl.glBindRenderbuffer(RENDERBUFFER, target.Depth);
                Gl.glBindFramebuffer(FRAMEBUFFER, target.Frame);
            }
        }
        if (samples <= 1)
        {
            if (target.MsaaFrame != 0)
            {
                // Smooth edges turned off: the multisampled buffers go.
                uint id = target.MsaaFrame;
                Gl.glDeleteFramebuffers(1, &id);
                id = target.MsaaColor;
                Gl.glDeleteRenderbuffers(1, &id);
                id = target.MsaaVelocity;
                if (id != 0)
                    Gl.glDeleteRenderbuffers(1, &id);
                target.MsaaFrame = target.MsaaColor = target.MsaaVelocity = 0;
            }
            Gl.glRenderbufferStorage(RENDERBUFFER, DEPTH_COMPONENT24, w, h);
            Gl.glFramebufferRenderbuffer(FRAMEBUFFER, DEPTH_ATTACHMENT, RENDERBUFFER, target.Depth);
        }
        target.Width = w;
        target.Height = h;
        target.Samples = samples;
        target.Hdr = hdr;
        target.Second = second;
        // The texture keeps its identity: one image wraps it until the next resize. The frame is imported bottom-left.
        using var backend = new GRBackendTexture(w, h, false, new GRGlTextureInfo(TEXTURE_2D, target.Color, RGBA8));
        target.Image = SKImage.FromTexture(gr, backend, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888, SKAlphaType.Premul);
    }

    static void DeleteShadowMaps(RenderTarget t)
    {
        if (t.ShadowFrames == null)
            return;
        for (var i = 0; i < t.ShadowFrames.Length; i++)
        {
            uint id = t.ShadowFrames[i];
            Gl.glDeleteFramebuffers(1, &id);
            id = t.ShadowDepths[i];
            Gl.glDeleteTextures(1, &id);
        }
        t.ShadowFrames = t.ShadowDepths = null;
    }

    void DeleteReleased(GRContext gr)
    {
        lock (_released)
        {
            foreach (var t in _released)
            {
                if (t.Context != gr)
                    continue;
                uint id = t.Frame;
                Gl.glDeleteFramebuffers(1, &id);
                id = t.Color;
                Gl.glDeleteTextures(1, &id);
                id = t.Depth;
                Gl.glDeleteRenderbuffers(1, &id);
                if (t.MsaaFrame != 0)
                {
                    id = t.MsaaFrame;
                    Gl.glDeleteFramebuffers(1, &id);
                    id = t.MsaaColor;
                    Gl.glDeleteRenderbuffers(1, &id);
                    id = t.MsaaVelocity;
                    if (id != 0)
                        Gl.glDeleteRenderbuffers(1, &id);
                }
                DeleteShadowMaps(t);
                FreePost(t);
                if (t.Behind is Level behind) FreeLevel(behind);
                if (t.PickPending is PickPending pending)
                    Gl.glDeleteSync(pending.Fence);
                if (t.PickBuffer != 0)
                {
                    id = t.PickBuffer;
                    Gl.glDeleteBuffers(1, &id);
                }
            }
            _released.Clear();
        }
    }
#endif

    /// <summary>What the depth maps show: the lights' matrices, and per object its scene, the places of its nodes and what is hidden.</summary>
    internal static long ShadowKey(Caster[] casters, RenderItem[] items, int count)
    {
        // FNV-1a over the raw bits: no generic calls, nothing allocated (the WebAssembly interpreter boxes
        // HashCode.Add's values), one multiply per 4 bytes.
        var h = 14695981039346656037UL;
        static void Mix(ref ulong h, int v) => h = (h ^ (uint)v) * 1099511628211UL;
        static void Bits(ref ulong h, ReadOnlySpan<int> bits)
        {
            foreach (var v in bits)
                Mix(ref h, v);
        }
        foreach (var c in casters)
            Bits(ref h, MemoryMarshal.Cast<Matrix4x4, int>(new ReadOnlySpan<Matrix4x4>(in c.ViewProj)));
        for (var o = 0; o < count; o++)
        {
            ref readonly var item = ref items[o];
            Mix(ref h, RuntimeHelpers.GetHashCode(item.Scene));
            if (item.Morph != null)
                foreach (var weights in item.Morph)
                    for (int j=0; j<8; j++) Mix(ref h, BitConverter.SingleToInt32Bits(weights[j]));
            Mix(ref h, item.Blob ? 1 : 0);
            if (item.Batch is { } batch)
            {
                Mix(ref h, RuntimeHelpers.GetHashCode(batch.Stream));
                Mix(ref h, batch.Stream.UploadedVersion);
                Mix(ref h, BitConverter.SingleToInt32Bits(batch.Offset));
                Mix(ref h, BitConverter.SingleToInt32Bits(batch.Left));
                Mix(ref h, BitConverter.SingleToInt32Bits(batch.Width));
            }
            if (item.Pose != null)
                Bits(ref h, MemoryMarshal.Cast<Matrix4x4, int>(item.Pose.AsSpan()));
            if (item.Hidden != null)
                foreach (var hidden in item.Hidden)
                    Mix(ref h, hidden ? 1 : 0);
            if (item.Materials != null)
                foreach (var m in item.Materials)
                    Mix(ref h, m.Hidden ? 1 : 0);
        }
        return (long)h;
    }

    /// <summary>
    /// Draws the objects into the control's texture in one pass and returns the image Skia shows of it (null when
    /// nothing could be drawn). Skia's GL state is reset after the GL calls.
    /// </summary>
    static readonly SKSamplingOptions Upscale = new(SKFilterMode.Linear);

    /// <summary>A control's 3D image on its canvas at <paramref name="w"/> x <paramref name="h"/> pixels, smoothly
    /// scaled up when it was drawn smaller (<see cref="Add3dSettings.RenderScale"/>).</summary>
    /// <remarks>
    /// Inside a parent cached as a picture in memory (<see cref="SkiaCacheType.Image"/>) a copy of the pixels is drawn:
    /// Skia reads a GPU image back once and keeps that, while this one gets new content every time it is rendered.
    /// <paramref name="copy"/> holds it, made again when the image was <paramref name="rendered"/> now.
    /// </remarks>
    public static void Show(SkiaControl control, SKCanvas canvas, SKImage image, ref SKImage copy, bool rendered, float x, float y, int w, int h)
    {
        if (rendered)
        {
            copy?.Dispose();
            copy = null;
        }

        for (var node = control; node != null; node = node.Parent as SkiaControl)
            if (node.UsingCacheType is SkiaCacheType.Image or SkiaCacheType.ImageDoubleBuffered or SkiaCacheType.ImageComposite)
            {
                copy ??= image.ToRasterImage(true);
                image = copy ?? image;
                break;
            }

        if (image.Width == w && image.Height == h)
            canvas.DrawImage(image, SKRect.Create(x, y, w, h));
        else
            canvas.DrawImage(image, SKRect.Create(x, y, w, h), Upscale);
    }

    public static SKImage Draw(DrawnView canvas, GRContext gr, RenderTarget target, RenderItem[] items, int count, in RenderStyle style, in Matrix4x4 viewProj, int w, int h)
    {
        Picks.Clear();
        Frustum3D.NewFrame();
        if (gr == null || w <= 0 || h <= 0)
            return null;
        if (gr.Backend != GRBackend.OpenGL)
        {
#if ANDROID
            if (gr.Backend == GRBackend.Vulkan)
                return VulkanRenderer3D.Draw(canvas, gr, target, items, count, style, viewProj, w, h);
#elif IOS || MACCATALYST || MACOS
            if (gr.Backend == GRBackend.Metal)
                return MetalRenderer3D.Draw(canvas, gr, target, items, count, style, viewProj, w, h);
#endif
            return null;
        }
#if IOS || MACCATALYST || MACOS
        return null;
    }
#else
#if ANDROID
        if (target.Native != null)
        {
            // The canvas went from Vulkan to GL: the Vulkan objects are left to their device.
            VulkanRenderer3D.Release(target);
            target.Native = null;
        }
#endif
        return Renderers.GetValue(gr, _ => new Renderer3D()).DrawOn(gr, target, items, count, style, viewProj, w, h);
    }

    SKImage DrawOn(GRContext gr, RenderTarget target, RenderItem[] items, int count, in RenderStyle asked, in Matrix4x4 viewProj, int w, int h)
    {
        var style = asked;
        if (!_ready)
            FirstDraw();
        if (_released.Count > 0)
            DeleteReleased(gr);
        var shaders = style.Shaders;
        var shadows = style.Shadows;
        var casters = shadows?.Casters ?? Array.Empty<Caster>();
        // The shadow maps surfaces read: their programs' variant (shaders/shadow.glsl); skinned meshes their own.
        var maps = Math.Min(casters.Length, Shadows3D.MaxCasters);
        // taps per side; 16 samples (4) is the shader text's own filter, so it keys the same program as 0
        var grid = shadows?.Grid is int g and > 0 ? g : DefaultShadowGrid;
        if (grid == 4)
            grid = 0;
        var slots = (shaders?.Slots ?? Slots.Empty).Variant(false, maps, grid);
        _mirrorScene = style.Mirror != null;
        var floor = shadows != null && shadows.Ground > 0 && casters.Length > 0;
        if (target.Context != gr || target.Image == null)
            target.Ready.Forget();
        // Bloom: the scene in half floats (light brighter than white kept), the passes after it make the control's texture.
        // Bloom and motion blur: the scene in half floats (light brighter than white kept), the passes after it make the
        // control's texture; with motion blur a velocity image is drawn with the scene.
        // Ambient occlusion: the depth drawn with the scene (the second target), darkened in the passes after it.
        var readDepth = style.PostChain != null || style.DepthOfField.HasValue;
        var hdr = (style.WantsPost || readDepth) && !_noHalfFloat;
        var motion = hdr && style.MotionBlur != null;
        var ao = hdr && style.AmbientOcclusion != null;
        var shafts = hdr && style.LightShafts != null;
        // The HDR cap lowered the samples: a GPU without that count takes fewer, never more.
        var down = hdr && Add3dSettings.HdrSamples < style.Samples;
        if (hdr)
            style.Samples = Math.Min(style.Samples, Add3dSettings.HdrSamples);
        // ANGLE builds a shader for its first target only (see DepthOf): there the depth is read from the depth buffer
        // after the scene, or with motion blur drawn on its own with the surfaces' moves, and they keep one target.
        var fromBuffer = hdr && AngleD3d;
        _movesApart = fromBuffer && motion;
        var second = fromBuffer ? 0 : SecondFormat(motion, ao || shafts || readDepth);

        Programs(target, items, count, style, slots, grid, floor);
        // The first frame's own work, one piece a frame: a panorama's textures, then the targets.
        if (SideBySide && !UploadTime.Whole && !target.Ready.Skips)
        {
            if (style.Env is { } panorama && !_envs.ContainsKey(panorama.Id))
            {
                if (_uploads.Left())
                    EnvTextures(panorama);
                _touched = true;
                target.Ready.FrameLate();
            }
            else if (target.Context != gr || target.Image == null)
            {
                EnsureTarget(gr, target, w, h, style.Samples, hdr, second, down);
                EnsurePost(target, hdr, motion, ao, shafts, w, h, readDepth, fromBuffer);
                _touched = true;
                target.Ready.FrameLate();
            }
        }

        if (!target.Ready.Complete)
        {
            var drawable = new KeptLook(this, slots, style.Shadows is { Casters.Length: > 0 });
            target.Ready.KeepLooks(items, ref drawable);
        }

        if (!target.Ready.End(items, count))
        {
            if (style.Pick != null)
                Picks.Taken = false;
            if (_touched)
                gr.ResetContext();
            _touched = false;
            return target.Ready.HasPicture ? target.Image : null;
        }

        var glass = Finish3D.HasGlass(items, count);
        var units = 0u;
        if (shaders != null)
        {
            var readsMaterial = ReadsMaterialImage(shaders.Slots);
            for (var o = 0; o < count && !readsMaterial; o++)
                if (items[o].Materials != null)
                    foreach (var m in items[o].Materials)
                        readsMaterial |= ReadsMaterialImage(m.Shaders);
            units = Math3D.ChildImages(shaders.Images.Count, readsMaterial, glass ? ChildUnits - 1 : ChildUnits);
        }

        if (floor)
            GroundProgram(grid);
        if (style.Blobs is { Corners: > 0 } && _blobProgram == 0)
            BlobProgram();
        // A panorama read without its blurred levels gets them drawn now, before the frame is bound (it draws with its own).
        EnvTextures(style.Env);
        EnsureTarget(gr, target, w, h, style.Samples, hdr, second, down);
        var post = EnsurePost(target, hdr, motion, ao, shafts, w, h, readDepth, fromBuffer);
        if (hdr && post == null)
        {
            EnsureTarget(gr, target, w, h, style.Samples = asked.Samples, hdr = motion = ao = shafts = false, second = 0);
            _movesApart = false;
        }

        style.Hdr = hdr;
        style.Velocity = motion && !_movesApart;
        style.SecondOut = second == 0 ? 0 : RenderStyle.Second(motion, ao || shafts || (hdr && readDepth));
        var frame = target.MsaaFrame != 0 ? target.MsaaFrame : post?.Frame ?? target.Frame;
        // The slots' children sample through the child sampler on units 1..; a child without an image reads the unit after them (empty).
        var slotted = shaders != null && !shaders.Slots.IsEmpty;
        if (!slotted)
            for (var o = 0; o < count && !slotted; o++)
                if (items[o].Materials != null)
                    foreach (var m in items[o].Materials)
                        slotted |= m.Shaders != null && !m.Shaders.IsEmpty;
        var imageSize = shaders?.Size ?? new Vector2(512, 512);
        if (shaders != null)
            foreach (var (name, image) in shaders.Images)
                if (name == "iImage1")
                    imageSize = new Vector2(image.Width, image.Height);

        Gl.glBindFramebuffer(FRAMEBUFFER, frame);
        Gl.glViewport(0, 0, w, h);
        Gl.glDisable(SCISSOR_TEST);
        Gl.glDisable(STENCIL_TEST);
        Gl.glDisable(BLEND);
        Gl.glColorMask(1, 1, 1, 1);
        Gl.glDepthMask(1);
        Gl.glClearColor(0, 0, 0, 0);
        Gl.glClearDepthf(1);
        Gl.glClear(COLOR_BUFFER_BIT | DEPTH_BUFFER_BIT);
        Gl.glEnable(DEPTH_TEST);
        Gl.glDepthFunc(LESS);
        Gl.glFrontFace(CCW);
        Gl.glCullFace(BACK);
        if (slotted)
            for (var k = 0u; k <= units; k++)
            {
                Gl.glActiveTexture(TEXTURE0 + 1 + k);
                Gl.glBindSampler(1 + k, _childSampler);
                Gl.glBindTexture(TEXTURE_2D, k < units ? ImageTexture(shaders.Images[(int)k].Image.Pixels) : 0);
            }
        for (var k = 0u; k < Shadows3D.MaxCasters; k++)
        {
            Gl.glActiveTexture(TEXTURE0 + ShadowUnit + k);
            Gl.glBindSampler(ShadowUnit + k, 0);
            Gl.glBindTexture(TEXTURE_2D, _noShadow);
        }
        for (var k = 0u; k < 4; k++)
            Gl.glBindSampler(MapUnit + k, 0);
        var env = EnvTextures(style.Env);
        Gl.glActiveTexture(TEXTURE0 + EnvUnit);
        Gl.glBindSampler(EnvUnit, 0);
        Gl.glBindTexture(TEXTURE_2D, env.Levels);
        Gl.glActiveTexture(TEXTURE0 + EnvRoughUnit);
        Gl.glBindSampler(EnvRoughUnit, 0);
        Gl.glBindTexture(TEXTURE_2D, env.Rough);
        Gl.glActiveTexture(TEXTURE0);
        // Skia samples its images through sampler objects and leaves one bound to the unit: a bound sampler overrides
        // the texture's own filtering, and the pictures on the model came out unfiltered (hard, stepped edges).
        Gl.glBindSampler(0, 0);
        // Joints and weights of a primitive without a skin: no joint moves it; no tangents: the normal map takes its
        // frame from the texture coordinates (generic values, used where its vertex array has no such attribute).
        Gl.glVertexAttrib4f(3, 0, 0, 0, 0);
        Gl.glVertexAttrib4f(4, 1, 0, 0, 0);
        Gl.glVertexAttrib4f(6, 0, 0, 0, 0);
        Gl.glVertexAttrib4f(7, 1, 1, 1, 1);
        // the GL state cache starts each draw empty: the last draw ended with culling and blending off
        _state = default;
        _jointAt.Clear();
        _jointFloats = _jointSent = 0;
        (_frameVp, _frameW, _frameH) = (viewProj, w, h);
        var camera = new Pass(this, style, viewProj, Eye(viewProj), w, h, units, imageSize, slots);

        // Shadows first: each casting light's depth map, the objects seen from the light.
        if (casters.Length > 0)
        {
            var map = shadows.Map;
            if (target.ShadowMapSize != map || target.ShadowFrames == null || target.ShadowFrames.Length < casters.Length)
            {
                DeleteShadowMaps(target);
                target.ShadowFrames = new uint[casters.Length];
                target.ShadowDepths = new uint[casters.Length];
                for (var k = 0; k < casters.Length; k++)
                    (target.ShadowFrames[k], target.ShadowDepths[k]) = ShadowMap(map);
                target.ShadowMapSize = map;
                target.ShadowKey = null;
            }
            // The depth maps stay while what they show stays (the lights, the objects' places, what is hidden): a still
            // scene under a moving camera draws them once. Movement and alpha slots can change them every frame: with
            // those, drawn every frame.
            static bool Moving(Slots s) => s != null && (s[Slot.Movement] != null || s[Slot.Alpha] != null);
            var still = !Moving(slots);
            for (var o = 0; o < count && still; o++)
                // snow and rain cast no shadow: their slots never redraw the maps
                if (items[o].Materials != null && items[o].Key != Particles3D.Key)
                    foreach (var m in items[o].Materials)
                        still &= !Moving(m.Shaders);
            long? key = still ? ShadowKey(casters, items, count) : null;
            if (key == null || key != target.ShadowKey)
            {
                target.ShadowKey = key;
                Gl.glColorMask(0, 0, 0, 0);
                Gl.glEnable(POLYGON_OFFSET_FILL);
                for (var k = 0; k < casters.Length; k++)
                {
                    // The sun's maps keep 24 bits here and 16 on Vulkan: its 4 steps are 4 x 256 of these. A spot's
                    // depth is not even along its way, there the smallest offset stays.
                    Gl.glPolygonOffset(1.5f, casters[k].ViewProj.M34 == 0 && !CoarseShadows ? 1024 : 4);
                    Gl.glBindFramebuffer(FRAMEBUFFER, target.ShadowFrames[k]);
                    Gl.glViewport(0, 0, map, map);
                    Gl.glClear(DEPTH_BUFFER_BIT);
                    new Pass(this, style, casters[k].ViewProj, camera.Eye, w, h, units, imageSize, slots) { Kind = 3, Bias = casters[k].Bias }.Run(items, count);
                }
                Gl.glDisable(POLYGON_OFFSET_FILL);
                Gl.glColorMask(1, 1, 1, 1);
            }
            Gl.glBindFramebuffer(FRAMEBUFFER, frame);
            Gl.glViewport(0, 0, w, h);
            for (var k = 0; k < casters.Length; k++)
            {
                Gl.glActiveTexture(TEXTURE0 + ShadowUnit + (uint)k);
                Gl.glBindTexture(TEXTURE_2D, target.ShadowDepths[k]);
            }
            Gl.glActiveTexture(TEXTURE0);
        }
        if (_movesApart)
            DrawMoves(post, items, count, style, viewProj, camera.Eye, units, imageSize, slots, ao || shafts || readDepth, frame);

        // The mirror floor first: the scene mirrored across the floor (its winding turned), faded, over nothing.
        var mirrored = false;
        if (style.Mirror is { } mirrorFloor && mirrorFloor.ViewProj(viewProj, out var mirrorVp))
        {
            Gl.glFrontFace(CW);
            new Pass(this, style, mirrorVp, Eye(mirrorVp), w, h, units, imageSize, slots) { Mirror = mirrorFloor }.Run(items, count);
            Gl.glFrontFace(CCW);
            mirrored = true;
        }
        // The environment behind everything: no depth, the scene draws over it (under the reflection, where one is drawn).
        if (style.Env != null && style.Environment is { Background: true } e)
        {
            if (mirrored)
            {
                Gl.glEnable(BLEND);
                Gl.glBlendFunc(ONE_MINUS_DST_ALPHA, ONE);
            }
            EnvBackground(style.Env.Look(e), viewProj, style);
            Gl.glDisable(BLEND);
        }
        if (target.Behind is Level old && (!glass || old.W != w || old.H != h || target.Hdr != target.BehindHdr))
        {
            FreeLevel(old);
            target.Behind = null;
        }
        if (glass)
        {
            camera.GlassTarget = target;
            camera.SourceFrame = frame;
        }
        camera.Run(items, count);
        if (glass)
        {
            Gl.glActiveTexture(TEXTURE0 + ChildUnits);
            Gl.glBindTexture(TEXTURE_2D, 0);
        }

        // The floor showing the shadows, over what is drawn, under nothing that stands on it.
        if (shadows != null && shadows.Ground > 0 && casters.Length > 0 && _grounds[grid].Program != 0)
        {
            var ground = _grounds[grid];
            Gl.glUseProgram(ground.Program);
            var vp = viewProj;
            Gl.glUniformMatrix4fv(ground.U.ViewProj, 1, 0, (float*)&vp);
            var toWorld = shadows.GroundToWorld;
            Gl.glUniformMatrix4fv(ground.ToWorld, 1, 0, (float*)&toWorld);
            Gl.glUniform1f(ground.Darkness, shadows.Ground);
            ShadowUniforms(ground.U, shadows);
            Gl.glBindVertexArray(ground.Vao);
            Gl.glBindBuffer(ARRAY_BUFFER, ground.Vbo);
            fixed (Vector3* quad = shadows.GroundQuad)
                Gl.glBufferData(ARRAY_BUFFER, 4 * sizeof(Vector3), quad, DYNAMIC_DRAW);
            Gl.glEnable(BLEND);
            Gl.glBlendFunc(ONE, ONE_MINUS_SRC_ALPHA);
            Gl.glDepthMask(0);
            Gl.glDisable(CULL_FACE);
            Gl.glDrawArrays(TRIANGLE_FAN, 0, 4);
            Gl.glDepthMask(1);
            Gl.glDisable(BLEND);
        }
        // Blob shadows, as the floor: over what is drawn, under nothing that stands on them.
        if (style.Blobs is { Corners: > 0 } blobs && _blobProgram != 0)
        {
            Gl.glUseProgram(_blobProgram);
            var vp = viewProj;
            Gl.glUniformMatrix4fv(_blobU.ViewProj, 1, 0, (float*)&vp);
            var toWorld = blobs.GroundToWorld;
            Gl.glUniformMatrix4fv(_blobToWorld, 1, 0, (float*)&toWorld);
            Gl.glUniform1f(_blobZ, blobs.Z);
            Gl.glBindVertexArray(_blobVao);
            Gl.glBindBuffer(ARRAY_BUFFER, _blobVbo);
            fixed (float* strip = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(blobs.Strip))
                Gl.glBufferData(ARRAY_BUFFER, blobs.Strip.Count * 4, strip, DYNAMIC_DRAW);
            Gl.glEnable(BLEND);
            Gl.glBlendFunc(ONE, ONE_MINUS_SRC_ALPHA);
            Gl.glDepthMask(0);
            Gl.glDisable(CULL_FACE);
            Gl.glDrawArrays(TRIANGLE_STRIP, 0, blobs.Corners);
            Gl.glDepthMask(1);
            Gl.glDisable(BLEND);
        }

        // A pick read earlier: answered once the GPU has its pixels (never waited for).
        var picks = Picks;
        if (target.PickPending is PickPending pending && ReadBack(pending.Fence, target.PickBuffer, _pickRead))
        {
            target.PickPending = null;
            picks.Answered.Add((pending.Request, false, Picked.From(pending.Surfaces, _pickRead)));
        }
        if (style.Pick is { } request)
        {
            var taken = target.PickPending == null;
            picks.Taken = taken;
            var fbo = PickTarget();
            if (taken && fbo == 0)
                picks.Answered.Add((request, true, null));
            else if (taken)
            {
                Gl.glDisable(BLEND);
                Gl.glDepthMask(1);
                Gl.glBindFramebuffer(FRAMEBUFFER, fbo);
                Gl.glViewport(0, 0, 1, 1);
                // The picked pixel made the whole 1 x 1 target.
                float nx = (request.X + 0.5f) / w * 2 - 1, ny = 1 - (request.Y + 0.5f) / h * 2;
                var vp = viewProj * Matrix4x4.CreateTranslation(-nx, -ny, 0) * Matrix4x4.CreateScale(w, h, 1);
                var surfaces = new List<(int, int, int)>();
                if (target.PickBuffer == 0)
                {
                    uint b;
                    Gl.glGenBuffers(1, &b);
                    target.PickBuffer = b;
                }
                // Respecified per pick: a fresh store, so the browser's readback copy starts clean.
                Gl.glBindBuffer(PIXEL_PACK_BUFFER, target.PickBuffer);
                Gl.glBufferData(PIXEL_PACK_BUFFER, 32, null, STREAM_READ);
                for (var mode = 1; mode <= 2; mode++)
                {
                    Gl.glClearColor(0, 0, 0, 0);
                    Gl.glClear(COLOR_BUFFER_BIT | DEPTH_BUFFER_BIT);
                    new Pass(this, style, vp, camera.Eye, w, h, units, imageSize, slots) { Kind = mode, Surfaces = surfaces }.Run(items, count);
                    // Into the buffer (offset 0, then 16) without waiting.
                    Gl.glReadPixels(0, 0, 1, 1, RGBA, FLOAT, (void*)((mode - 1) * 16));
                }
                Gl.glBindBuffer(PIXEL_PACK_BUFFER, 0);
                target.PickPending = new PickPending(request, Gl.glFenceSync(SYNC_GPU_COMMANDS_COMPLETE, 0), surfaces);
                Gl.glBindFramebuffer(FRAMEBUFFER, frame);
                Gl.glViewport(0, 0, w, h);
            }
        }

        Gl.glBindVertexArray(0);
        if (slotted)
            for (var k = 0u; k <= units + 1; k++)
            {
                Gl.glActiveTexture(TEXTURE0 + 1 + k);
                Gl.glBindTexture(TEXTURE_2D, 0);
                Gl.glBindSampler(1 + k, 0);
            }
        Gl.glActiveTexture(TEXTURE0 + MorphUnit);
        Gl.glBindTexture(TEXTURE_2D, 0);
        for (var unit = EnvRoughUnit; unit < ShadowUnit + Shadows3D.MaxCasters; unit++)
        {
            Gl.glActiveTexture(TEXTURE0 + unit);
            Gl.glBindTexture(TEXTURE_2D, 0);
        }
        Gl.glActiveTexture(TEXTURE0);
        Gl.glBindTexture(TEXTURE_2D, 0);
        Gl.glUseProgram(0);
        Gl.glDisable(DEPTH_TEST);
        Gl.glDisable(CULL_FACE);
        Gl.glDisable(BLEND);
        Gl.glDepthMask(1);
        // Nothing reads the depth after the scene, nor the samples once resolved: a tiling GPU then never writes them to memory.
        var spent = stackalloc uint[] { DEPTH_ATTACHMENT, COLOR_ATTACHMENT0, COLOR_ATTACHMENT1 };
        if (post is { DepthFrame: not 0, Motion: false })
        {
            Gl.glBindFramebuffer(READ_FRAMEBUFFER, frame);
            Gl.glBindFramebuffer(DRAW_FRAMEBUFFER, post.DepthFrame);
            Gl.glBlitFramebuffer(0, 0, w, h, 0, 0, w, h, DEPTH_BUFFER_BIT, NEAREST);
        }

        Gl.glBindFramebuffer(FRAMEBUFFER, frame);
        Gl.glInvalidateFramebuffer(FRAMEBUFFER, 1, spent);
        if (target.MsaaFrame != 0)
        {
            Gl.glBindFramebuffer(READ_FRAMEBUFFER, target.MsaaFrame);
            Gl.glBindFramebuffer(DRAW_FRAMEBUFFER, post?.Frame ?? target.Frame);
            if (second != 0)
            {
                // One target at a time: the color, then the velocity / depth.
                var buffers = stackalloc uint[] { COLOR_ATTACHMENT0, COLOR_ATTACHMENT1 };
                var secondOnly = stackalloc uint[] { 0, COLOR_ATTACHMENT1 };
                Gl.glReadBuffer(COLOR_ATTACHMENT0);
                Gl.glDrawBuffers(1, buffers);
                Gl.glBlitFramebuffer(0, 0, w, h, 0, 0, w, h, COLOR_BUFFER_BIT, NEAREST);
                Gl.glReadBuffer(COLOR_ATTACHMENT1);
                Gl.glDrawBuffers(2, secondOnly);
                Gl.glBlitFramebuffer(0, 0, w, h, 0, 0, w, h, COLOR_BUFFER_BIT, NEAREST);
                Gl.glReadBuffer(COLOR_ATTACHMENT0);
                Gl.glDrawBuffers(2, buffers);
            }
            else
                Gl.glBlitFramebuffer(0, 0, w, h, 0, 0, w, h, COLOR_BUFFER_BIT, NEAREST);
            Gl.glInvalidateFramebuffer(READ_FRAMEBUFFER, second != 0 ? 2 : 1, spent + 1);
        }
        if (post != null)
        {
            Matrix4x4.Invert(viewProj, out var inverse);
            Shafts? rays = style.LightShafts is { } ls ? Add3d.Shafts.Of(ls, style.Shaders.Lights, style.LightsToWorld, viewProj) : null;
            PostPasses(post, style.PostChain, style.DepthOfField, style.Shaders, style.Bloom, style.MotionBlur, style.AmbientOcclusion, style.AoRadius, inverse, rays, style.Tone, style.Exposure, target.Frame, style.Samples > 1 && target.Samples <= 1);
        }
        Gl.glBindFramebuffer(FRAMEBUFFER, 0);
        Gl.glBindBuffer(ARRAY_BUFFER, 0);
        gr.ResetContext();
        target.Ready.HasPicture = true;
        return target.Image;
    }

    const uint PIXEL_PACK_BUFFER = 0x88EB, STREAM_READ = 0x88E1, SYNC_GPU_COMMANDS_COMPLETE = 0x9117, RGBA32F = 0x8814;
    const uint ALREADY_SIGNALED = 0x911A, CONDITION_SATISFIED = 0x911C, FRAMEBUFFER_COMPLETE = 0x8CD5, MAP_READ_BIT = 0x0001;

    /// <summary>A pick being read back: what it asked, the fence after its reads, its surfaces by id.</summary>
    sealed record PickPending(PickRequest Request, nint Fence, List<(int Item, int Node, int Primitive)> Surfaces);

    readonly float[] _pickRead = new float[8];

    /// <summary>The context's 1 x 1 pick target (a float color: points and normals as they are, and a depth); -1 = not made yet.</summary>
    long _pickTarget = -1;

    /// <summary>The 1 x 1 pick target, made once; 0 where the GL cannot draw into floats (WebGL2 without EXT_color_buffer_float): picks on the CPU.</summary>
    uint PickTarget()
    {
        if (_pickTarget >= 0)
            return (uint)_pickTarget;
        uint color, depth, fbo;
        Gl.glGenRenderbuffers(1, &color);
        Gl.glBindRenderbuffer(RENDERBUFFER, color);
        Gl.glRenderbufferStorage(RENDERBUFFER, RGBA32F, 1, 1);
        Gl.glGenRenderbuffers(1, &depth);
        Gl.glBindRenderbuffer(RENDERBUFFER, depth);
        Gl.glRenderbufferStorage(RENDERBUFFER, DEPTH_COMPONENT24, 1, 1);
        Gl.glGenFramebuffers(1, &fbo);
        Gl.glBindFramebuffer(FRAMEBUFFER, fbo);
        Gl.glFramebufferRenderbuffer(FRAMEBUFFER, COLOR_ATTACHMENT0, RENDERBUFFER, color);
        Gl.glFramebufferRenderbuffer(FRAMEBUFFER, DEPTH_ATTACHMENT, RENDERBUFFER, depth);
        if (Gl.glCheckFramebufferStatus(FRAMEBUFFER) != FRAMEBUFFER_COMPLETE)
        {
            Gl.glDeleteFramebuffers(1, &fbo);
            Gl.glDeleteRenderbuffers(1, &color);
            Gl.glDeleteRenderbuffers(1, &depth);
            fbo = 0;
        }
        Gl.glBindRenderbuffer(RENDERBUFFER, 0);
        _pickTarget = fbo;
        return fbo;
    }

    /// <summary>The pick's two pixels into <paramref name="read"/> once <paramref name="fence"/> has passed (asked with no timeout: never waits), the fence then deleted.</summary>
    static bool ReadBack(nint fence, uint buffer, float[] read)
    {
        var done = Gl.glClientWaitSync(fence, 0, 0);
        if (done != ALREADY_SIGNALED && done != CONDITION_SATISFIED)
            return false;
        Gl.glDeleteSync(fence);
        Gl.glBindBuffer(PIXEL_PACK_BUFFER, buffer);
        fixed (float* to = read)
        {
#if BROWSER
            Gl.glGetBufferSubData(PIXEL_PACK_BUFFER, 0, 32, to);
#else
            var at = (float*)Gl.glMapBufferRange(PIXEL_PACK_BUFFER, 0, 32, MAP_READ_BIT);
            if (at != null)
            {
                for (var i = 0; i < 8; i++)
                    to[i] = at[i];
                Gl.glUnmapBuffer(PIXEL_PACK_BUFFER);
            }
#endif
        }
        Gl.glBindBuffer(PIXEL_PACK_BUFFER, 0);
        return true;
    }

    /// <summary>The shadow maps a program reads (units <see cref="ShadowUnit"/> and after); none = no shadows.</summary>
    void ShadowUniforms(in Uniforms u, Shadows3D shadows)
    {
        var n = shadows?.Casters.Length ?? 0;
        Gl.glUniform1i(u.ShadowCount, n);
        Gl.glUniform1i(u.Shadow0, (int)ShadowUnit);
        Gl.glUniform1i(u.Shadow1, (int)ShadowUnit + 1);
        if (n == 0)
            return;
        for (var k = 0; k < n; k++)
        {
            _shadowVp[k] = shadows.Casters[k].ViewProj;
            _shadowLight[k] = shadows.Casters[k].Light;
            _shadowBias[k] = shadows.Casters[k].Bias;
        }
        fixed (Matrix4x4* vp = _shadowVp)
            Gl.glUniformMatrix4fv(u.ShadowVp, n, 0, (float*)vp);
        fixed (int* light = _shadowLight)
            Gl.glUniform1iv(u.ShadowLight, n, light);
        fixed (float* bias = _shadowBias)
            Gl.glUniform1fv(u.ShadowBias, n, bias);
        Gl.glUniform1f(u.ShadowSoft, shadows.Soft);
    }

    /// <summary>Writes what the slots read: the standard inputs, the app's uniforms, the children's units.</summary>
    static void SlotInputs(Program3D p, ShaderInputs shaders, Vector2 imageSize, uint units, bool skyOff = false)
    {
        if (shaders == null)
            return;
        var size = shaders.Size;
        Gl.glUniform2f(p.Size, size.X, size.Y);
        Gl.glUniform1f(p.Time, shaders.Time);
        Gl.glUniform2f(p.Resolution, size.X, size.Y);
        Gl.glUniform2f(p.ImageResolution, imageSize.X, imageSize.Y);
        Gl.glUniform2f(p.Offset, 0, 0);
        foreach (var (name, at, n, ints, length) in p.Values)
        {
            float[] v = null;
            foreach (var (uname, values) in shaders.Uniforms)
                if (uname == name)
                    v = values;
            if (v == null)
                continue;
            if (skyOff && name is "iSkyTop" or "iSkyBottom")
                v = new float[v.Length];
            var per = n < 0 ? n * n : n;
            var count = Math.Min(v.Length / per, length);
            if (count == 0)
                continue;
            if (ints)
            {
                var iv = new int[v.Length];
                for (var i = 0; i < v.Length; i++)
                    iv[i] = (int)v[i];
                fixed (int* pi = iv)
                    switch (n)
                    {
                        case 1: Gl.glUniform1iv(at, count, pi); break;
                        case 2: Gl.glUniform2iv(at, count, pi); break;
                        case 3: Gl.glUniform3iv(at, count, pi); break;
                        default: Gl.glUniform4iv(at, count, pi); break;
                    }
                continue;
            }
            fixed (float* pf = v)
                switch (n)
                {
                    case 1: Gl.glUniform1fv(at, count, pf); break;
                    case 2: Gl.glUniform2fv(at, count, pf); break;
                    case 3: Gl.glUniform3fv(at, count, pf); break;
                    case 4: Gl.glUniform4fv(at, count, pf); break;
                    case -2: Gl.glUniformMatrix2fv(at, count, 0, pf); break;
                    case -3: Gl.glUniformMatrix3fv(at, count, 0, pf); break;
                    default: Gl.glUniformMatrix4fv(at, count, 0, pf); break;
                }
        }
        foreach (var (name, at) in p.Children)
        {
            // iMaterialImage: the surface's own texture, bound per surface on the unit after the empty one.
            var unit = units;
            if (name == "iMaterialImage")
                unit = units + 1;
            else
                for (var k = 0; k < units; k++)
                    if (shaders.Images[k].Name == name)
                        unit = (uint)k;
            Gl.glUniform1i(at, 1 + (int)unit);
        }
    }

    /// <summary>
    /// One draw of every item through one view: Kind 0 = the frame, 1-2 = a pick (one pixel, see the fragment shader's
    /// pick block), 3 = a shadow map (opaque surfaces only, depth).
    /// </summary>
    /// <summary>The surfaces write their color alone now: their moves are drawn by themselves (<see cref="MovesOf"/>).</summary>
    bool _movesApart;

    /// <summary>The second image by itself: the same surfaces at the same places, the nearest one's move and depth.</summary>
    void DrawMoves(Post3D post, RenderItem[] items, int count, RenderStyle style, in Matrix4x4 viewProj, Vector4 eye, uint units, Vector2 imageSize, Slots slots, bool depth, uint frame)
    {
        style.Velocity = true;
        style.SecondOut = RenderStyle.Second(true, depth);
        Gl.glBindFramebuffer(FRAMEBUFFER, post.SecondFrame);
        Gl.glClearColor(0, 0, 0, 0);
        Gl.glClear(COLOR_BUFFER_BIT | DEPTH_BUFFER_BIT);
        if (style.Mirror is { } floor && floor.ViewProj(viewProj, out var mirrored))
        {
            Gl.glFrontFace(CW);
            new Pass(this, style, mirrored, Eye(mirrored), post.W, post.H, units, imageSize, slots) { Mirror = floor, MovesOnly = true }.Run(items, count);
            Gl.glFrontFace(CCW);
        }

        new Pass(this, style, viewProj, eye, post.W, post.H, units, imageSize, slots) { MovesOnly = true }.Run(items, count);
        Gl.glBindFramebuffer(FRAMEBUFFER, frame);
    }

    sealed class Pass
    {
        readonly Renderer3D _r;
        readonly RenderStyle _style;
        readonly Matrix4x4 _viewProj;
        readonly Frustum3D _frustum;
        public readonly Vector4 Eye;
        readonly int _w, _h;
        readonly uint _units;
        readonly Vector2 _imageSize;
        readonly Slots _slots;
        readonly int _run;
        public int Kind;
        /// <summary>A shadow map's pass (Kind 3): its <see cref="Caster.Bias"/>.</summary>
        public float Bias;
        /// <summary>This pass draws the velocity image too: the camera's pass with motion blur on.</summary>
        bool _velocity => Kind == 0 && _style.Velocity;
        /// <summary>What opaque surfaces of this pass write into the second target (<see cref="RenderStyle.SecondOut"/>).</summary>
        int _second => Kind == 0 ? _style.SecondOut : 0;
        /// <summary>A pick's surfaces (Kind 1): item, node and primitive by their id, counted from 1.</summary>
        public List<(int Item, int Node, int Primitive)> Surfaces;
        /// <summary>The mirror floor's pass: the view mirrored across the floor; null = any other pass.</summary>
        public Mirror? Mirror;
        /// <summary>The opaque surfaces into the second image alone (<see cref="MovesOf"/>).</summary>
        public bool MovesOnly;
        Program3D _current;
        bool _outlinePass;
        /// <summary>The step that writes depth only, before the lit one (<see cref="Prepass"/>).</summary>
        bool _depthOnly;
        /// <summary>The camera of the frame before (mirrored in the mirror's pass); this frame's without one.</summary>
        Matrix4x4 CameraBefore => _style.Before is { } b ? (Mirror is { } m ? m.Matrix * b : b) : _viewProj;
        /// <summary>This pass draws some surfaces instanced (<see cref="Renderer3D._batch"/>).</summary>
        bool _batched;

        public Pass(Renderer3D r, in RenderStyle style, in Matrix4x4 viewProj, Vector4 eye, int w, int h, uint units, Vector2 imageSize, Slots slots)
        {
            _r = r;
            _style = style;
            _viewProj = viewProj;
            _frustum = new Frustum3D(viewProj);
            Eye = eye;
            _w = w;
            _h = h;
            _units = units;
            _imageSize = imageSize;
            _slots = slots;
            _run = ++r._run;
        }

        /// <summary>
        /// Puts a program in use: what it reads for the whole pass the first time (a program keeps its uniforms), the
        /// pass's own values each time.
        /// </summary>
        /// <summary>The level of detail a surface draws in this pass (0 = in full): none in a pick, by the map's bias in a shadow map.</summary>
        int LevelOf(in RenderItem item, int node, Primitive3D p, int prim, bool skinned, GpuModel gpu, int mesh)
        {
            if (Kind is 1 or 2 || skinned)
                return 0;
            var level = Lod3D.Of(item, node, p, prim, _r._frameVp, _r._frameW, _r._frameH, Kind == 3 ? Bias : 0);
            if (level <= 0)
                return 0;
            if (gpu.Lods[mesh][prim] == null)
            {
                // Uploading indices unbinds the current VAO.
                RestoreElements();
                _vao = 0;
            }
            return LodOf(gpu, mesh, prim, p) != null ? level : 0;
        }

        public RenderTarget GlassTarget;
        public uint SourceFrame;
        // Resolve opaque color once per view. Keep depth, viewport and draw attachments intact.
        void CopyBehind()
        {
            Gl.glActiveTexture(TEXTURE0 + ChildUnits);
            Gl.glBindSampler(ChildUnits, 0);
            if (GlassTarget.Behind is not Level dst)
            {
                dst = FloatLevel(_w, _h, GlassTarget.Hdr ? RGBA16F : RGBA8, RGBA);
                GlassTarget.Behind = dst;
                GlassTarget.BehindHdr = GlassTarget.Hdr;
            }
            Gl.glBindFramebuffer(READ_FRAMEBUFFER, SourceFrame);
            Gl.glBindFramebuffer(DRAW_FRAMEBUFFER, dst.Frame);
            Gl.glBlitFramebuffer(0,0,_w,_h,0,0,_w,_h,COLOR_BUFFER_BIT,NEAREST);
            Gl.glBindFramebuffer(FRAMEBUFFER, SourceFrame);
            Gl.glBindTexture(TEXTURE_2D, dst.Texture);
            Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MIN_FILTER, (int)LINEAR_MIPMAP_LINEAR);
            Gl.glGenerateMipmap(TEXTURE_2D);
            Gl.glActiveTexture(TEXTURE0);
        }

        void Use(Program3D p)
        {
            _current = p;
            var u = p.U;
            Gl.glUseProgram(p.Id);
            // 4 = depth only: placed as the lit step places it (3 would place it for a light), the lighting skipped.
            Gl.glUniform1i(u.Pick, _depthOnly ? 4 : Kind);
            Gl.glUniform1i(u.OutlinePass, _outlinePass ? 1 : 0);
            Gl.glUniform1f(u.Outline, _outlinePass ? _style.Outline : 0);
            _r._state.Texture = 0;
            if (p.Primed == _run)
                return;
            p.Primed = _run;
            var vp = _viewProj;
            Gl.glUniformMatrix4fv(u.ViewProj, 1, 0, (float*)&vp);
            Gl.glUniformMatrix4fv(u.TransmitVp, 1, 0, (float*)&vp);
            Gl.glUniform1i(u.TransmitMap, GlassTarget == null ? 0 : (int)ChildUnits);
            var light = Light;
            Gl.glUniform3fv(u.Light, 1, (float*)&light);
            var eye = Eye;
            Gl.glUniform4fv(u.Eye, 1, (float*)&eye);
            Gl.glUniform1i(u.Texture, 0);
            Gl.glUniform1i(u.JointRows, (int)JointUnit);
            Gl.glUniform1i(u.NormalMap, (int)MapUnit);
            Gl.glUniform1i(u.MrMap, (int)MapUnit + 1);
            Gl.glUniform1i(u.EmissiveMap, (int)MapUnit + 2);
            Gl.glUniform1i(u.OcclusionMap, (int)MapUnit + 3);
            Gl.glUniform1i(u.Look, (int)_style.Look);
            Gl.glUniform1i(u.Tone, _style.Tone == ToneMapping.AcesFilmic ? 1 : 0);
            Gl.glUniform1f(u.Exposure, _style.Exposure);
            // With bloom: light out as it is (linear, brighter than white kept), the last pass tone maps it.
            Gl.glUniform1i(u.Hdr, _style.Hdr ? 1 : 0);
            // Without a second target no surface writes into it (with it: per node, DrawItem).
            if (_second == 0)
                Gl.glUniform1i(u.Velocity, 0);
            var mirror = Mirror is { } mf ? mf.Plane : Vector4.Zero;
            Gl.glUniform4fv(u.Mirror, 1, (float*)&mirror);
            var fade = Mirror?.Fade ?? Vector2.Zero;
            Gl.glUniform2f(u.MirrorFade, fade.X, fade.Y);
            var fog = _style.Fog;
            var c = fog.Color;
            var color = c == null ? Vector3.Zero : new Vector3(MathF.Pow(c.Red, 2.2f), MathF.Pow(c.Green, 2.2f), MathF.Pow(c.Blue, 2.2f));
            Gl.glUniform1i(u.Fog, (int)fog.Kind);
            Gl.glUniform3fv(u.FogColor, 1, (float*)&color);
            if (fog.Kind == FogKind.Linear)
                Gl.glUniform2f(u.FogRange, fog.Near, fog.Far);
            else
                Gl.glUniform2f(u.FogRange, fog.Density, 0);
            Gl.glUniform2f(u.Viewport, _w, _h);
            var outlineColor = _style.OutlineColor;
            Gl.glUniform4fv(u.OutlineColor, 1, (float*)&outlineColor);
            _r.ShadowUniforms(u, Kind == 0 ? _style.Shadows : null);
            // An environment lights from all around in place of the lights' sky.
            var env = _style.Env;
            Gl.glUniform1i(u.Env, (int)EnvUnit);
            Gl.glUniform1i(u.EnvRough, (int)EnvRoughUnit);
            Gl.glUniform1i(u.EnvOn, env != null ? 1 : 0);
            if (env != null)
            {
                fixed (float* sh = env.Sh)
                    Gl.glUniform4fv(u.EnvSh, 9, sh);
                var look = env.Look(_style.Environment.Value);
                Gl.glUniform4fv(u.EnvLook, 1, (float*)&look);
            }
            SlotInputs(p, _style.Shaders, _imageSize, _units, env != null);
        }

        public void Run(RenderItem[] items, int count)
        {
            // The outline first (back faces pushed out), then opaque, then blended, each in tree order; a shadow map:
            // what blocks the light, opaque surfaces only.
            _vao = 0;
            _mapsModel = null;
            var first = Kind == 0 && _style.Outline > 0 ? 0 : 1;
            var last = Kind == 3 || MovesOnly ? 1 : 2;
            for (var pass = first; pass <= last; pass++)
            {
                _outlinePass = pass == 0;
                var blendPass = pass == 2;
                _current = null;
                Gl.glCullFace(_outlinePass ? FRONT : BACK);
                if (blendPass && GlassTarget != null) CopyBehind();
                if (blendPass && Kind == 0)
                {
                    Gl.glEnable(BLEND);
                    Gl.glBlendFunc(ONE, ONE_MINUS_SRC_ALPHA);
                    Gl.glDepthMask(0);
                }
                // Equal surfaces of several objects: one instanced draw, led by the first of them.
                _batched = !NoInstancing && !_style.DisableAutoInstance && !(_outlinePass && _style.OutlineTarget != null) && !blendPass && (Kind == 0 || Kind == 3) && Batch(items, count);
                if (Prepass && pass == 1 && Kind == 0 && Mirror == null && !MovesOnly)
                {
                    _depthOnly = true;
                    Gl.glColorMask(0, 0, 0, 0);
                    DrawItems(items, count, false);
                    Gl.glColorMask(1, 1, 1, 1);
                    _depthOnly = false;
                    // The program in use still skips the lighting: its values for this step go in again.
                    _current = null;
                    Gl.glDepthFunc(LEQUAL);
                }
                DrawItems(items, count, blendPass);
                RestoreElements();
            }
            Gl.glDepthFunc(LESS);
            Gl.glDisable(BLEND);
            Gl.glDepthMask(1);
        }

        void DrawItems(RenderItem[] items, int count, bool blendPass)
        {
            for (var o = 0; o < count; o++)
                // Snow and rain are never picked (a tap goes through them) and cast no shadow.
                if ((!_batched || !_r._followers[o]) && (Kind == 0 || items[o].Key != Particles3D.Key) && !(Kind == 3 && items[o].Blob))
                    DrawItem(o, items[o], blendPass);
        }

        /// <summary>The program a surface draws with and its cut, as the draw loop picks them.</summary>
        Program3D ProgramOf(in RenderItem item, Primitive3D p, bool skinned, out Material3D material, out MaterialOverride changed, out float cut)
        {
            var r = _r;
            var scene = item.Scene;
            var materialIndex = p.Material;
            material = materialIndex >= 0 && materialIndex < scene.Materials.Length ? scene.Materials[materialIndex] : null;
            changed = item.Materials != null && materialIndex >= 0 && materialIndex < item.Materials.Length ? item.Materials[materialIndex] : default;
            var keyed = KeyOf(scene, material, changed, skinned && p.Joints.Length > 0, _slots, out cut);
            if (p.TargetCount > 0)
            {
                var morph = r.MorphProgram(keyed, r._mirrorScene);
                if (morph.Error == null)
                    return Kind == 3 ? r.DepthOf(morph) : MovesOnly && !morph.Blend ? r.MovesOf(morph) : morph;
            }

            // A crowd asks for the same variant surface after surface: the last answer is kept for the pass.
            if (!ReferenceEquals(keyed, _lastSlots))
            {
                _lastSlots = keyed;
                _lastProgram = r.Of(keyed, r._mirrorScene);
                if (_lastProgram.Error != null)
                    _lastProgram = r.Fallback(keyed);
                if (Kind == 3)
                    _lastProgram = r.DepthOf(_lastProgram);
                else if (MovesOnly && !_lastProgram.Blend)
                    _lastProgram = r.MovesOf(_lastProgram);
            }

            return _lastProgram;
        }

        Slots _lastSlots;
        Program3D _lastProgram;

        /// <summary>
        /// Groups the opaque surfaces of this pass that can draw in one call (same skips as <see cref="DrawItem"/>),
        /// fills the instance buffer and the joint rows texture (bound on <see cref="JointUnit"/>); true when some are.
        /// </summary>
        bool Batch(RenderItem[] items, int count)
        {
            var r = _r;
            r._batch.Clear();
            r._groupOf.Clear();
            if (r._followers.Length < count)
                r._followers = new bool[count];
            else
                Array.Clear(r._followers, 0, count);
            var groups = 0;
            for (var o = 0; o < count; o++)
            {
                ref readonly var item = ref items[o];
                if (item.LeftOut || item.Batch != null || Kind != 0 && item.Key == Particles3D.Key || Kind == 3 && item.Blob)
                    continue;
                var scene = item.Scene;
                var gpu = r.Model(scene);
                var kept = Frustum3D.Kept(item, _slots);
                for (var i = 0; i < scene.Nodes.Length; i++)
                {
                    var node = scene.Nodes[i];
                    if (node.Mesh < 0 || node.Mesh >= gpu.Vaos.Length || item.Hidden[i])
                        continue;
                    var skinned = node.Skin >= 0 && node.Skin < scene.Skins.Length;
                    var primitives = scene.Meshes[node.Mesh];
                    for (var k = 0; k < primitives.Length; k++)
                    {
                        var p = primitives[k];
                        var program = ProgramOf(item, p, skinned, out var material, out var changed, out var cut);
                        if (p.TargetCount > 0 || p.Colors != null || p.NormalMetalUvs != null || changed.Hidden || (material?.Blend ?? false) || program.Blend || (changed.Transmission ?? material?.Transmission ?? default).X > 0)
                            continue;
                        if (!kept && p.TargetCount == 0 && !_frustum.MayShow(item, i, p, Kind == 3))
                            continue;
                        var f = item.Field;
                        var color = SurfaceColor(material, changed);
                        var level = LevelOf(item, i, p, k, skinned, gpu, node.Mesh);
                        // On ANGLE (Direct3D) an instanced draw of a dense mesh costs more than the same copies drawn one at
                        // a time (Intel Arc, 5000 barrels of 9000 indices: 22 vs 60 fps; at 1700 indices instanced holds 60).
                        if (r.AngleD3d && (level > 0 ? LodOf(gpu, node.Mesh, k, p).Counts[level - 1] : gpu.Counts[node.Mesh][k]) > AngleBatchMax)
                            continue;
                        var key = new BatchKey(scene, node.Mesh, k, level, program, cut, changed.HasRoughness ? changed.Roughness : float.NaN, changed.Clearcoat, changed.Anisotropy, changed.Image,
                            (program.Ready ? program : program.Single ?? program).U.MaterialImage >= 0 ? color : default, skinned ? node.Skin : -1, item.Mouse,
                            new Matrix4x4(f.M11, f.M12, f.M13, f.M14, f.M21, f.M22, f.M23, f.M24, f.M31, f.M32, f.M33, f.M34, 0, 0, 0, 0));
                        var g = r.GroupOf(key, ref groups, out var added);
                        if (added)
                        {
                            if (g == r._groups.Count)
                            {
                                r._groups.Add(new List<(int, int, int, Vector4)>());
                                r._groupPrograms.Add(program);
                            }

                            r._groups[g].Clear();
                            r._groupPrograms[g] = program;
                        }
                        r._groups[g].Add((o, i, k, color));
                    }
                }
            }
            var copies = 0;
            for (var g = 0; g < groups; g++)
            {
                if (r._groups[g].Count < 2)
                    continue;
                // The program for copies is not built yet: these are drawn one at a time until it is.
                if (r.Soon(r._groupPrograms[g]))
                    copies += r._groups[g].Count;
                else
                    r._groups[g].Clear();
            }

            if (copies == 0)
                return false;
            if (r._instances.Length < copies * InstanceFloats)
                r._instances = new float[Math.Max(copies, r._instances.Length / InstanceFloats * 2) * InstanceFloats];
            var at = 0;
            var camera = CameraBefore;
            for (var g = 0; g < groups; g++)
            {
                var group = r._groups[g];
                if (group.Count < 2)
                    continue;
                var start = at / InstanceFloats;
                for (var c = 0; c < group.Count; c++)
                {
                    var (o, i, k, color) = group[c];
                    ref readonly var item = ref items[o];
                    var scene = item.Scene;
                    var node = scene.Nodes[i];
                    var p = scene.Meshes[node.Mesh][k];
                    var skinned = node.Skin >= 0 && node.Skin < scene.Skins.Length;
                    // As the draw loop: a skinned mesh is placed by its joints, its blur is the camera's.
                    var model = skinned ? Matrix4x4.Identity : item.Pose[i];
                    Matrix4x4 before;
                    if (!_velocity)
                        before = Matrix4x4.Identity;
                    else if (skinned)
                        before = camera;
                    else if (item.Before != null && i < item.Before.Length)
                        Math3D.Multiply(in item.Before[i], in camera, out before);
                    else
                        Math3D.Multiply(in model, in _viewProj, out before);
                    if (skinned && p.Joints.Length > 0)
                    {
                        if (!r._jointAt.TryGetValue(JointKey(o, node.Skin), out var row))
                        {
                            row = r._jointFloats / 16;
                            scene.OverJoints(node.Skin, MaxJoints);
                            var n = scene.JointMatrices(node.Skin, item.Pose, r._joints);
                            if (r._jointData.Length < r._jointFloats + n * 16)
                                Array.Resize(ref r._jointData, Math.Max(r._jointData.Length * 2, r._jointFloats + n * 16));
                            MemoryMarshal.Cast<Matrix4x4, float>(r._joints.AsSpan(0, n)).CopyTo(r._jointData.AsSpan(r._jointFloats));
                            r._jointFloats += n * 16;
                            r._jointAt[JointKey(o, node.Skin)] = row;
                        }
                        // The first value of an identity matrix carries where its joints start.
                        model.M11 = row;
                    }
                    if (c != 0 && scene.Nodes.Length == 1 && scene.Meshes[node.Mesh].Length == 1)
                        r._followers[o] = true;
                    else
                        r._batch[SurfaceKey(o, i, k)] = (start, c == 0 ? group.Count : 0);
                    ref readonly var f = ref item.Field;
                    // GL reads the matrices by columns: the rows of GL's matrix are System.Numerics' columns. Written
                    // value by value: spans and copies cost more than the values on the WebAssembly interpreter.
                    var d = r._instances;
                    d[at] = model.M11; d[at + 1] = model.M21; d[at + 2] = model.M31; d[at + 3] = model.M41;
                    d[at + 4] = model.M12; d[at + 5] = model.M22; d[at + 6] = model.M32; d[at + 7] = model.M42;
                    d[at + 8] = model.M13; d[at + 9] = model.M23; d[at + 10] = model.M33; d[at + 11] = model.M43;
                    d[at + 12] = color.X; d[at + 13] = color.Y; d[at + 14] = color.Z; d[at + 15] = color.W;
                    d[at + 16] = f.M41; d[at + 17] = f.M42; d[at + 18] = f.M43; d[at + 19] = f.M44;
                    d[at + 20] = before.M11; d[at + 21] = before.M12; d[at + 22] = before.M13; d[at + 23] = before.M14;
                    d[at + 24] = before.M21; d[at + 25] = before.M22; d[at + 26] = before.M23; d[at + 27] = before.M24;
                    d[at + 28] = before.M31; d[at + 29] = before.M32; d[at + 30] = before.M33; d[at + 31] = before.M34;
                    d[at + 32] = before.M41; d[at + 33] = before.M42; d[at + 34] = before.M43; d[at + 35] = before.M44;
                    at += InstanceFloats;
                }
            }
            // ponytail: more joints than one texture of JointRowsMax rows holds draws one at a time.
            if (r._jointFloats / 4 > JointRow * JointRowsMax)
            {
                r._batch.Clear();
                return false;
            }
            if (r._instanceBuffer == 0)
            {
                uint id;
                Gl.glGenBuffers(1, &id);
                r._instanceBuffer = id;
            }
            Gl.glBindBuffer(ARRAY_BUFFER, r._instanceBuffer);
            fixed (float* d = r._instances)
                Gl.glBufferData(ARRAY_BUFFER, at * 4, d, STREAM_DRAW);
            Gl.glBindBuffer(ARRAY_BUFFER, 0);
            if (r._jointSent < r._jointFloats)
            {
                var need = (r._jointFloats / 4 + JointRow - 1) / JointRow;
                if (r._jointData.Length < need * JointRow * 4)
                    Array.Resize(ref r._jointData, need * JointRow * 4);
                if (r._jointTexture == 0)
                {
                    uint id;
                    Gl.glGenTextures(1, &id);
                    r._jointTexture = id;
                }
                Gl.glActiveTexture(TEXTURE0 + JointUnit);
                Gl.glBindTexture(TEXTURE_2D, r._jointTexture);
                if (need > r._jointHeight)
                {
                    r._jointHeight = Math.Min((int)BitOperations.RoundUpToPowerOf2((uint)need), JointRowsMax);
                    Gl.glTexImage2D(TEXTURE_2D, 0, (int)RGBA32F, JointRow, r._jointHeight, 0, RGBA, FLOAT, null);
                    Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MIN_FILTER, (int)NEAREST);
                    Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MAG_FILTER, (int)NEAREST);
                }
                fixed (float* j = r._jointData)
                    Gl.glTexSubImage2D(TEXTURE_2D, 0, 0, 0, JointRow, need, RGBA, FLOAT, j);
                r._jointSent = r._jointFloats;
            }
            if (r._jointTexture != 0)
            {
                Gl.glActiveTexture(TEXTURE0 + JointUnit);
                // A sampler object's filtering would leave a float texture incomplete: texelFetch reads it as is.
                Gl.glBindSampler(JointUnit, 0);
                Gl.glBindTexture(TEXTURE_2D, r._jointTexture);
            }
            Gl.glActiveTexture(TEXTURE0);
            return true;
        }

        static Vector4 SurfaceColor(Material3D material, in MaterialOverride changed) =>
            changed.HasColor ? changed.Color : material?.Color ?? new Vector4(0.8f, 0.8f, 0.8f, 1);

        // Keep consecutive draws of one primitive on the same VAO and index buffer.
        uint _vao, _lodBuffer, _originalElements;
        GpuModel _mapsModel;
        Material3D _mapsMaterial;
        int _maps;

        void RestoreElements()
        {
            if (_lodBuffer != 0)
            {
                Gl.glBindBuffer(ELEMENT_ARRAY_BUFFER, _originalElements);
                _lodBuffer = 0;
            }
        }

        void DrawItem(int o, in RenderItem item, bool blendPass)
        {
            if (item.LeftOut)
                return;
            var r = _r;
            var scene = item.Scene;
            var gpu = r.Model(scene);
            var nodes = scene.Nodes;
            // Surfaces outside the pass's frustum are not drawn.
            var kept = Frustum3D.Kept(item, _slots);
            for (var i = 0; i < nodes.Length; i++)
            {
                var node = nodes[i];
                if (node.Mesh < 0 || node.Mesh >= gpu.Vaos.Length || item.Hidden[i] || _outlinePass && !_style.Outlines(item.Key, i))
                    continue;
                var skinned = node.Skin >= 0 && node.Skin < scene.Skins.Length;
                var primitives = scene.Meshes[node.Mesh];
                var vaos = gpu.Vaos[node.Mesh];
                var counts = gpu.Counts[node.Mesh];
                // The joints are posed once per node, at its first surface drawn in this pass (none in a pass that
                // draws none of it, as the blended pass of an opaque crowd).
                var jointCount = -1;
                // The node's matrices go to the program of its first surface (again when a surface after it takes another program).
                Program3D nodeSet = null;
                for (var k = 0; k < primitives.Length; k++)
                {
                    var p = primitives[k];
                    var materialIndex = p.Material;
                    var program = ProgramOf(item, p, skinned, out var material, out var changed, out var cut);
                    var trans = changed.Transmission ?? material?.Transmission ?? default;
                    var blend = (material?.Blend ?? false) || program.Blend || trans.X > 0;
                    // A cut surface leaves holes: it writes its depth where it is lit.
                    if (changed.Hidden || blend != blendPass || _depthOnly && cut > 0)
                        continue;
                    if (!kept && p.TargetCount == 0 && !_frustum.MayShow(item, i, p, Kind == 3))
                        continue;
                    // Drawn by its group's leader.
                    (int Start, int Count) lead = default;
                    var instanced = _batched && r._batch.TryGetValue(SurfaceKey(o, i, k), out lead);
                    if (item.Batch is { } batch)
                    {
                        if (Kind is 1 or 2) continue;
                        instanced = true;
                        lead = (0, batch.Count);
                    }
                    if (instanced && lead.Count == 0)
                        continue;
                    program = r.Use(program, instanced, p.HasOwnStreams && item.Batch == null);
                    if (_current != program)
                    {
                        Use(program);
                        nodeSet = null;
                    }
                    var u = program.U;
                    if (nodeSet != program)
                    {
                        // A skinned mesh is placed by its joints only (glTF ignores its node's transform); the object's
                        // place is in the joints' world matrices.
                        nodeSet = program;
                        var model = skinned ? Matrix4x4.Identity : item.Pose[i];
                        if (skinned && jointCount < 0)
                        {
                            scene.OverJoints(node.Skin, GlJoints());
                            jointCount = scene.JointMatrices(node.Skin, item.Pose, r._joints);
                        }
                        if (skinned)
                            fixed (Matrix4x4* j = r._joints)
                                Gl.glUniformMatrix4fv(u.Joints, Math.Min(jointCount, GlJoints()), 0, (float*)j);
                        if (item.Batch != null)
                            model = item.Batch.Parameters;
                        Gl.glUniformMatrix4fv(u.Model, 1, 0, (float*)&model);
                        if (_velocity)
                        {
                            // Where the node was the frame before: its camera, its matrix then (a skinned mesh: the
                            // camera's move only; a new object: where it is now, no blur).
                            var camera = CameraBefore;
                            var before = skinned ? camera
                                : item.Before != null && i < item.Before.Length ? Math3D.Multiply(in item.Before[i], in camera)
                                : Math3D.Multiply(in model, in _viewProj);
                            Gl.glUniformMatrix4fv(u.Before, 1, 0, (float*)&before);
                        }
                        // Blended surfaces leave the move and depth of what is under them.
                        if (_second != 0)
                            Gl.glUniform1i(u.Velocity, blendPass ? 0 : _second);
                        if (u.Mouse >= 0 && item.Mouse != program.LastMouse)
                        {
                            var mouse = item.Mouse;
                            program.LastMouse = mouse;
                            Gl.glUniform4fv(u.Mouse, 1, (float*)&mouse);
                        }
                        if (u.Field >= 0 && item.Field != program.LastField)
                        {
                            var field = item.Field;
                            program.LastField = field;
                            Gl.glUniformMatrix4fv(u.Field, 1, 0, (float*)&field);
                        }
                    }
                    var color = changed.HasColor ? changed.Color : material?.Color ?? new Vector4(0.8f, 0.8f, 0.8f, 1);
                    // An image put on the material from code, else the file's own.
                    var image = changed.Image?.Pixels ?? (material != null && material.Texture >= 0 && material.Texture < scene.Images.Length ? scene.Images[material.Texture] : null);
                    var texture = changed.Image != null ? r.ImageTexture(changed.Image.Pixels)
                        : material != null && material.Texture >= 0 && material.Texture < gpu.Textures.Length ? gpu.Textures[material.Texture] : 0u;
                    // GL state set only when it changes: a crowd of one model repeats the same state per object.
                    var cull = !((material?.DoubleSided ?? false) && !_outlinePass);
                    if (r._state.Cull != (cull ? 1 : 2))
                    {
                        if (cull)
                            Gl.glEnable(CULL_FACE);
                        else
                            Gl.glDisable(CULL_FACE);
                        r._state.Cull = cull ? 1 : 2;
                    }
                    Uniform(u.Color, ref program.LastColor, color);
                    Uniform(u.Transmission, ref program.LastTransmission, GlassTarget != null && blendPass ? trans : default);
                    var coat = changed.Clearcoat ?? material?.Clearcoat ?? default;
                    if (u.Coat >= 0 && program.LastCoat != coat)
                    {
                        Gl.glUniform2f(u.Coat, coat.X, coat.Y);
                        program.LastCoat = coat;
                    }
                    var brush = changed.Anisotropy ?? material?.Anisotropy ?? default;
                    if (u.Aniso >= 0 && program.LastAniso != brush)
                    {
                        Vector3 direction = new(brush.X, MathF.Cos(brush.Y), MathF.Sin(brush.Y));
                        Gl.glUniform3fv(u.Aniso, 1, (float*)&direction);
                        program.LastAniso = brush;
                    }
                    Uniform(u.Rough, ref program.LastRough, changed.HasRoughness ? changed.Roughness : material?.Roughness ?? 1);
                    Uniform(u.Cut, ref program.LastCut, cut);
                    Uniform(u.Material, ref program.LastMaterial, materialIndex);
                    if (u.MaterialImage >= 0)
                    {
                        // The material's base texture, else a 1 x 1 of its color (sRGB, as images are).
                        var own = texture != 0 ? texture : r.ColorTexture(color);
                        if (u.MaterialImageResolution >= 0)
                            Gl.glUniform2f(u.MaterialImageResolution, image?.Width ?? 1, image?.Height ?? 1);
                        Gl.glActiveTexture(TEXTURE0 + 2 + _units);
                        Gl.glBindSampler(2 + _units, r._childSampler);
                        Gl.glBindTexture(TEXTURE_2D, own);
                        Gl.glActiveTexture(TEXTURE0);
                    }
                    var maps = 0;
                    if (Kind == 0 && material != null && ReferenceEquals(_mapsModel, gpu) && ReferenceEquals(_mapsMaterial, material))
                        maps = _maps;
                    else if (Kind == 0 && material != null && !MovesOnly)
                    {
                        int Map(uint unit, int imageIndex)
                        {
                            if (imageIndex < 0 || imageIndex >= gpu.Textures.Length)
                                return 0;
                            Gl.glActiveTexture(TEXTURE0 + MapUnit + unit);
                            Gl.glBindTexture(TEXTURE_2D, gpu.Textures[imageIndex]);
                            return 1 << (int)unit;
                        }
                        maps = Map(0, material.NormalMap) | Map(1, material.MetalRoughMap) | Map(2, material.EmissiveMap) | Map(3, material.OcclusionMap) | (material.Unlit ? 16 : 0);
                        _mapsModel = gpu;
                        _mapsMaterial = material;
                        _maps = maps;
                        if (maps != 0)
                            Gl.glActiveTexture(TEXTURE0);
                    }
                    Uniform(u.Maps, ref program.LastMaps, p.NormalMetalUvs != null ? maps | 32 : maps);
                    Uniform(u.NormalScale, ref program.LastNormalScale, material?.NormalScale ?? 1);
                    Uniform(u.Metal, ref program.LastMetal, material?.Metallic ?? 0);
                    Uniform(u.Emissive, ref program.LastEmissive, material?.Emissive ?? Vector3.Zero);
                    Uniform(u.OcclusionStrength, ref program.LastOcclusion, material?.OcclusionStrength ?? 1);
                    if (r._state.Texture != texture + 1)
                    {
                        Gl.glUniform1i(u.Textured, texture != 0 ? 1 : 0);
                        Gl.glBindTexture(TEXTURE_2D, texture);
                        r._state.Texture = texture + 1;
                    }
                    if (Kind == 1)
                    {
                        Surfaces.Add((item.Key, i, k));
                        Gl.glUniform1f(u.PickId, Surfaces.Count);
                    }
                    if (p.TargetCount > 0 && u.MorphCount >= 0)
                    {
                        Gl.glUniform1i(u.MorphCount, p.TargetCount);
                        Gl.glUniform1i(u.MorphData, (int)MorphUnit);
                        Gl.glActiveTexture(TEXTURE0 + MorphUnit);
                        Gl.glBindSampler(MorphUnit, 0);
                        Gl.glBindTexture(TEXTURE_2D, gpu.Morph[p]);
                        Gl.glActiveTexture(TEXTURE0);
                        var weights = item.Morph == null ? node.Rest.Morph : item.Morph[i];
                        Gl.glUniform1fv(u.MorphWeights, p.TargetCount, (float*)&weights);
                    }
                    var level = LevelOf(item, i, p, k, skinned, gpu, node.Mesh);
                    var lod = level > 0 ? gpu.Lods[node.Mesh][k] : null;
                    var indexCount = lod != null ? lod.Counts[level - 1] : counts[k];
                    var indexAt = lod != null ? lod.Offsets[level - 1] : 0;
                    if (_vao != vaos[k])
                    {
                        RestoreElements();
                        _vao = vaos[k];
                        Gl.glBindVertexArray(_vao);
                        _originalElements = gpu.Elements[node.Mesh][k];
                    }
                    var elements = lod?.Buffer ?? 0;
                    if (_lodBuffer != elements)
                    {
                        _lodBuffer = elements;
                        Gl.glBindBuffer(ELEMENT_ARRAY_BUFFER, _lodBuffer != 0 ? _lodBuffer : _originalElements);
                    }
                    if (instanced)
                    {
                        // Per copy: its matrix's 3 rows, its color, its field place and (motion blur only) its
                        // matrix the frame before: (location, float in the copy) rows 7-9, color 10, field 15, before 11-14.
                        Gl.glUniform1i(u.Instanced, 1);
                        Gl.glBindBuffer(ARRAY_BUFFER, item.Batch != null ? r.InstanceBuffer(item.Batch.Stream) : r._instanceBuffer);
                        void Attribute(uint at, int offset)
                        {
                            Gl.glEnableVertexAttribArray(at);
                            Gl.glVertexAttribPointer(at, 4, FLOAT, 0, InstanceFloats * 4, (lead.Start * InstanceFloats + offset) * 4);
                            Gl.glVertexAttribDivisor(at, 1);
                        }
                        Attribute(7, 0);
                        Attribute(8, 4);
                        Attribute(9, 8);
                        Attribute(10, 12);
                        Attribute(15, 16);
                        if (item.Batch != null)
                            Attribute(11, 20);
                        else if (_velocity)
                            for (var c = 0u; c < 4; c++)
                                Attribute(11 + c, 20 + (int)c * 4);
                        Gl.glDrawElementsInstanced(TRIANGLES, indexCount, UNSIGNED_INT, indexAt, lead.Count);
                        for (var at = 7u; at < 16; at++)
                            Gl.glDisableVertexAttribArray(at);
                        Gl.glBindBuffer(ARRAY_BUFFER, 0);
                        Gl.glUniform1i(u.Instanced, 0);
                    }
                    else
                        Gl.glDrawElements(TRIANGLES, indexCount, UNSIGNED_INT, indexAt);
                }
            }
        }
    }
#endif
}

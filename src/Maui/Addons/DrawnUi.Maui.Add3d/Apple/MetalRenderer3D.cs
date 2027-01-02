#nullable disable
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DrawnUi.Draw;
using DrawnUi.Views;
using Foundation;
using Metal;
using SkiaSharp;

namespace DrawnUi.Add3d;

/// <summary>
/// The 3D renderer on a canvas drawing with Metal (iOS, Mac Catalyst and native macOS, with MAUI or without): the same drawing as the GL
/// renderer from the same shader texts (<see cref="Programs3D"/>), every program (the plain one, each set of SkSL slots,
/// the shadow floor) translated to MSL while the app runs (<see cref="Glsl3D"/>, the translator of DrawnUI for Rust),
/// as the Vulkan renderer does with SPIR-V. Programs are built on a thread of their own; translated programs and their
/// compiled pipelines (a Metal binary archive) are kept in the app's cache folder, so a later launch starts warm.
/// The translated vertex shader turns y over: the image comes out bottom-up as on GL, the shadow maps keep GL's rows,
/// and GL's counter-clockwise front faces are clockwise here. Each draw encodes one command buffer, committed on the
/// canvas's queue while it draws (before Skia's work of that frame): the shadow maps first (each a depth-only pass),
/// then the control's frame.
/// </summary>
internal sealed unsafe class MetalRenderer3D
{
    const int MaxJoints = Programs3D.MaxJoints;
    /// <summary>
    /// Where a uniform block may start in the frame's buffer: 16 (the blocks' own float4 alignment) on Apple GPUs, whose
    /// constant buffer offsets need 4 (Metal Feature Set Tables), else 256.
    /// </summary>
    int _align = 256;
#if IOS
    static readonly bool IsSimulator = ObjCRuntime.Runtime.Arch == ObjCRuntime.Arch.SIMULATOR;
#else
    static readonly bool IsSimulator = false;
#endif
    /// <summary>The vertex streams: positions, normals, texture coordinates, joints, weights, outline normals, tangents.</summary>
    const int Streams = 7;
    static readonly int[] Sizes = { 3, 3, 2, 4, 4, 3, 4 };
    /// <summary>Bytes per object in an instanced draw (Vulkan's): its matrix's 3 rows, its color, its field space's place,
    /// its matrix the frame before; read by instance from buffer <see cref="Streams"/>.</summary>
    const uint InstanceStride = 144;
    /// <summary>The buffers of <see cref="Slots.OwnStreams"/>, four floats each: vertex colors, the texture coordinates of the normal and metal maps, of the glow and occlusion maps (locations 7 to 9; 8 to 11 hold the uniforms).</summary>
    static readonly int[] OwnBuffers = { Streams, 12, 13 };
    static readonly (int Location, uint Offset)[] InstanceInputs = { (7, 0), (8, 16), (9, 32), (10, 48), (15, 64), (11, 80), (12, 96), (13, 112), (14, 128) };
    static readonly bool NoInstancing = Environment.GetEnvironmentVariable("DRAWNUI_3D_DEBUG")?.Contains("noinst") == true;
    /// <summary>
    /// The frame's opaque surfaces write their depth first, then each pixel is lit once (as Vulkan): a crowd's overdraw
    /// otherwise runs the lit shader, shadow lookups included, for every surface behind the nearest one.
    /// DRAWNUI_3D_DEBUG=noprepass turns it off (measurement).
    /// </summary>
    static readonly bool Prepass = Environment.GetEnvironmentVariable("DRAWNUI_3D_DEBUG")?.Contains("noprepass") != true;
    /// <summary>
    /// Shadow maps read with 4 compared taps (each a hardware 2 x 2 filter) over the 16-tap footprint (as Vulkan).
    /// DRAWNUI_3D_DEBUG=taps16 reads all 16 (measurement).
    /// </summary>
    static readonly bool Taps4 = Environment.GetEnvironmentVariable("DRAWNUI_3D_DEBUG")?.Contains("taps16") != true;
    /// <summary>SkSL inputs the draw sets itself: an app uniform of the same name is not written over them.</summary>
    static readonly string[] Standard = { "iTime", "iResolution", "iImageResolution", "iOffset", "iMouse", "iPosition", "iNormal", "iViewDirection", "iMaterialIndex", "iMaterialImageResolution" };

    /// <summary>A control's frame on Metal, in <see cref="RenderTarget.Native"/>.</summary>
    sealed class MtlTarget
    {
        public IntPtr Device;
        public IMTLTexture Color, Depth;
        /// <summary>Smooth edges on: the multisampled color drawn into, resolved into Color; null when off.</summary>
        public IMTLTexture MsaaColor;
        public int Samples = 1;
        public MTLRenderPassDescriptor Pass;
        /// <summary>
        /// The frame has thin glass: its samples and depth outlive a pass. <see cref="Before"/> draws what is behind the
        /// blended surfaces and keeps it, <see cref="Behind"/> is its copy with mipmaps, <see cref="After"/> goes on from it.
        /// </summary>
        public bool Glass;
        public MTLRenderPassDescriptor Before, After;
        public IMTLTexture Behind;
        /// <summary>With shadows: per casting light a depth map and the pass drawing into it.</summary>
        public readonly List<(IMTLTexture Map, MTLRenderPassDescriptor Pass)> ShadowMaps = new();
        public int ShadowSize;
        /// <summary>A pick's float pixel, its depth, its pass and the buffer its two pixels are copied to; made the first time the control is picked on.</summary>
        public IMTLTexture PickColor, PickDepth;
        public MTLRenderPassDescriptor PickPass;
        public IMTLBuffer PickBuffer;
        /// <summary>A pick whose pixels the GPU is still writing: nothing waits for it.</summary>
        public Picking Pending;
        /// <summary>
        /// Bloom, motion blur or ambient occlusion: the scene is drawn in half floats by <see cref="Pass"/> (resolved into
        /// <see cref="Scene"/>, and <see cref="Second"/>: the velocity, the depth or both), the passes after it read it and
        /// the last one draws into Color through <see cref="Output"/>.
        /// </summary>
        public bool Hdr, Motion, Ao, Shafts;
        public IMTLTexture Scene, MsaaScene, Second, MsaaSecond;
        /// <summary>The scene's pipelines' target: 0 the control's image, 1 half floats, 2 with a second target of two half floats, 3 of four.</summary>
        public int Kind;
        /// <summary>Ambient occlusion (half size): the light reaching each pixel, then blurred (rows into AoBlurred, columns back).</summary>
        public MtlLevel AoRaw, AoBlurred;
        /// <summary>Light shafts (a quarter of the size): the sun's light along each ray, then smoothed along it.</summary>
        public MtlLevel ShaftsRaw, ShaftsSmooth;
        public MTLRenderPassDescriptor Output;
        public MtlLevel[] Down, Up;
        public MtlLevel[] Extra = [];
        public int[] Scales = [];
        public MtlLevel Gather;
        public PostChain3D Route;
        public Program[] Stages;
        /// <summary>Motion blur: the blurred scene (half size), the largest move per block, per tile and per tile's neighbourhood.</summary>
        public MtlLevel Blurred, Blocks, Tiles, Near;

        public void Dispose()
        {
            Pass?.Dispose();
            Before?.Dispose();
            After?.Dispose();
            Behind?.Dispose();
            Color?.Dispose();
            Depth?.Dispose();
            MsaaColor?.Dispose();
            Scene?.Dispose();
            MsaaScene?.Dispose();
            Second?.Dispose();
            MsaaSecond?.Dispose();
            Output?.Dispose();
            foreach (var l in (Down ?? []).Concat(Up ?? []).Concat(Extra).Append(Gather).Append(Blurred).Append(Blocks).Append(Tiles).Append(Near).Append(AoRaw).Append(AoBlurred).Append(ShaftsRaw).Append(ShaftsSmooth))
            {
                l.Pass?.Dispose();
                l.Texture?.Dispose();
            }
            DisposeShadowMaps();
            PickPass?.Dispose();
            PickColor?.Dispose();
            PickDepth?.Dispose();
            PickBuffer?.Dispose();
        }

        public void DisposeShadowMaps()
        {
            foreach (var (map, pass) in ShadowMaps)
            {
                pass.Dispose();
                map.Dispose();
            }
            ShadowMaps.Clear();
        }
    }

    /// <summary>A level of the passes after the scene: a half-float texture and the pass drawing into it.</summary>
    struct MtlLevel
    {
        public IMTLTexture Texture;
        public MTLRenderPassDescriptor Pass;
        public int W, H;
    }

    /// <summary>One pass after the scene: a triangle over the whole of a level (or of the control's image).</summary>
    struct PostDraw
    {
        public Program Program;
        /// <summary>Into a half-float level; false = into the control's image.</summary>
        public bool Level;
        public MTLRenderPassDescriptor Pass;
        public int W, H;
        public uint VsOffset, FsOffset;
        public int TexStart, TexCount;
    }

    /// <summary>A pick on its way back: what it asked, the surfaces its first pass numbered, and whether its command buffer finished.</summary>
    sealed class Picking
    {
        public PickRequest Request;
        public List<(int Item, int Node, int Primitive)> Surfaces;
        public volatile bool Done;
        public volatile bool Failed;
    }

    /// <summary>One model on the GPU: its vertex data in one buffer, per mesh, per primitive the offsets of each stream.</summary>
    sealed class GpuModel : Uploaded3D
    {
        public IMTLBuffer Buffer;
        /// <summary>How many of the buffer's bytes are written.</summary>
        public nuint At;
        public nuint[][][] Offsets; // [mesh][primitive][0..6 vertex streams]
        public IndexRange[][] Indices;
        public IMTLTexture[] Textures;
        /// <summary>The changes of each primitive with animated shapes (<see cref="Primitive3D.Deltas"/>); null = the model has none.</summary>
        public Dictionary<Primitive3D, IMTLTexture> Morph;
        /// <summary>Per mesh, per primitive its levels of detail on the device (<see cref="Lod3D"/>), uploaded once made.</summary>
        public LodBuffer[][] Lods;
    }

    /// <summary>A primitive's levels of detail in one buffer: per level the offsets of its streams (as <see cref="GpuModel.Offsets"/>) and its indices.</summary>
    sealed class LodBuffer
    {
        public IMTLBuffer Buffer;
        public nuint[][] Offsets;
        public IndexRange[] Indices;
    }

    /// <summary>A buffer of one frame's uniforms; busy until the GPU finished the frame.</summary>
    sealed class FrameBuffer
    {
        public IMTLBuffer Buffer;
        public volatile bool Busy;
        // Reuse only after the completion handler releases this frame. The same
        // stream can have newer rows while another command buffer reads the old ones.
        public readonly ConditionalWeakTable<InstanceStream3D, InstanceUpload> Instances = new();
    }

    sealed class InstanceUpload
    {
        public IMTLBuffer Buffer;
        public int Version;
    }

    /// <summary>Where a uniform is in each stage's block (a uniform both stages read is written in both).</summary>
    struct At
    {
        public bool InVs, InFs, InDraw;
        public Glsl3D.Member Vs, Fs, Draw;
    }

    /// <summary>A program on the device: its two functions, its blocks and textures and its pipelines.</summary>
    sealed class Program
    {
        /// <summary>A pipeline of this program failed and the log has it: one line per program, not one per pass and sample count.</summary>
        public bool PipelineSaid;
        /// <summary>It reads vertex colors and the maps' own texture coordinates in place of the instance rows (<see cref="Slots.OwnStreams"/>).</summary>
        public bool OwnStreams;
        public Task Built;
        /// <summary>The pipelines asked for, by <see cref="PipelineKey"/>, each made on a thread of its own (<see cref="Soon(Program, int, int, bool, int)"/>).</summary>
        public readonly Dictionary<int, Task> Asked = new();
        /// <summary>Pipelines its archive does not have yet (<see cref="Later"/>).</summary>
        public readonly List<MTLRenderPipelineDescriptor> Added = new();
        /// <summary>Its pipelines kept between launches, a file of its own (<see cref="OpenArchive"/>); null = none.</summary>
        public IMTLBinaryArchive Archive;
        public NSUrl ArchiveUrl;
        /// <summary>The archive holds pipelines its file does not: an empty one (instanced programs on iOS) is never written.</summary>
        public bool Unsaved;
        /// <summary>Why it did not build; null = it did (or is not finished).</summary>
        public string Error;
        public Glsl3D.Program T;
        public IMTLFunction Vs, Fs;
        /// <summary>An alpha slot: drawn with the blended surfaces.</summary>
        public bool Blend;
        public readonly Dictionary<int, IMTLRenderPipelineState> Pipelines = new();
        public At Model, ViewProj, Pick, PickId, OutlinePass, Outline, Color, Rough, Cut, Maps, NormalScale, Metal, Coat, Aniso, Transmission, TransmitVp, MorphCount, MorphWeights, Emissive, Occlusion, Textured,
            Mouse, Field, MaterialIndex, MaterialImageResolution, Before, Velocity, Instanced;
        /// <summary>A slot reads iMaterialImage (made from the surface's color: the color is shared by an instanced draw).</summary>
        public bool ReadsMaterialImage;
        /// <summary>What it reads for one pass (GL's glUseProgram): its blocks' bytes, made once per pass.</summary>
        public byte[] TemplateVs, TemplateFs, TemplateDraw;
        public int TemplateRun = -1;
        /// <summary>Where the pass's stage blocks went, once a surface used them (<see cref="TemplateRun"/>'s).</summary>
        public uint TemplateVsAt, TemplateFsAt;
        public int TemplatePushed = -1;
        /// <summary>Its surfaces write a stage block (a translator older than the draw block, a name the stages declare
        /// differently): each surface then copies the stage blocks.</summary>
        public bool SurfaceInStages;

        public At Find(string name)
        {
            var at = new At();
            if (T.Blocks[Glsl3D.VsBlock].TryGet(name, out var m))
            {
                at.InVs = true;
                at.Vs = m;
            }
            if (T.Blocks[Glsl3D.FsBlock].TryGet(name, out m))
            {
                at.InFs = true;
                at.Fs = m;
            }
            if (T.Blocks[Glsl3D.Draw].TryGet(name, out m))
            {
                at.InDraw = true;
                at.Draw = m;
            }
            return at;
        }
    }

    /// <summary>One surface drawn: its program, its pipeline, its uniform offsets, its textures and what it draws.</summary>
    readonly List<DrawCall> _depthDraws = new();

    struct DrawCall
    {
        public Program Program;
        /// <summary>The shadow map it draws into; -1 = the frame.</summary>
        public int Map;
        /// <summary>0 the frame, 1 a shadow map, 2 the shadow floor, 3 a pick's pixel, 7 a frame surface's depth alone (the pre-pass).</summary>
        public int Kind;
        /// <summary>A cut surface (its fragments can be discarded): no depth pre-pass.</summary>
        public bool Cut;
        /// <summary>The pick pass it draws in (1, 2); 0 = none.</summary>
        public int Pick;
        public bool Blend;
        public MTLCullMode Cull;
        /// <summary>In a mirror floor's view: its triangles are turned.</summary>
        public bool Mirrored;
        public uint VsOffset, FsOffset, JointsOffset, DrawOffset;
        public int TexStart, TexCount;
        public GpuModel Model;
        public int Mesh, Primitive;
        /// <summary>Its level of detail: 0 = in full, k = the primitive's level k - 1.</summary>
        public int Level;
        /// <summary>The floor's corners: their offset in the frame's buffer.</summary>
        public uint Corners;
        /// <summary>How many corners it draws (0 = the floor's 4).</summary>
        public uint Count;
        /// <summary>Its objects' rows (<see cref="InstanceStride"/> each): their offset in the frame's buffer and count.</summary>
        public uint Instances, Copies;
        public bool SeparateDraws;
        public InstanceStream3D Stream;
    }

    /// <summary>What surfaces drawn in one instanced call share (Vulkan's; the view follows from the group's list).</summary>
    readonly record struct InstanceKey(Program Program, GpuModel Model, int Mesh, int Primitive, int Level, float Cut, float Rough, Vector4 Finish, object Image, Vector4 Color, Vector4 Mouse, Matrix4x4 Turn)
    {
        // Looked up per object per pass (2000 barrels: thousands a frame): hashed by what tells groups apart, not all 44 numbers.
        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(Program), RuntimeHelpers.GetHashCode(Model), Mesh, Primitive, Level);
    }

    /// <summary>The instanced draws of the view being listed: per key its draw and its objects' rows.</summary>
    readonly Dictionary<InstanceKey, (int Draw, List<float> Rows)> _groups = new();
    InstanceKey _lastKey;
    /// <summary>The field turn of <see cref="_lastKey"/>, kept whole: compared in place for the next surface.</summary>
    Matrix4x4 _lastField;
    /// <summary>The frame's camera and size: what every pass's levels of detail are measured with.</summary>
    Matrix4x4 _frameVp;
    int _frameW, _frameH;

    readonly record struct IndexRange(int Count, MTLIndexType Type, nuint Offset, nuint OpaqueOffset);

    // Two 16-bit lists fit in the original 32-bit budget plus at most two bytes of
    // alignment. Metal requires a four-byte boundary for the second list.
    static IndexRange UploadIndices(byte* dst, ref nuint at, int vertices, uint[] indices)
    {
        var start = at;
        var count = indices.Length;
        if (!MetalIndices.CanPack(vertices, indices))
        {
            indices.AsSpan().CopyTo(new Span<uint>(dst + start, count));
            at = (start + (nuint)count * 4 + 15) & ~(nuint)15;
            return new IndexRange(count, MTLIndexType.UInt32, start, start);
        }
        var original = new Span<ushort>(dst + start, count);
        for (int i = 0; i < count; i++)
            original[i] = (ushort)indices[i];
        var bytes = (nuint)count * 2;
        var second = (start + bytes + 3) & ~(nuint)3;
        var ordered = MetalIndices.Reorder(original, new Span<ushort>(dst + second, count), vertices);
        var opaque = ordered ? second : start;
        at = (opaque + bytes + 15) & ~(nuint)15;
        return new IndexRange(count, MTLIndexType.UInt16, start, opaque);
    }

    /// <summary>A primitive's levels of detail on the device, uploaded the first time they are asked for once made; null before, and while a picture has no time left for them.</summary>
    LodBuffer LodOf(GpuModel model, int mesh, int prim, Primitive3D p)
    {
        if (model.Lods[mesh][prim] is { } done)
            return done;
        if (p.Levels is not { Length: > 0 } levels || !_levelUploads.Level())
            return null;
        nuint total = 0;
        foreach (var l in levels)
            total += BytesOf(l.Surface);
        var buffer = _mtl.CreateBuffer(total, MTLResourceOptions.StorageModeShared);
        var mapped = (byte*)buffer.Contents;
        var lod = new LodBuffer { Buffer = buffer, Offsets = new nuint[levels.Length][], Indices = new IndexRange[levels.Length] };
        nuint at = 0;
        for (var l = 0; l < levels.Length; l++)
        {
            var surface = levels[l].Surface;
            lod.Offsets[l] = Write(surface, mapped, ref at);
            lod.Indices[l] = UploadIndices(mapped, ref at, surface.Positions.Length, surface.Indices);
        }

        _levelUploads.Done();
        return model.Lods[mesh][prim] = lod;
    }

    Frustum3D _frustum;
    Matrix4x4 _frustumOf;
    bool _frustumMade;
    List<float> _lastRows;
    int _individualDraw = -1;
    readonly Stack<List<float>> _rowLists = new();
    /// <summary>The row a draw of one object reads (never used: u_instanced is off there).</summary>
    uint _oneRow;

    IntPtr _device;
    IMTLDevice _mtl;
    IMTLDepthStencilState _depthWrite, _depthRead, _depthWriteEqual, _depthReadEqual, _depthNone;
    IMTLSamplerState _sampler, _childSampler, _shadowSampler;
    MTLVertexDescriptor _layout, _ownLayout, _groundLayout;
    IMTLTexture _white, _blankDepth;
    /// <summary>The pipelines compiled on this device, kept between launches; null where the device has none (simulator).</summary>
    ConditionalWeakTable<Scene3D, GpuModel> _models = new();

    IMTLBuffer InstanceBuffer(FrameBuffer frame, InstanceStream3D stream)
    {
        var size = checked(stream.Rows.Length * sizeof(float));
        if (!frame.Instances.TryGetValue(stream, out var upload))
        {
            upload = new InstanceUpload
            {
                Buffer = _mtl.CreateBuffer((nuint)size, MTLResourceOptions.StorageModeShared)
                    ?? throw new InvalidOperationException("Metal instance buffer allocation failed.")
            };
            frame.Instances.Add(stream, upload);
        }
        else if (upload.Version == stream.UploadedVersion)
            return upload.Buffer;

        fixed (float* src = stream.Rows)
            Buffer.MemoryCopy(src, (void*)upload.Buffer.Contents, size, size);
        upload.Version = stream.UploadedVersion;
        return upload.Buffer;
    }

    // ponytail: like models, the texture of an image that is gone is freed only with the device.
    /// <summary>Images put on materials from code (Texture3D), by their pixels: uploaded once per device.</summary>
    sealed class GpuImage
    {
        public IMTLTexture Texture;
        /// <summary>The rows on the GPU so far; all of them = it can be drawn.</summary>
        public int Row;
    }

    ConditionalWeakTable<Image3D, GpuImage> _images = new();
    /// <summary>1 x 1 textures of a color (sRGB), for iMaterialImage on surfaces without a texture.</summary>
    readonly Dictionary<uint, IMTLTexture> _colorTextures = new();
    /// <summary>Programs by their slots; <see cref="Slots.Empty"/> = the plain one.</summary>
    readonly Dictionary<Slots, Program> _programs = new();
    readonly Dictionary<Slots, Program> _mirrorPrograms = new();
    /// <summary>The shadow floor's programs by taps per side (<see cref="Slots.ShadowGrid"/>); [0] = the default filter.</summary>
    readonly Program[] _grounds = new Program[5];
    /// <summary>Blob shadows' program (Blobs3D): drawn as the floor.</summary>
    Program _blob;
    readonly List<FrameBuffer> _frames = new();
    // A frame's draws, uniforms and textures before they go to its buffer (kept: no allocation per frame).
    readonly List<DrawCall> _draws = new();
    byte[] _staging = new byte[64 * 1024];
    int _used;
    (IMTLTexture Texture, IMTLSamplerState Sampler)[] _textures = new (IMTLTexture, IMTLSamplerState)[256];
    int _textureCount;
    int _run;
    bool _failed;
    /// <summary>The camera's eye of the frame being drawn (<see cref="Renderer3D.Eye"/>).</summary>
    Vector4 _eye;
    IMTLSamplerState _envSampler, _behindSampler;
    /// <summary>The frame's blended surfaces start at this draw; a surface of them is thin glass: the frame before them is copied for it.</summary>
    int _blendedFrom;
    bool _glassDrawn;
    /// <summary>Bloom's and motion blur's programs (down, up, last, tiles, near, gather), and the environment behind the scene.</summary>
    readonly Program[] _post = new Program[6];
    /// <summary>Ambient occlusion's programs (shade, blur), built the first time a control asks for it.</summary>
    Program[] _ao;
    Program _shafts;
    /// <summary>DRAWNUI_3D_DEBUG=shaftsshow: the light shafts alone, gray (as DrawnUI for Rust's flag).</summary>
    static readonly bool ShaftsShow = Environment.GetEnvironmentVariable("DRAWNUI_3D_DEBUG")?.Contains("shaftsshow") == true;
    /// <summary>DRAWNUI_3D_DEBUG=aoshow: the ambient occlusion alone, gray (as DrawnUI for Rust's flag).</summary>
    static readonly bool AoShow = Environment.GetEnvironmentVariable("DRAWNUI_3D_DEBUG")?.Contains("aoshow") == true;
    Program _envBack;
    /// <summary>The passes after the scene did not build on this device: bloom and motion blur stay off.</summary>
    bool _noPost;
    readonly List<PostDraw> _postDraws = new();
    /// <summary>The panoramas on the device by their id: their levels with mipmaps and their rough bands.</summary>
    readonly Dictionary<long, (IMTLTexture Levels, IMTLTexture Rough)> _envs = new();
    /// <summary>The frame's panorama (null: none).</summary>
    (IMTLTexture Levels, IMTLTexture Rough) _env;
    /// <summary>An unskinned draw's joints, never read: one matrix (the frame's buffer has room past it).</summary>
    static readonly float[] Identity = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };

    /// <summary>One renderer per Metal device (every DrawnUI Metal view shares one).</summary>
    static readonly Dictionary<IntPtr, MetalRenderer3D> Renderers = new();

    /// <summary>The renderer each Skia context draws through, for the calls that only know the context (programs asked ahead).</summary>
    static readonly ConditionalWeakTable<GRContext, MetalRenderer3D> ByContext = new();

    /// <summary>Draws and program requests never run at the same time on one device.</summary>
    readonly object _gate = new();


    /// <summary>Frees a control's textures. Metal keeps them alive while a command buffer still uses them.</summary>
    public static void Release(RenderTarget target)
    {
        target.Image?.Dispose();
        target.Image = null;
        (target.Native as MtlTarget)?.Dispose();
        target.Native = null;
    }

    /// <summary>Draws the objects into the control's texture on the canvas's Metal device; null when it cannot.</summary>
    public static SKImage Draw(DrawnView canvas, GRContext gr, RenderTarget target, RenderItem[] items, int count, in RenderStyle style, in Matrix4x4 viewProj, int w, int h)
    {
        if (!PlatformCanvas.TryMetal(canvas, out var device, out var queue))
        {
            target.NoView = true;
            return null;
        }

        MetalRenderer3D renderer;
        lock (Renderers)
            if (!Renderers.TryGetValue(device.Handle, out renderer))
                Renderers[device.Handle] = renderer = new MetalRenderer3D();
        ByContext.AddOrUpdate(gr, renderer);
        lock (renderer._gate)
            return renderer.DrawOn(device, queue, gr, target, items, count, style, viewProj, w, h);
    }

    /// <summary>The renderer of the canvas's device, made and set up before its first 3D control draws; null while the canvas has no device.</summary>
    static MetalRenderer3D Of(DrawnView canvas, GRContext gr)
    {
        if (!PlatformCanvas.TryMetal(canvas, out var device, out var queue))
            return null;
        MetalRenderer3D renderer;
        lock (Renderers)
            if (!Renderers.TryGetValue(device.Handle, out renderer))
                Renderers[device.Handle] = renderer = new MetalRenderer3D();
        ByContext.AddOrUpdate(gr, renderer);
        lock (renderer._gate)
            if (device.Handle != renderer._device && !renderer._failed)
                try
                {
                    renderer.Init(device, queue);
                }
                catch (Exception e)
                {
                    renderer._failed = true;
                    Super.Log($"[SkiaModel3D] Metal: {e.Message}");
                }

        return renderer;
    }

    /// <summary>
    /// The program of these slots is built, or why it is not (<paramref name="error"/>); false = not done yet. Starts it
    /// on a thread of its own the first time, never waits.
    /// </summary>
    public static bool SlotsSoon(DrawnView canvas, GRContext gr, Slots slots, out string error)
    {
        error = null;
        if (Of(canvas, gr) is not { } r)
            return false;
        lock (r._gate)
        {
            if (r._failed)
                return true;
            var p = r.Start(slots);
            if (!p.Built.IsCompleted)
                return false;
            error = p.Error;
            return error != null || r.AllSoon(p);
        }
    }

    /// <summary>
    /// Bloom can be drawn without building anything (<see cref="ShaderSet.Bloom"/>): its passes, and the half-float
    /// pipelines of the programs there are so far at the app's antialias level. False = not done yet; never waits.
    /// </summary>
    public static bool BloomSoon(DrawnView canvas, GRContext gr)
    {
        if (Of(canvas, gr) is not { } r)
            return false;
        lock (r._gate)
        {
            if (r._failed || r._noPost)
                return true;
            var all = r.PostSoon(true, false);
            var asked = Add3dSettings.Samples(null);
            (r._askSamples, r._askTarget) = (r.SampleCount(Math.Min(asked, Add3dSettings.HdrSamples), Add3dSettings.HdrSamples < asked), 1);
            foreach (var p in r._programs.Values)
                all &= r.Soon(p, Ready3D.Draws.Opaque | Ready3D.Draws.Blended);
            return all;
        }
    }

    /// <summary>Why the program of these slots did not build; null when it did or is not finished.</summary>
    public static string SlotsError(GRContext gr, Slots slots)
    {
        if (gr == null || !ByContext.TryGetValue(gr, out var r))
            return null;
        lock (r._gate)
            return r._refused.Of(slots);
    }

    SKImage DrawOn(IMTLDevice device, IMTLCommandQueue queue, GRContext gr, RenderTarget target, RenderItem[] items, int count, in RenderStyle style, in Matrix4x4 viewProj, int w, int h)
    {
        if (_failed)
            return null;
        (_frameVp, _frameW, _frameH) = (viewProj, w, h);
        _levelUploads.Frame();
        try
        {
            if (device.Handle != _device)
                Init(device, queue);
            var ready = target.Ready;
            if (target.Context != gr || target.Image == null)
                ready.Forget();
            ready.Begin();
            // Bloom and motion blur: the scene in half floats (light brighter than white kept), the passes after it
            // make the control's image; with motion blur a velocity image is drawn with the scene.
            var s = style;
            // Ambient occlusion: the depth as a second target, shaded and blurred at half size.
            var readDepth = s.PostChain != null || s.DepthOfField.HasValue;
            var hdr = (s.WantsPost || readDepth) && !_noPost;
            // The passes after the scene are not built yet: this frame is not drawn, and the surfaces are asked for as
            // if they will be.
            var late = hdr && !PostSoon(s);
            if (hdr && !late && PostPrograms(s.Bloom != null, s.MotionBlur != null) == null)
            {
                // ponytail: a pass that did not build turns bloom off on this device; its error is in the log.
                _noPost = true;
                hdr = false;
                Super.Log("[SkiaModel3D] the passes after the scene did not build; bloom and motion blur are off");
            }
            // The HDR cap lowered the samples: a GPU without that count takes fewer, never more.
            var down = hdr && Add3dSettings.HdrSamples < s.Samples;
            if (hdr)
                s.Samples = Math.Min(s.Samples, Add3dSettings.HdrSamples);
            s.Hdr = hdr;
            s.Velocity = hdr && s.MotionBlur != null;
            var ao = hdr && s.AmbientOcclusion != null && (late || AoPrograms() != null);
            var shafts = hdr && s.LightShafts != null && (late || ShaftsProgram() != null);
            s.SecondOut = RenderStyle.Second(s.Velocity, ao || shafts || (hdr && readDepth));
            var glass = Finish3D.HasGlass(items, count);
            (_askSamples, _askTarget) = (SamplesOf(s.Samples, glass, down), TargetOf(hdr, s.Velocity, ao || shafts || readDepth));
            var slots = Key(s, out var casting, out var grid);
            if (late | !PassesSoon(s, casting, grid))
                ready.FrameLate();
            _broken = false;
            ready.Surfaces(items, count, s, slots, casting > 0, _soon ??= Soon);
            _uploadQueue = queue;
            ready.Uploads(items, count, s, _modelSoon ??= ModelSoon, _imageSoon ??= ImageSoon);
            if (_broken)
            {
                _failed = true;
                return null;
            }

            ready.KeepLooks(items, s, slots, casting > 0, _soon, _modelSoon, _imageSoon);
            if (!ready.End(items, count))
            {
                if (s.Pick != null)
                    Renderer3D.Picks.Taken = false;
                return ready.HasPicture ? target.Image : null;
            }

            var t = EnsureTarget(gr, target, w, h, s.Samples, hdr, s.Velocity, ao, shafts, glass, down,
                hdr ? s.PostChain : null, hdr && s.DepthOfField.HasValue);
            Render(queue, t, target, items, count, s, slots, casting, grid, viewProj, w, h);
            ready.HasPicture = true;
            if (!ready.Waiting)
                Later();
            return target.Image;
        }
        catch (Exception e)
        {
            // ponytail: one failure turns the 3D off for the process; a shader the device refuses is the likely cause.
            _failed = true;
            Super.Log($"[SkiaModel3D] Metal: {e.Message}");
            return null;
        }
    }

    #region Device objects

    /// <summary>A new device (the first one): the pipelines, samplers and models are made on it.</summary>
    void Init(IMTLDevice device, IMTLCommandQueue queue)
    {
        _device = device.Handle;
        _mtl = device;
        // Simulator reports Apple1 but requires 256-byte constant buffer offsets.
        _align = !IsSimulator && device.SupportsFamily(MTLGpuFamily.Apple1) ? 16 : 256;
        _models = new ConditionalWeakTable<Scene3D, GpuModel>();
        _images = new ConditionalWeakTable<Image3D, GpuImage>();
        _colorTextures.Clear();
        _programs.Clear();
        _refused.Clear();
        _mirrorPrograms.Clear();
        Array.Clear(_grounds);
        _frames.Clear();
        _envs.Clear();
        Array.Clear(_post);
        _postStages.Clear();
        _gather = _focused = null;
        _ao = null;
        _shafts = null;
        _envBack = null;
        _noPost = false;

        // One buffer per stream, as the GL renderer: position, normal, uv, joints, weights, outline normal, tangent.
        _layout = new MTLVertexDescriptor();
        _ownLayout = new MTLVertexDescriptor();
        foreach (var layout in new[] { _layout, _ownLayout })
            for (var i = 0; i < Streams; i++)
            {
                layout.Attributes[i].Format = Sizes[i] == 2 ? MTLVertexFormat.Float2 : Sizes[i] == 3 ? MTLVertexFormat.Float3 : MTLVertexFormat.Float4;
                layout.Attributes[i].BufferIndex = (nuint)i;
                layout.Layouts[i].Stride = (nuint)(Sizes[i] * 4);
            }
        for (var i = 0; i < OwnBuffers.Length; i++)
        {
            _ownLayout.Attributes[Streams + i].Format = MTLVertexFormat.Float4;
            _ownLayout.Attributes[Streams + i].BufferIndex = (nuint)OwnBuffers[i];
            _ownLayout.Layouts[OwnBuffers[i]].Stride = 16;
        }
        // The objects' rows, one per instance, after the streams (the shaders' a_i_* inputs).
        foreach (var (location, offset) in InstanceInputs)
        {
            _layout.Attributes[location].Format = location == 15 ? MTLVertexFormat.Float3 : MTLVertexFormat.Float4;
            _layout.Attributes[location].Offset = offset;
            _layout.Attributes[location].BufferIndex = Streams;
        }
        _layout.Layouts[Streams].Stride = InstanceStride;
        _layout.Layouts[Streams].StepFunction = MTLVertexStepFunction.PerInstance;
        _layout.Layouts[Streams].StepRate = 1;
        // The shadow floor: its corners only.
        _groundLayout = new MTLVertexDescriptor();
        _groundLayout.Attributes[0].Format = MTLVertexFormat.Float3;
        _groundLayout.Layouts[0].Stride = 12;

        _sampleCounts = 1u | (device.SupportsTextureSampleCount(2) ? 2u : 0) | (device.SupportsTextureSampleCount(4) ? 4u : 0);
        _depthWrite = device.CreateDepthStencilState(new MTLDepthStencilDescriptor { DepthCompareFunction = MTLCompareFunction.Less, DepthWriteEnabled = true });
        _depthRead = device.CreateDepthStencilState(new MTLDepthStencilDescriptor { DepthCompareFunction = MTLCompareFunction.Less, DepthWriteEnabled = false });
        _depthWriteEqual = device.CreateDepthStencilState(new MTLDepthStencilDescriptor { DepthCompareFunction = MTLCompareFunction.LessEqual, DepthWriteEnabled = true });
        _depthReadEqual = device.CreateDepthStencilState(new MTLDepthStencilDescriptor { DepthCompareFunction = MTLCompareFunction.LessEqual, DepthWriteEnabled = false });
        _depthNone = device.CreateDepthStencilState(new MTLDepthStencilDescriptor { DepthCompareFunction = MTLCompareFunction.Always, DepthWriteEnabled = false });
        // Materials' textures: repeat, mipmaps. Text and fine lines on a surface at an angle (a tilted card) stay sharp,
        // as on GL and Vulkan.
        _sampler = device.CreateSamplerState(new MTLSamplerDescriptor
        {
            MinFilter = MTLSamplerMinMagFilter.Linear, MagFilter = MTLSamplerMinMagFilter.Linear, MipFilter = MTLSamplerMipFilter.Linear,
            SAddressMode = MTLSamplerAddressMode.Repeat, TAddressMode = MTLSamplerAddressMode.Repeat, MaxAnisotropy = 8,
        });
        // The slots' children, as 2D effects sample: linear, clamped, no mipmaps.
        _childSampler = device.CreateSamplerState(new MTLSamplerDescriptor
        {
            MinFilter = MTLSamplerMinMagFilter.Linear, MagFilter = MTLSamplerMinMagFilter.Linear, MipFilter = MTLSamplerMipFilter.NotMipmapped,
            SAddressMode = MTLSamplerAddressMode.ClampToEdge, TAddressMode = MTLSamplerAddressMode.ClampToEdge,
        });
        // The shadow maps, compared (a 2 x 2 comparison per read).
        _shadowSampler = device.CreateSamplerState(new MTLSamplerDescriptor
        {
            MinFilter = MTLSamplerMinMagFilter.Linear, MagFilter = MTLSamplerMinMagFilter.Linear, MipFilter = MTLSamplerMipFilter.NotMipmapped,
            SAddressMode = MTLSamplerAddressMode.ClampToEdge, TAddressMode = MTLSamplerAddressMode.ClampToEdge, CompareFunction = MTLCompareFunction.LessEqual,
        });

        // A panorama: around in x (the seam), clamped at the poles, its mipmaps blended.
        _envSampler = device.CreateSamplerState(new MTLSamplerDescriptor
        {
            MinFilter = MTLSamplerMinMagFilter.Linear, MagFilter = MTLSamplerMinMagFilter.Linear, MipFilter = MTLSamplerMipFilter.Linear,
            SAddressMode = MTLSamplerAddressMode.Repeat, TAddressMode = MTLSamplerAddressMode.ClampToEdge,
        });
        // What thin glass shows behind it: clamped, its mipmaps blended (rough glass reads the small ones).
        _behindSampler = device.CreateSamplerState(new MTLSamplerDescriptor
        {
            MinFilter = MTLSamplerMinMagFilter.Linear, MagFilter = MTLSamplerMinMagFilter.Linear, MipFilter = MTLSamplerMipFilter.Linear,
            SAddressMode = MTLSamplerAddressMode.ClampToEdge, TAddressMode = MTLSamplerAddressMode.ClampToEdge,
        });

        // Programs are built on their own threads when something first needs them (Soon), none ahead.
        _blob = null;
        _white = UploadTexture(new Image3D(1, 1, [255, 255, 255, 255]), null);
        // A 1 x 1 depth map at the far plane, read where no shadow map is: everything lit.
        _blankDepth = DepthMap(1);
        using var cb = queue.CommandBuffer();
        using var pass = DepthPass(_blankDepth);
        using var clear = cb.CreateRenderCommandEncoder(pass);
        clear.EndEncoding();
        cb.Commit();
    }

    /// <summary>
    /// The depth format of the shadow maps. Shadow edges are smooth only where the GPU filters the comparison:
    /// every GPU does it in 16 bits, in 32 bits the Macs and the iPhones from A17 Pro on.
    /// </summary>
    MTLPixelFormat ShadowFormat => _mtl.GetSupports32BitFloatFiltering() ? MTLPixelFormat.Depth32Float : MTLPixelFormat.Depth16Unorm;

    IMTLTexture DepthMap(int size)
    {
        var info = MTLTextureDescriptor.CreateTexture2DDescriptor(ShadowFormat, (nuint)size, (nuint)size, false);
        info.Usage = MTLTextureUsage.RenderTarget | MTLTextureUsage.ShaderRead;
        info.StorageMode = MTLStorageMode.Private;
        return _mtl.CreateTexture(info);
    }

    /// <summary>A pass drawing depth only into <paramref name="map"/>, cleared to the far plane.</summary>
    static MTLRenderPassDescriptor DepthPass(IMTLTexture map)
    {
        var pass = new MTLRenderPassDescriptor();
        var depth = pass.DepthAttachment;
        depth.Texture = map;
        depth.LoadAction = MTLLoadAction.Clear;
        depth.StoreAction = MTLStoreAction.Store;
        depth.ClearDepth = 1;
        return pass;
    }

    /// <summary>Where translated programs are kept: the app's cache folder; null = nothing kept.</summary>
    static readonly Lazy<string> CacheDir = new(() =>
    {
        try
        {
            var dir = Path.Combine(PlatformCanvas.CacheFolder, "drawnui-3d");
            Directory.CreateDirectory(dir);
            // The single archive of earlier versions (one file for all programs), replaced by one per program.
            File.Delete(Path.Combine(dir, "pipelines.metallib"));
            return dir;
        }
        catch
        {
            return null;
        }
    });

    /// <summary>
    /// The binary archive of a program's pipelines from earlier launches, or a new one; null when the device keeps none.
    /// One file per program: an archive writes only the pipelines added since it was opened, so one file for all
    /// programs kept only the last page's.
    /// </summary>
    IMTLBinaryArchive OpenArchive(Glsl3D.Program t, out NSUrl url)
    {
        url = null;
        // Simulator Metal can abort inside archive serialization when the GPU
        // architecture is missing. Keep the in-memory pipeline cache there.
        if (IsSimulator)
            return null;
        if (CacheDir.Value == null)
            return null;
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(t.VsMsl + "\0" + t.FsMsl)), 0, 12);
        url = NSUrl.FromFilename(Path.Combine(CacheDir.Value, $"pipelines-{hash}.metallib"));
        try
        {
            // An archive from another OS or GPU does not open, and one grown past 8 MB with the pipelines of shader
            // texts the app no longer has (nothing removes them) is dropped: started again.
            if (File.Exists(url.Path) && new FileInfo(url.Path).Length > 8 * 1024 * 1024)
                File.Delete(url.Path);
            if (File.Exists(url.Path))
            {
                var kept = _mtl.CreateBinaryArchive(new MTLBinaryArchiveDescriptor { Url = url }, out var error);
                if (kept != null)
                    return kept;
                File.Delete(url.Path);
            }
            return _mtl.CreateBinaryArchive(new MTLBinaryArchiveDescriptor(), out _);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Adds a program's new pipelines to its archive and writes it (OpenArchive drops it past 8 MB).</summary>
    static void SaveArchive(Program p)
    {
        if (p.Archive == null || p.ArchiveUrl == null)
            return;
        MTLRenderPipelineDescriptor[] added;
        lock (p.Added)
        {
            added = p.Added.ToArray();
            p.Added.Clear();
        }

        lock (p.Archive)
        {
            foreach (var info in added)
                p.Unsaved |= p.Archive.AddRenderPipelineFunctions(info, out _);
            if (!p.Unsaved)
                return;
            p.Unsaved = false;
            if (!p.Archive.Serialize(p.ArchiveUrl, out var error) && Add3dSettings.LogEnabled)
                Super.Log($"[SkiaModel3D] Metal pipeline cache not saved: {error?.LocalizedDescription}");
        }
    }

    /// <summary>Starts building the program of these slots on a thread of its own.</summary>
    Program Start(Slots slots, bool mirror = false)
    {
        var programs = mirror ? _mirrorPrograms : _programs;
        if (programs.TryGetValue(slots, out var program))
            return program;
        // The texts are put together on that thread too.
        program = Build(() =>
        {
            var (vs, fs, _) = Programs3D.MetalTexts(slots, mirror);
            return (vs, fs);
        }, slots[Slot.Alpha] != null, 0);
        programs[slots] = program;
        return program;
    }

    /// <summary>The program of these slots, built (waits for its thread the first time).</summary>
    Program Get(Slots slots, bool mirror = false) => Ready(Start(slots ?? Slots.Empty, mirror));

    /// <summary>Taps per side as a program key: the default filter's own count is 0, so it is never built twice.</summary>
    static int Grid(int grid) => Taps4 ? (grid == 2 ? 0 : grid) : (grid == 4 ? 0 : grid);

    /// <summary>The shadow floor with this filter (taps per side as <see cref="Grid"/> gives), started on its own thread the first time.</summary>
    Program GroundOf(int grid) => _grounds[grid] ??= Build(Programs3D.GroundVs, Programs3D.GroundFsOf(grid), false, 1);

    /// <summary>The program drawing a surface whose own one did not build.</summary>
    static Slots Fallback(Slots keyed) => Slots.Empty.Variant(keyed.Skinned, keyed.Shadows, keyed.ShadowGrid);

    /// <summary>The scene's samples and target (<see cref="Pipeline"/>) programs are asked for.</summary>
    int _askSamples, _askTarget;
    bool _mirrorScene;
    /// <summary>The app's shaders this device refused, for <see cref="SlotsError"/>.</summary>
    readonly Refused3D _refused = new();
    /// <summary>Not even the program without own shaders builds on this device: no 3D here.</summary>
    bool _broken;
    Func<Slots, Ready3D.Draws, bool> _soon;

    /// <summary>A surface of these slots can be drawn in this frame without building anything; what is missing starts on threads of its own.</summary>
    bool Soon(Slots keyed, Ready3D.Draws draws)
    {
        var p = Start(keyed, _mirrorScene);
        if (!Soon(p, draws))
            return false;
        if (p.Error == null)
            return true;
        _refused.Add(keyed, p.Error);
        var plain = Start(Fallback(keyed), _mirrorScene);
        // Without the app's alpha shader the surface is opaque.
        if (!Soon(plain, draws | Ready3D.Draws.Opaque))
            return false;
        _broken |= plain.Error != null;
        return true;
    }

    /// <summary>A surface's program is built, with the pipelines it is drawn with at the samples and the target of this frame.</summary>
    bool Soon(Program p, Ready3D.Draws draws)
    {
        if (!p.Built.IsCompleted)
            return false;
        if (p.Error != null)
            return true;
        var all = true;
        if ((draws & Ready3D.Draws.Opaque) != 0)
        {
            all &= Soon(p, 0, _askSamples, false, _askTarget);
            if (Prepass)
                all &= Soon(p, 7, _askSamples, false, _askTarget);
        }

        if ((draws & Ready3D.Draws.Blended) != 0)
            all &= Soon(p, 0, _askSamples, true, _askTarget);
        if ((draws & Ready3D.Draws.Shadow) != 0)
            all &= Soon(p, 1, 1, false, 0);
        if ((draws & Ready3D.Draws.Pick) != 0)
            all &= Soon(p, 3, 1, false, 0);
        return all;
    }

    /// <summary>The pipeline is made (<see cref="Pipeline"/>); the first time it starts on a thread of its own.</summary>
    bool Soon(Program p, int kind, int samples, bool blend, int target)
    {
        var key = PipelineKey(kind, samples, blend, target);
        if (!p.Asked.TryGetValue(key, out var made))
            p.Asked[key] = made = Task.Run(() =>
            {
                Pipeline(p, kind, samples, blend, target);
                _news = true;
            });

        return made.IsCompleted;
    }

    /// <summary>The shadow floor, the blob shadows or the environment behind can be drawn in this frame.</summary>
    bool FloorSoon(Program p)
    {
        if (!p.Built.IsCompleted)
            return false;
        if (p.Error != null)
            return true;
        var all = Soon(p, 2, _askSamples, true, _askTarget);
        // The environment under a mirror floor's reflection has a pipeline of its own.
        if (_mirrorScene && p == _envBack)
            all &= Soon(p, 6, _askSamples, true, _askTarget);
        return all;
    }

    /// <summary>A program prepared ahead of any frame has every pipeline a frame can ask for, single sampled and at the app's antialias level.</summary>
    bool AllSoon(Program p)
    {
        const Ready3D.Draws every = Ready3D.Draws.Opaque | Ready3D.Draws.Blended | Ready3D.Draws.Shadow | Ready3D.Draws.Pick;
        (_askSamples, _askTarget) = (1, 0);
        var all = Soon(p, every);
        _askSamples = SampleCount(Add3dSettings.Samples(null));
        return all & Soon(p, every);
    }

    /// <summary>A pipeline was made since <see cref="Later"/> ran.</summary>
    volatile bool _news;
    Task _later;

    /// <summary>
    /// Once a picture is complete, on one thread: the pipelines a first tap needs, and the archives the next launch
    /// starts with. Before that they would only hold up what the first picture waits for.
    /// </summary>
    void Later()
    {
        if (!_news || _later is { IsCompleted: false })
            return;
        _news = false;
        var surfaces = _programs.Values.Concat(_mirrorPrograms.Values).Where(p => p.Built.IsCompleted && p.Error == null).ToArray();
        var floors = _grounds.Append(_blob).Append(_envBack).Where(p => p is { Built.IsCompleted: true, Error: null }).ToArray();
        _later = Task.Run(() =>
        {
            foreach (var p in surfaces)
                Pipeline(p, 3, 1, false);
            foreach (var p in surfaces.Concat(floors))
                SaveArchive(p);
        });
    }

    /// <summary>The slots of a surface without its own, with the shadow maps it reads.</summary>
    Slots Key(in RenderStyle style, out int casting, out int grid)
    {
        casting = Math.Min(style.Shadows?.Casters.Length ?? 0, Shadows3D.MaxCasters);
        grid = Grid(style.Shadows?.Grid ?? 0);
        _mirrorScene = style.Mirror != null;
        return (style.Shaders?.Slots ?? Slots.Empty).Variant(false, casting, grid);
    }

    /// <summary>The programs around the surfaces are built: the shadow floor, blob shadows, the environment behind.</summary>
    bool PassesSoon(in RenderStyle style, int casting, int grid)
    {
        var all = true;
        if (casting > 0 && style.Shadows.Ground > 0)
            all &= FloorSoon(GroundOf(grid));
        if (style.Blobs is { Corners: > 0 })
            all &= FloorSoon(Blob());
        if (style.Env != null && style.Environment is { Background: true })
        {
            _envBack ??= Build(Programs3D.EnvBackgroundVs, Programs3D.EnvBackgroundFs, false, 1);
            all &= FloorSoon(_envBack);
        }

        return all;
    }

    Program Blob() => _blob ??= Build(Programs3D.BlobVs, Programs3D.BlobFs, false, 1);

    static Program Ready(Program p)
    {
        if (!p.Built.IsCompleted)
            p.Built.Wait();
        return p;
    }

    /// <summary>
    /// The program of these texts, translated and built on a thread of its own: <paramref name="prebuild"/> 0 a
    /// surface's, 1 the shadow floor's (their pipelines are made as frames ask for them), 2 a pass after the scene into
    /// a level, 3 the last one into the control's image (with their one pipeline).
    /// </summary>
    Program Build(string vs, string fs, bool blend, int prebuild) => Build(() => (vs, fs), blend, prebuild);

    Program Build(Func<(string Vs, string Fs)> texts, bool blend, int prebuild)
    {
        var program = new Program { Blend = blend };
        program.Built = Task.Run(() =>
        {
            try
            {
                var (vs, fs) = texts();
                program.OwnStreams = vs.Contains("#define DUI_MAP_UV", StringComparison.Ordinal);
                // the default filter here: 4 taps (2 per side), unless the program carries its own count
                if (Taps4 && !Programs3D.HasShadowGrid(fs))
                    fs = fs.Replace("#version 300 es", "#version 300 es\n" + Programs3D.ShadowGridDefines(2).TrimEnd('\n'));
                // The depth pre-pass and the lit pass compute the same position: invariant, or the two pipelines may
                // compile it differently and the lit pass misses its own depth (speckles).
                var t = Glsl3D.TranslateMsl(Programs3D.WithJoints(vs, MaxJoints).Replace("#version 300 es", "#version 300 es\ninvariant gl_Position;"), fs, CacheDir.Value);
                program.T = t;
                // Pipeline() excludes fullscreen passes from binary archives.
                if (prebuild < 2)
                    program.Archive = OpenArchive(t, out program.ArchiveUrl);
                program.Vs = Function(t.VsMsl, t.VsEntry);
                program.Fs = Function(t.FsMsl, t.FsEntry);
                Find(program);
                if (prebuild >= 2 && Pipeline(program, prebuild + 2, 1, false) == null)
                    throw new InvalidOperationException("Metal post pipeline failed to compile.");
            }
            catch (Exception e)
            {
                program.Error = e.Message;
                Super.Log($"[SkiaModel3D] shader: {e.Message}");
            }
        });
        return program;
    }

    IMTLFunction Function(string source, string entry)
    {
        using var library = _mtl.CreateLibrary(source, new MTLCompileOptions { PreserveInvariance = true }, out var error);
        if (library == null)
            throw new InvalidOperationException(error?.LocalizedDescription ?? "the shader does not compile");
        return library.CreateFunction(entry) ?? throw new InvalidOperationException($"no function {entry}");
    }

    static void Find(Program p)
    {
        p.Model = p.Find("u_model");
        p.ViewProj = p.Find("u_view_proj");
        p.Pick = p.Find("u_pick");
        p.PickId = p.Find("u_pick_id");
        p.OutlinePass = p.Find("u_outline_pass");
        p.Outline = p.Find("u_outline");
        p.Color = p.Find("u_color");
        p.Rough = p.Find("u_rough");
        p.Cut = p.Find("u_cut");
        p.Maps = p.Find("u_maps");
        p.NormalScale = p.Find("u_normal_scale");
        p.Metal = p.Find("u_metal");
        p.Coat = p.Find("u_clearcoat");
        p.Aniso = p.Find("u_anisotropy");
        p.Transmission = p.Find("u_transmission");
        p.TransmitVp = p.Find("u_transmit_vp");
        p.MorphCount = p.Find("u_morph_count");
        p.MorphWeights = p.Find("u_morph_weights");
        p.Emissive = p.Find("u_emissive");
        p.Occlusion = p.Find("u_occlusion_strength");
        p.Textured = p.Find("u_textured");
        p.Mouse = p.Find("iMouse");
        p.Field = p.Find(p.T.FieldName);
        p.Instanced = p.Find("u_instanced");
        p.ReadsMaterialImage = p.T.Textures.Any(x => x.Name == "iMaterialImage");
        p.MaterialIndex = p.Find("iMaterialIndex");
        p.MaterialImageResolution = p.Find("iMaterialImageResolution");
        p.Before = p.Find("u_before");
        p.Velocity = p.Find("u_velocity");
        p.SurfaceInStages = new[]
        {
            p.Model, p.Color, p.Rough, p.Cut, p.Maps, p.NormalScale, p.Metal, p.Emissive, p.Occlusion, p.Textured, p.Mouse, p.Field, p.Instanced,
            p.MaterialIndex, p.MaterialImageResolution, p.Before, p.Velocity, p.PickId,
        }.Any(a => a.InVs || a.InFs);
    }

    static int PipelineKey(int kind, int samples, bool blend, int target) => kind | samples << 3 | (blend ? 1 << 6 : 0) | target << 7;

    /// <summary>
    /// The pipeline of a program for a pass (0 the frame, 1 a shadow map, 2 the shadow floor, 3 a pick, 4 a pass after
    /// the scene into a half-float level, 5 the last one into the control's image) at a sample count, blended or not,
    /// into the scene's <paramref name="target"/> (0 the control's image, 1 half floats, 2 half floats and a second
    /// target of two half floats (velocity or depth), 3 of four (both)): made the first time it is asked for. Culling is the encoder's.
    /// </summary>
    IMTLRenderPipelineState Pipeline(Program program, int kind, int samples, bool blend, int target = 0)
    {
        var key = PipelineKey(kind, samples, blend, target);
        lock (program.Pipelines)
            if (program.Pipelines.TryGetValue(key, out var made))
                return made;
        var shadow = kind == 1;
        // A pass after the scene: a triangle made from the vertex index, over the whole frame, no depth.
        var post = kind is 4 or 5;
        // 6: the environment under a mirror floor's reflection, drawn where it left the frame uncovered (no depth test: DrawAll).
        var under = kind == 6;
        var info = new MTLRenderPipelineDescriptor
        {
            VertexFunction = program.Vs,
            // A shadow map keeps the fragment stage for what cut slots and masks cut away; it writes no color.
            FragmentFunction = kind == 7 ? null : program.Fs,
            VertexDescriptor = post ? null : kind is 2 or 6 ? _groundLayout : program.OwnStreams ? _ownLayout : _layout,
            DepthAttachmentPixelFormat = post ? MTLPixelFormat.Invalid : shadow ? ShadowFormat : MTLPixelFormat.Depth32Float,
            RasterSampleCount = (nuint)(shadow || post || kind == 3 ? 1 : samples),
        };
        var color = info.ColorAttachments[0];
        // A pick reads the point and the normal as they are: a float pixel.
        color.PixelFormat = shadow ? MTLPixelFormat.Invalid : kind == 3 ? MTLPixelFormat.RGBA32Float
            : kind == 4 || kind is 0 or 2 or 6 or 7 && target > 0 ? MTLPixelFormat.RGBA16Float : MTLPixelFormat.RGBA8Unorm;
        void Blend(MTLRenderPipelineColorAttachmentDescriptor c)
        {
            c.BlendingEnabled = true;
            c.SourceRgbBlendFactor = MTLBlendFactor.One;
            c.DestinationRgbBlendFactor = MTLBlendFactor.OneMinusSourceAlpha;
            c.RgbBlendOperation = MTLBlendOperation.Add;
            c.SourceAlphaBlendFactor = MTLBlendFactor.One;
            c.DestinationAlphaBlendFactor = MTLBlendFactor.OneMinusSourceAlpha;
            c.AlphaBlendOperation = MTLBlendOperation.Add;
            if (under)
            {
                c.SourceRgbBlendFactor = c.SourceAlphaBlendFactor = MTLBlendFactor.OneMinusDestinationAlpha;
                c.DestinationRgbBlendFactor = c.DestinationAlphaBlendFactor = MTLBlendFactor.One;
            }
        }
        if (blend)
            Blend(color);
        // The second target (velocity, depth) blends as the color (a blended surface writes none: 0 with alpha 0).
        if (target >= 2 && kind is 0 or 2 or 6 or 7)
        {
            var velocity = info.ColorAttachments[1];
            velocity.PixelFormat = target == 3 ? MTLPixelFormat.RGBA16Float : MTLPixelFormat.RG16Float;
            if (blend)
                Blend(velocity);
        }
        // A single unsupported pipeline prevents serialization of the entire archive.
        // iOS also rejects instanced surface programs even with a fragment function.
        // Keep their in-memory pipeline cache and the separate translated shader cache.
        // The post passes (no vertex layout, no depth) are refused on Mac Catalyst as well: kept out, they are rebuilt
        // each launch and the archive of every other pipeline is written again.
        var archive = info.FragmentFunction == null || post ? null : program.Archive;
#if IOS
        if (program.T.Instances)
            archive = null;
#endif
        if (archive != null)
            info.BinaryArchives = new[] { archive };
        var state = _mtl.CreateRenderPipelineState(info, out var error);
        if (state == null)
        {
            if (!program.PipelineSaid)
                Super.Log($"[SkiaModel3D] pipeline failed: {error?.LocalizedDescription}");
            program.PipelineSaid = true;
        }
        else if (archive != null)
            lock (program.Added)
                program.Added.Add(info);
        lock (program.Pipelines)
            program.Pipelines[key] = state;
        return state;
    }

    #endregion

    #region Uploads

    /// <summary>
    /// A texture with its mipmaps, as glGenerateMipmap, a piece of it at a time (<see cref="UploadTime"/>); true = it is
    /// complete. <paramref name="queue"/> null: no mipmaps (1x1).
    /// </summary>
    bool UploadTexture(Image3D source, IMTLCommandQueue queue, ref IMTLTexture texture, ref int row)
    {
        var mipmapped = queue != null && (source.Width > 1 || source.Height > 1);
        if (texture == null)
        {
            var info = MTLTextureDescriptor.CreateTexture2DDescriptor(MTLPixelFormat.RGBA8Unorm, (nuint)source.Width, (nuint)source.Height, mipmapped);
            info.Usage = MTLTextureUsage.ShaderRead;
            texture = _mtl.CreateTexture(info);
        }

        var rows = UploadTime.Rows(source, row);
        fixed (byte* p = source.Rgba)
            texture.ReplaceRegion(MTLRegion.Create2D(0, row, source.Width, rows), 0, (IntPtr)(p + (long)row * source.Width * 4), (nuint)(source.Width * 4));
        GC.KeepAlive(source);
        row += rows;
        if (row < source.Height)
            return false;
        if (mipmapped)
        {
            using var cb = queue.CommandBuffer();
            using var blit = cb.BlitCommandEncoder;
            blit.GenerateMipmapsForTexture(texture);
            blit.EndEncoding();
            cb.Commit();
        }

        return true;
    }

    /// <summary>A small picture as a texture, at once.</summary>
    IMTLTexture UploadTexture(Image3D source, IMTLCommandQueue queue)
    {
        IMTLTexture texture = null;
        var row = 0;
        while (!UploadTexture(source, queue, ref texture, ref row))
        {
        }

        return texture;
    }

    /// <summary>The changes of a primitive's animated shapes as a texture the vertex shader reads texel by texel, 2048 wide (<see cref="Primitive3D.Deltas"/>).</summary>
    IMTLTexture UploadDeltas(Vector4[] deltas)
    {
        var height = deltas.Length / 2048;
        var info = MTLTextureDescriptor.CreateTexture2DDescriptor(MTLPixelFormat.RGBA32Float, 2048, (nuint)height, false);
        info.Usage = MTLTextureUsage.ShaderRead;
        var texture = _mtl.CreateTexture(info);
        fixed (Vector4* source = deltas)
            texture.ReplaceRegion(MTLRegion.Create2D(0, 0, 2048, height), 0, (IntPtr)source, (nuint)(2048 * sizeof(Vector4)));
        return texture;
    }

    /// <summary>A panorama's textures (half floats: its levels as mipmaps, its rough bands), uploaded the first time; null = none.</summary>
    (IMTLTexture Levels, IMTLTexture Rough) EnvTextures(EnvData data)
    {
        if (data == null)
            return default;
        if (_envs.TryGetValue(data.Id, out var have))
            return have;
        IMTLTexture Upload((int W, int H, ushort[] Px)[] levels)
        {
            var info = MTLTextureDescriptor.CreateTexture2DDescriptor(MTLPixelFormat.RGBA16Float, (nuint)levels[0].W, (nuint)levels[0].H, levels.Length > 1);
            info.MipmapLevelCount = (nuint)levels.Length;
            info.Usage = MTLTextureUsage.ShaderRead;
            var texture = _mtl.CreateTexture(info);
            for (var k = 0; k < levels.Length; k++)
                fixed (ushort* px = levels[k].Px)
                    texture.ReplaceRegion(MTLRegion.Create2D(0, 0, levels[k].W, levels[k].H), (nuint)k, (IntPtr)px, (nuint)(levels[k].W * 8));
            return texture;
        }
        return _envs[data.Id] = (Upload(data.Levels), Upload([data.Rough]));
    }

    /// <summary>The program of the environment behind the scene (drawn as the shadow floor is), built the first time; null when it did not build.</summary>
    Program EnvBackground()
    {
        _envBack ??= Build(Programs3D.EnvBackgroundVs, Programs3D.EnvBackgroundFs, false, 1);
        return Ready(_envBack).Error == null ? _envBack : null;
    }

    static readonly string[] PostTexts = { Programs3D.PostDownFs, Programs3D.PostUpFs, Programs3D.PostLastFs, Programs3D.PostTilesFs, Programs3D.PostNearFs, Programs3D.PostBlurFs };

    /// <summary>A pass after the scene (the last one draws into the control's image), started on its thread the first time.</summary>
    Program PostOf(int i) => _post[i] ??= Build(Programs3D.PostVs, PostTexts[i], false, i == 2 ? 3 : 2);

    /// <summary>The passes of these effects: the last one always, bloom's two, motion blur's three.</summary>
    static bool Uses(int i, bool bloom, bool motion) => i == 2 || (i < 2 ? bloom : motion);

    /// <summary>The passes of these effects are built; starts them the first time.</summary>
    bool PostSoon(bool bloom, bool motion)
    {
        var all = true;
        for (var i = 0; i < _post.Length; i++)
            if (Uses(i, bloom, motion))
                all &= PostOf(i).Built.IsCompleted;
        return all;
    }

    /// <summary>Every pass after the scene that this frame draws is built; starts them the first time.</summary>
    bool PostSoon(in RenderStyle style)
    {
        var all = PostSoon(style.Bloom != null, style.MotionBlur != null);
        if (style.AmbientOcclusion != null)
            foreach (var p in StartAo())
                all &= p.Built.IsCompleted;
        if (style.LightShafts != null)
            all &= StartShafts().Built.IsCompleted;
        if (style.DepthOfField.HasValue)
            all &= Gather().Built.IsCompleted;
        if (style.DepthOfField.HasValue && style.PostChain == null)
            all &= Focused().Built.IsCompleted;
        if (style.PostChain is { } chain)
            for (var i = 0; i < chain.Passes.Length; i++)
                all &= PostStage(chain.Passes[i].Shader, i < chain.Slots.Length)?.Built.IsCompleted ?? true;
        return all;
    }

    Program[] StartAo() => _ao ??= new[] { Build(Programs3D.PostVs, Programs3D.PostAoFs, false, 2), Build(Programs3D.PostVs, Programs3D.PostAoBlurFs, false, 2) };

    Program StartShafts() => _shafts ??= Build(Programs3D.PostVs, Programs3D.PostShaftsFs, false, 2);

    Program Gather() => _gather ??= Build(Programs3D.PostVs, Programs3D.PostDofFs, false, 2);

    Program Focused() => _focused ??= Build(Programs3D.PostVs, Programs3D.PostChainFs, false, 3);

    /// <summary>Ambient occlusion's passes (shade, blur); null when one did not build.</summary>
    Program[] AoPrograms()
    {
        foreach (var p in StartAo())
            if (Ready(p).Error != null)
                return null;
        return _ao;
    }

    /// <summary>Light shafts' pass; null when it did not build.</summary>
    Program ShaftsProgram() => Ready(StartShafts()).Error != null ? null : _shafts;

    /// <summary>The passes after the scene (down, up, last, tiles, near, gather) these effects draw, built; null when one did not build.</summary>
    Program[] PostPrograms(bool bloom, bool motion)
    {
        for (var i = 0; i < _post.Length; i++)
            if (Uses(i, bloom, motion) && Ready(PostOf(i)).Error != null)
                return null;
        return _post;
    }

    static nuint AlignUp(nuint v) => (v + 15) & ~(nuint)15;

    static nuint BytesOf(Primitive3D p)
    {
        var n = (nuint)p.Positions.Length;
        return AlignUp(n * 12) * 3 + AlignUp(n * 8) + AlignUp(n * 16) * 3 + AlignUp((nuint)p.Indices.Length * 4 + 2) + (p.HasOwnStreams ? AlignUp(n * 16) * (nuint)OwnBuffers.Length : 0);
    }

    /// <summary>Writes a surface's vertices from <paramref name="at"/> on; the offsets of its streams (<see cref="GpuModel.Offsets"/>).</summary>
    static nuint[] Write(Primitive3D p, byte* mapped, ref nuint at)
    {
        var next = at;
        // Streams a primitive lacks get the values GL's generic attributes give (uv and joints 0, weight 1 on the first
        // joint, tangent w 0 = none).
        nuint Put<T>(T[] data, int count, T fill) where T : unmanaged
        {
            var start = next;
            var dst = (T*)(mapped + start);
            if (data != null && data.Length == count)
                fixed (T* src = data)
                    System.Buffer.MemoryCopy(src, dst, (long)count * sizeof(T), (long)count * sizeof(T));
            else
                for (var i = 0; i < count; i++)
                    dst[i] = fill;
            next = AlignUp(start + (nuint)(count * sizeof(T)));
            return start;
        }

        var n = p.Positions.Length;
        nuint[] offsets =
        [
            Put(p.Positions, n, Vector3.Zero),
            Put(p.Normals, n, Vector3.Zero),
            Put(p.Uvs, n, Vector2.Zero),
            Put(p.Joints, n, Vector4.Zero),
            Put(p.Weights, n, new Vector4(1, 0, 0, 0)),
            Put(p.OutlineDirections(), n, Vector3.Zero),
            Put(p.Tangents, n, Vector4.Zero),
        ];
        if (p.HasOwnStreams)
            offsets =
            [
                .. offsets,
                Put(p.Colors, n, Vector4.One),
                Put(p.NormalMetalUvs, n, Vector4.Zero),
                Put(p.EmissionOcclusionUvs, n, Vector4.Zero),
            ];
        at = next;
        return offsets;
    }

    /// <summary>A model's room on the device: all its vertex and index data goes into one buffer.</summary>
    GpuModel Begin(Scene3D scene)
    {
        nuint total = 0;
        foreach (var primitives in scene.Meshes)
        foreach (var p in primitives)
            total += BytesOf(p);

        var model = new GpuModel
        {
            Textures = new IMTLTexture[scene.Images.Length],
            Offsets = scene.Meshes.Select(m => new nuint[m.Length][]).ToArray(),
            Indices = scene.Meshes.Select(m => new IndexRange[m.Length]).ToArray(),
            Lods = scene.Meshes.Select(m => new LodBuffer[m.Length]).ToArray(),
            Buffer = _mtl.CreateBuffer(Math.Max(16, total), MTLResourceOptions.StorageModeShared),
        };
        model.Skip(scene);
        return model;
    }

    /// <summary>The next piece of a model: some rows of a picture, or a surface.</summary>
    void Upload(Scene3D scene, GpuModel model)
    {
        if (model.Image < scene.Images.Length)
        {
            if (UploadTexture(scene.Images[model.Image], _uploadQueue, ref model.Textures[model.Image], ref model.Row))
                (model.Image, model.Row) = (model.Image + 1, 0);
        }
        else
        {
            var mapped = (byte*)model.Buffer.Contents;
            var (m, k) = (model.Mesh, model.Surface);
            var p = scene.Meshes[m][k];
            model.Offsets[m][k] = Write(p, mapped, ref model.At);
            model.Indices[m][k] = UploadIndices(mapped, ref model.At, p.Positions.Length, p.Indices);
            if (p.TargetCount > 0)
                (model.Morph ??= new())[p] = UploadDeltas(p.Deltas);
            model.Next(scene);
        }

        if (model.Complete(scene))
            Lod3D.Start(scene);
    }

    /// <summary>The queue of this frame, for the mipmaps of what is uploaded.</summary>
    IMTLCommandQueue _uploadQueue;
    readonly UploadTime _uploads = new();

    /// <summary>For levels of detail, apart from the models: a crowd is drawn in them from its first picture on.</summary>
    readonly UploadTime _levelUploads = new();
    Func<Scene3D, bool> _modelSoon;
    Func<Image3D, bool> _imageSoon;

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
            UploadTexture(image, _uploadQueue, ref gpu.Texture, ref gpu.Row);
            _uploads.Done();
        }

        return true;
    }

    /// <summary>The texture of an image put on a material or a slot, uploaded before the first frame that draws it.</summary>
    IMTLTexture ImageTexture(Image3D image)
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
    IMTLTexture ColorTexture(Vector4 color)
    {
        var key = Srgb8(color);
        if (!_colorTextures.TryGetValue(key, out var t))
            _colorTextures[key] = t = UploadTexture(new Image3D(1, 1, BitConverter.GetBytes(key)), null);
        return t;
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

    #endregion

    #region Frames

    /// <summary>The sample count the device offers for <paramref name="wanted"/> (0, 2, 4): itself, else the other
    /// multisampled one, else 1.</summary>
    int SampleCount(int wanted, bool down = false) => _mtl == null ? 1 : Math3D.SampleChoice(_sampleCounts, wanted, down);

    /// <summary>The device's sample counts (bit n = n samples), asked once.</summary>
    uint _sampleCounts;

    /// <summary>The scene's target (<see cref="Pipeline"/>) with these effects.</summary>
    static int TargetOf(bool hdr, bool motion, bool depth) => !hdr ? 0 : motion && depth ? 3 : motion || depth ? 2 : 1;

    // ponytail: thin glass keeps the samples after resolving them, which GPUs before Apple3 (A9) cannot: one sample there;
    // a resolve pass of its own if they ever matter.
    int SamplesOf(int wanted, bool glass, bool down) =>
        glass && !_mtl.SupportsFamily(MTLGpuFamily.Apple3) && !_mtl.SupportsFamily(MTLGpuFamily.Mac2) ? 1 : SampleCount(wanted, down);

    MtlTarget EnsureTarget(GRContext gr, RenderTarget target, int w, int h, int samplesWanted, bool hdr, bool motion, bool ao, bool shafts, bool glass, bool down,
        PostChain3D route, bool lens)
    {
        var scales = route?.Scales ?? Array.Empty<int>();
        bool depthOutput = ao || shafts || route != null || lens;
        int kind = TargetOf(hdr, motion, depthOutput);
        var samples = SamplesOf(samplesWanted, glass, down);
        var t = target.Native as MtlTarget;
        if (t != null && t.Device == _device && target.Width == w && target.Height == h && t.Samples == samples && target.Image != null && target.Context == gr
            && t.Hdr == hdr && t.Motion == motion && t.Ao == ao && t.Shafts == shafts && t.Glass == glass
            && t.Kind == kind && (t.Gather.Texture != null) == lens && scales.AsSpan().SequenceEqual(t.Scales))
            return t;
        // A pick the old target still waited for: the CPU ray answers it.
        if (t?.Pending is { } lost)
        {
            t.Pending = null;
            Renderer3D.Picks.Answered.Add((lost.Request, true, null));
        }
        // A resize, or smooth edges switched: Metal keeps the old textures alive while a command buffer uses them.
        Release(target);

        var msaa = samples > 1;
        var colorInfo = MTLTextureDescriptor.CreateTexture2DDescriptor(MTLPixelFormat.RGBA8Unorm, (nuint)w, (nuint)h, false);
        colorInfo.Usage = MTLTextureUsage.RenderTarget | MTLTextureUsage.ShaderRead;
        colorInfo.StorageMode = MTLStorageMode.Private;
        var depthInfo = MTLTextureDescriptor.CreateTexture2DDescriptor(MTLPixelFormat.Depth32Float, (nuint)w, (nuint)h, false);
        depthInfo.Usage = MTLTextureUsage.RenderTarget;
        depthInfo.StorageMode = MTLStorageMode.Private;
        if (msaa)
        {
            // The samples live only during the pass: on Apple GPUs they stay in tile memory (memoryless), no RAM.
            // Not with thin glass: they are drawn on after the copy of what is behind it.
            var memoryless = !glass && _mtl.SupportsFamily(MTLGpuFamily.Apple1);
            depthInfo.TextureType = MTLTextureType.k2DMultisample;
            depthInfo.SampleCount = (nuint)samples;
            depthInfo.StorageMode = memoryless ? MTLStorageMode.Memoryless : MTLStorageMode.Private;
        }
        t = new MtlTarget { Device = _device, Samples = samples, Color = _mtl.CreateTexture(colorInfo), Depth = _mtl.CreateTexture(depthInfo), Hdr = hdr, Motion = motion, Ao = ao,
            Shafts = shafts, Glass = glass, Kind = kind, Scales = scales };
        if (msaa && !hdr)
        {
            var msaaInfo = MTLTextureDescriptor.CreateTexture2DDescriptor(MTLPixelFormat.RGBA8Unorm, (nuint)w, (nuint)h, false);
            msaaInfo.TextureType = MTLTextureType.k2DMultisample;
            msaaInfo.SampleCount = (nuint)samples;
            msaaInfo.Usage = MTLTextureUsage.RenderTarget;
            msaaInfo.StorageMode = depthInfo.StorageMode;
            t.MsaaColor = _mtl.CreateTexture(msaaInfo);
        }

        // Made once per size: the frames only reuse it.
        t.Pass = new MTLRenderPassDescriptor();
        IMTLTexture Texture(MTLPixelFormat format, int tw, int th, int s = 1)
        {
            var info = MTLTextureDescriptor.CreateTexture2DDescriptor(format, (nuint)tw, (nuint)th, false);
            info.Usage = s > 1 ? MTLTextureUsage.RenderTarget : MTLTextureUsage.RenderTarget | MTLTextureUsage.ShaderRead;
            info.StorageMode = s > 1 ? depthInfo.StorageMode : MTLStorageMode.Private;
            if (s > 1)
            {
                info.TextureType = MTLTextureType.k2DMultisample;
                info.SampleCount = (nuint)s;
            }
            return _mtl.CreateTexture(info);
        }
        void Attach(MTLRenderPassColorAttachmentDescriptor a, IMTLTexture single, IMTLTexture multi)
        {
            a.Texture = multi ?? single;
            a.LoadAction = MTLLoadAction.Clear;
            if (multi != null)
            {
                a.ResolveTexture = single;
                a.StoreAction = MTLStoreAction.MultisampleResolve;
            }
            else
                a.StoreAction = MTLStoreAction.Store;
            a.ClearColor = new MTLClearColor(0, 0, 0, 0);
        }
        if (hdr)
        {
            // Bloom and motion blur: the scene in half floats (with motion blur the velocity image as the second
            // color), the chain's levels, motion blur's levels, and the last pass into Color.
            t.Scene = Texture(MTLPixelFormat.RGBA16Float, w, h);
            t.MsaaScene = msaa ? Texture(MTLPixelFormat.RGBA16Float, w, h, samples) : null;
            Attach(t.Pass.ColorAttachments[0], t.Scene, t.MsaaScene);
            // The second target: the velocity, the depth (two half floats) or both (four).
            if (t.Kind >= 2)
            {
                var format = t.Kind == 3 ? MTLPixelFormat.RGBA16Float : MTLPixelFormat.RG16Float;
                t.Second = Texture(format, w, h);
                t.MsaaSecond = msaa ? Texture(format, w, h, samples) : null;
                Attach(t.Pass.ColorAttachments[1], t.Second, t.MsaaSecond);
            }
            t.Output = new MTLRenderPassDescriptor();
            var output = t.Output.ColorAttachments[0];
            output.Texture = t.Color;
            output.LoadAction = MTLLoadAction.DontCare;
            output.StoreAction = MTLStoreAction.Store;
            MtlLevel Level(int lw, int lh)
            {
                var l = new MtlLevel { Texture = Texture(MTLPixelFormat.RGBA16Float, lw, lh), Pass = new MTLRenderPassDescriptor(), W = lw, H = lh };
                var a = l.Pass.ColorAttachments[0];
                a.Texture = l.Texture;
                a.LoadAction = MTLLoadAction.DontCare;
                a.StoreAction = MTLStoreAction.Store;
                return l;
            }
            // Slots come from PostChain3D's lifetime analysis, including named taps.
            t.Extra = new MtlLevel[scales.Length];
            for (int i = 0; i < scales.Length; i++)
                t.Extra[i] = Level(Math.Max(1, w / scales[i]), Math.Max(1, h / scales[i]));
            if (lens)
                t.Gather = Level(Math.Max(1, w / 2), Math.Max(1, h / 2));
            var chain = new List<MtlLevel>();
            // The chain starts at a quarter of the size: the bright pass's 4 reads cover 4 x 4.
            int sw = w / 2, sh = h / 2;
            while (chain.Count < Renderer3D.BloomLevels && sw >= 4 && sh >= 4)
            {
                sw /= 2;
                sh /= 2;
                chain.Add(Level(sw, sh));
            }
            t.Down = chain.ToArray();
            t.Up = chain.Take(Math.Max(0, chain.Count - 1)).Select(l => Level(l.W, l.H)).ToArray();
            if (motion)
            {
                const int tile = Renderer3D.BlurTile, block = Renderer3D.BlurBlock;
                int tw = (w + tile - 1) / tile, th = (h + tile - 1) / tile;
                t.Blurred = Level(Math.Max(1, w / 2), Math.Max(1, h / 2));
                t.Blocks = Level((w + block - 1) / block, (h + block - 1) / block);
                t.Tiles = Level(tw, th);
                t.Near = Level(tw, th);
            }
            if (ao)
            {
                t.AoRaw = Level(Math.Max(1, w / 2), Math.Max(1, h / 2));
                t.AoBlurred = Level(Math.Max(1, w / 2), Math.Max(1, h / 2));
            }
            if (shafts)
            {
                var (qw, qh) = Add3d.Shafts.Size(w, h);
                t.ShaftsRaw = Level(qw, qh);
                t.ShaftsSmooth = Level(qw, qh);
            }
        }
        else
            Attach(t.Pass.ColorAttachments[0], t.Color, t.MsaaColor);
        var depth = t.Pass.DepthAttachment;
        depth.Texture = t.Depth;
        depth.LoadAction = MTLLoadAction.Clear;
        depth.StoreAction = MTLStoreAction.DontCare;
        depth.ClearDepth = 1;
        if (glass)
        {
            // The glass shader reads up to level 6, at full roughness.
            var info = MTLTextureDescriptor.CreateTexture2DDescriptor(hdr ? MTLPixelFormat.RGBA16Float : MTLPixelFormat.RGBA8Unorm, (nuint)w, (nuint)h, true);
            info.MipmapLevelCount = Math.Min(7, info.MipmapLevelCount);
            info.Usage = MTLTextureUsage.ShaderRead;
            info.StorageMode = MTLStorageMode.Private;
            t.Behind = _mtl.CreateTexture(info);
            t.Before = Part(first: true);
            t.After = Part(first: false);
        }

        // The scene's pass in two parts around the copy: the first keeps color and depth, the second goes on from them.
        MTLRenderPassDescriptor Part(bool first)
        {
            var part = (MTLRenderPassDescriptor)t.Pass.Copy();
            for (var i = 0; i < (t.Kind >= 2 ? 2 : 1); i++)
            {
                var a = part.ColorAttachments[i];
                if (!first)
                    a.LoadAction = MTLLoadAction.Load;
                else if (msaa)
                    a.StoreAction = MTLStoreAction.StoreAndMultisampleResolve;
            }

            if (first)
                part.DepthAttachment.StoreAction = MTLStoreAction.Store;
            else
                part.DepthAttachment.LoadAction = MTLLoadAction.Load;
            return part;
        }

        target.Native = t;
        target.Context = gr;
        target.Width = w;
        target.Height = h;
        target.ShadowKey = null;
        // The texture keeps its identity: one image wraps it until the next resize. Its rows are in GL's order, so it is
        // shown bottom-left first like the GL texture.
        using var backend = new GRBackendTexture(w, h, false, new GRMtlTextureInfo(t.Color.Handle));
        target.Image = SKImage.FromTexture(gr, backend, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888, SKAlphaType.Premul);
        return t;
    }

    /// <summary>The target's pick pixel (one float pixel, its depth, its pass, a shared buffer for the two pixels), made the first time.</summary>
    void PickTarget(MtlTarget t)
    {
        if (t.PickPass != null)
            return;
        var colorInfo = MTLTextureDescriptor.CreateTexture2DDescriptor(MTLPixelFormat.RGBA32Float, 1, 1, false);
        colorInfo.Usage = MTLTextureUsage.RenderTarget;
        colorInfo.StorageMode = MTLStorageMode.Private;
        var depthInfo = MTLTextureDescriptor.CreateTexture2DDescriptor(MTLPixelFormat.Depth32Float, 1, 1, false);
        depthInfo.Usage = MTLTextureUsage.RenderTarget;
        depthInfo.StorageMode = MTLStorageMode.Private;
        t.PickColor = _mtl.CreateTexture(colorInfo);
        t.PickDepth = _mtl.CreateTexture(depthInfo);
        // Shared: the CPU reads it without a copy once the GPU is done.
        t.PickBuffer = _mtl.CreateBuffer(32, MTLResourceOptions.StorageModeShared);
        t.PickPass = new MTLRenderPassDescriptor();
        var color = t.PickPass.ColorAttachments[0];
        color.Texture = t.PickColor;
        color.LoadAction = MTLLoadAction.Clear;
        color.StoreAction = MTLStoreAction.Store;
        color.ClearColor = new MTLClearColor(0, 0, 0, 0);
        var depth = t.PickPass.DepthAttachment;
        depth.Texture = t.PickDepth;
        depth.LoadAction = MTLLoadAction.Clear;
        depth.StoreAction = MTLStoreAction.DontCare;
        depth.ClearDepth = 1;
    }

    /// <summary>The target's shadow maps: <paramref name="count"/> of <paramref name="size"/>, made again when the size changed.</summary>
    void EnsureShadowMaps(MtlTarget t, RenderTarget target, int count, int size)
    {
        if (t.ShadowSize != size)
        {
            t.DisposeShadowMaps();
            t.ShadowSize = size;
        }
        while (t.ShadowMaps.Count < count)
        {
            var map = DepthMap(size);
            t.ShadowMaps.Add((map, DepthPass(map)));
            target.ShadowKey = null;
        }
    }

    /// <summary>A buffer the GPU is done with, holding at least <paramref name="size"/> bytes.</summary>
    FrameBuffer NextFrame(int size)
    {
        foreach (var f in _frames)
            if (!f.Busy)
            {
                if ((int)f.Buffer.Length < size)
                {
                    f.Buffer.Dispose();
                    f.Buffer = _mtl.CreateBuffer((nuint)Math.Max(size, (int)f.Buffer.Length * 2), MTLResourceOptions.StorageModeShared);
                }
                return f;
            }
        var made = new FrameBuffer { Buffer = _mtl.CreateBuffer((nuint)Math.Max(size, 64 * 1024), MTLResourceOptions.StorageModeShared) };
        _frames.Add(made);
        return made;
    }

    #endregion

    #region Drawing

    /// <summary>Appends <paramref name="count"/> bytes at the next offset a uniform block may start at; their offset.</summary>
    uint Push(int count)
    {
        var at = Reserve(count);
        _staging.AsSpan(at, count).Clear();
        return (uint)at;
    }

    uint Push(ReadOnlySpan<byte> data)
    {
        var at = Reserve(data.Length);
        data.CopyTo(_staging.AsSpan(at));
        return (uint)at;
    }

    /// <summary>As <see cref="Push(int)"/>, the bytes left as they are: for the caller to write them all.</summary>
    int Reserve(int count)
    {
        var at = (_used + _align - 1) & ~(_align - 1);
        if (at + count > _staging.Length)
            Array.Resize(ref _staging, Math.Max(_staging.Length * 2, at + count));
        _used = at + count;
        return at;
    }

    /// <summary>For programs without a draw block (the floor, blobs, the environment, post passes).</summary>
    static void Put(Span<byte> vs, Span<byte> fs, in At at, ReadOnlySpan<float> values) => Put(vs, fs, default, at, values);

    /// <summary>Writes a uniform into each block that declares it: the stages' and the surface's draw block.</summary>
    static void Put(Span<byte> vs, Span<byte> fs, Span<byte> draw, in At at, ReadOnlySpan<float> values)
    {
        if (at.InVs)
            Glsl3D.Write(vs, at.Vs, values);
        if (at.InFs)
            Glsl3D.Write(fs, at.Fs, values);
        if (at.InDraw)
            Glsl3D.Write(draw, at.Draw, values);
    }

    static void Put(Span<byte> vs, Span<byte> fs, Span<byte> draw, in At at, float value) => Put(vs, fs, draw, at, MemoryMarshal.CreateReadOnlySpan(ref value, 1));

    static void Put(Span<byte> vs, Span<byte> fs, Span<byte> draw, in At at, Vector3 value) => Put(vs, fs, draw, at, MemoryMarshal.Cast<Vector3, float>(MemoryMarshal.CreateReadOnlySpan(ref value, 1)));

    static void Put(Span<byte> vs, Span<byte> fs, Span<byte> draw, in At at, Vector4 value) => Put(vs, fs, draw, at, MemoryMarshal.Cast<Vector4, float>(MemoryMarshal.CreateReadOnlySpan(ref value, 1)));

    static void Put(Span<byte> vs, Span<byte> fs, Span<byte> draw, in At at, Matrix4x4 value) => Put(vs, fs, draw, at, MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref value, 1)));

    static void Put(Span<byte> vs, Span<byte> fs, in At at, float value) => Put(vs, fs, at, MemoryMarshal.CreateReadOnlySpan(ref value, 1));

    static void Put(Span<byte> vs, Span<byte> fs, in At at, Vector3 value) => Put(vs, fs, at, MemoryMarshal.Cast<Vector3, float>(MemoryMarshal.CreateReadOnlySpan(ref value, 1)));

    static void Put(Span<byte> vs, Span<byte> fs, in At at, Vector4 value) => Put(vs, fs, at, MemoryMarshal.Cast<Vector4, float>(MemoryMarshal.CreateReadOnlySpan(ref value, 1)));

    static void Put(Span<byte> vs, Span<byte> fs, in At at, Matrix4x4 value) => Put(vs, fs, at, MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref value, 1)));

    static void Put(Program p, Span<byte> vs, Span<byte> fs, string name, ReadOnlySpan<float> values)
    {
        var at = p.Find(name);
        Put(vs, fs, at, values);
    }

    void AddTexture(IMTLTexture texture, IMTLSamplerState sampler)
    {
        if (_textureCount + 1 > _textures.Length)
            Array.Resize(ref _textures, _textures.Length * 2);
        _textures[_textureCount++] = (texture, sampler);
    }

    /// <summary>One view of a frame: into the frame (<c>Map</c> -1) or into the shadow map of caster <c>Map</c>.</summary>
    struct View
    {
        public Matrix4x4 ViewProj;
        /// <summary>GL's u_pick: 0 the frame, 1 and 2 a pick's passes, 3 a shadow map.</summary>
        public int Pick;
        public bool Outline, Blend;
        public int Map;
        /// <summary>The frame's blended surfaces: thin glass shows what is drawn before them. Its mirror image, picks and shadow maps have none (as on GL).</summary>
        public bool Glass;
        /// <summary>The mirror floor's views: the camera mirrored across the floor; null = any other view.</summary>
        public Mirror? Mirror;
    }

    void Render(IMTLCommandQueue queue, MtlTarget t, RenderTarget target, RenderItem[] items, int count, in RenderStyle style, Slots slots, int casting, int grid, in Matrix4x4 viewProj, int w, int h)
    {
        var shaders = style.Shaders;
        var shadows = style.Shadows;
        var casters = shadows?.Casters ?? Array.Empty<Caster>();
        _lastSlots = null;
        _env = EnvTextures(style.Env);
        var envBack = style.Env != null && style.Environment is { Background: true } ? EnvBackground() : null;
        var readsImage = Reads(slots);
        for (var o = 0; o < count; o++)
            if (items[o].Materials != null)
                foreach (var m in items[o].Materials)
                    if (m.Shaders != null && !m.Shaders.IsEmpty)
                        readsImage |= Reads(m.Shaders);
        // iMaterialImage on surfaces without a texture: a 1 x 1 of the color they draw.
        if (readsImage)
            for (var o = 0; o < count; o++)
            {
                var scene = items[o].Scene;
                for (var i = 0; i < scene.Materials.Length; i++)
                {
                    var changed = items[o].Materials != null && i < items[o].Materials.Length ? items[o].Materials[i] : default;
                    ColorTexture(changed.HasColor ? changed.Color : scene.Materials[i].Color);
                }
                ColorTexture(new Vector4(0.8f, 0.8f, 0.8f, 1));
            }

        // Shadows: per casting light a depth map, drawn again only when what it shows changed.
        var drawMaps = false;
        if (casting > 0)
        {
            EnsureShadowMaps(t, target, casting, shadows.Map);
            // Movement and alpha slots can change them every frame: with those, drawn every frame.
            static bool Moving(Slots s) => s != null && (s[Slot.Movement] != null || s[Slot.Alpha] != null);
            var still = !Moving(slots);
            for (var o = 0; o < count && still; o++)
                // snow and rain cast no shadow: their slots never redraw the maps
                if (items[o].Materials != null && items[o].Key != Particles3D.Key)
                    foreach (var m in items[o].Materials)
                        still &= !Moving(m.Shaders);
            long? key = still ? Renderer3D.ShadowKey(casters, items, count) : null;
            drawMaps = key == null || key != target.ShadowKey;
            target.ShadowKey = key;
        }

        _run++;
        _eye = Renderer3D.Eye(viewProj);
        _draws.Clear();
        _used = 0;
        _textureCount = 0;
        // The joints of unskinned draws: identities at 0.
        var noJoints = Push(MemoryMarshal.AsBytes(Identity.AsSpan()));
        _oneRow = Push((int)InstanceStride);
        var imageSize = shaders?.Size ?? new Vector2(512, 512);
        if (shaders != null)
            foreach (var (name, image) in shaders.Images)
                if (name == "iImage1")
                    imageSize = new Vector2(image.Width, image.Height);

        // A pick drawn earlier: answered once its command buffer finished, never waited for.
        var picks = Renderer3D.Picks;
        if (t.Pending is { Done: true } pending)
        {
            t.Pending = null;
            if (pending.Failed)
                picks.Answered.Add((pending.Request, true, null));
            else
            {
                new ReadOnlySpan<float>((void*)t.PickBuffer.Contents, 8).CopyTo(_pickRead);
                picks.Answered.Add((pending.Request, false, Picked.From(pending.Surfaces, _pickRead)));
            }
        }
        // A pick asked now: drawn after the frame into one float pixel. Busy with an earlier one: the control asks again
        // next frame.
        Picking picking = null;
        if (style.Pick is { } request)
        {
            picks.Taken = t.Pending == null;
            if (t.Pending == null)
            {
                PickTarget(t);
                picking = new Picking { Request = request, Surfaces = new List<(int, int, int)>() };
            }
        }
        _pickSurfaces = picking?.Surfaces;

        var views = 0;
        Span<View> list = stackalloc View[Shadows3D.MaxCasters + 10];
        if (drawMaps)
            for (var k = 0; k < casting; k++)
                list[views++] = new View { ViewProj = casters[k].ViewProj, Pick = 3, Map = k };
        // The mirror floor first: the scene mirrored across the floor, faded, over nothing (as on GL).
        var mirrorViews = 0;
        if (style.Mirror is { } mirror && mirror.ViewProj(viewProj, out var mirrorVp))
        {
            if (style.Outline > 0)
                list[views++] = new View { ViewProj = mirrorVp, Outline = true, Map = -1, Mirror = mirror };
            list[views++] = new View { ViewProj = mirrorVp, Map = -1, Mirror = mirror };
            list[views++] = new View { ViewProj = mirrorVp, Blend = true, Map = -1, Mirror = mirror };
            mirrorViews = views;
        }
        if (style.Outline > 0)
            list[views++] = new View { ViewProj = viewProj, Outline = true, Map = -1 };
        var opaqueView = views;
        list[views++] = new View { ViewProj = viewProj, Map = -1 };
        list[views++] = new View { ViewProj = viewProj, Blend = true, Map = -1, Glass = t.Glass };
        // The picked pixel made the whole 1 x 1 target (as on GL); opaque then blended, unblended.
        if (picking != null)
        {
            var asked = picking.Request;
            float nx = (asked.X + 0.5f) / w * 2 - 1, ny = 1 - (asked.Y + 0.5f) / h * 2;
            var vp = viewProj * Matrix4x4.CreateTranslation(-nx, -ny, 0) * Matrix4x4.CreateScale(w, h, 1);
            for (var mode = 1; mode <= 2; mode++)
            {
                list[views++] = new View { ViewProj = vp, Pick = mode, Map = -1 };
                list[views++] = new View { ViewProj = vp, Pick = mode, Blend = true, Map = -1 };
            }
        }

        // The environment behind everything: first in the frame, no depth written (drawn as the shadow floor is); with a
        // mirror floor, after its reflection and under it (kind 6).
        var envAt = -1;
        if (envBack != null)
        {
            var b = envBack;
            var vsAt = Push((int)b.T.Blocks[Glsl3D.VsBlock].Size);
            var fsAt = Push((int)b.T.Blocks[Glsl3D.FsBlock].Size);
            var vs = _staging.AsSpan((int)vsAt, (int)b.T.Blocks[Glsl3D.VsBlock].Size);
            var fs = _staging.AsSpan((int)fsAt, (int)b.T.Blocks[Glsl3D.FsBlock].Size);
            var look = style.Env.Look(style.Environment.Value);
            Put(b, vs, fs, "u_env_look", MemoryMarshal.Cast<Vector4, float>(MemoryMarshal.CreateReadOnlySpan(ref look, 1)));
            Matrix4x4.Invert(viewProj, out var inverse);
            Put(b, vs, fs, "u_inverse", MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref inverse, 1)));
            Put(b, vs, fs, "u_hdr", stackalloc float[] { style.Hdr ? 1 : 0 });
            Put(b, vs, fs, "u_tone", stackalloc float[] { style.Tone == ToneMapping.AcesFilmic ? 1 : 0 });
            Put(b, vs, fs, "u_exposure", stackalloc float[] { style.Exposure });
            Span<Vector3> strip = stackalloc Vector3[] { new(-1, -1, 0), new(1, -1, 0), new(-1, 1, 0), new(1, 1, 0) };
            var corners = Push(MemoryMarshal.AsBytes(strip));
            var start = _textureCount;
            foreach (var _ in b.T.Textures)
                AddTexture(_env.Levels, _envSampler);
            envAt = _draws.Count;
            _draws.Add(new DrawCall
            {
                Program = b, Map = -1, Kind = 2, Blend = true, Cull = MTLCullMode.None, VsOffset = vsAt, FsOffset = fsAt, JointsOffset = noJoints,
                TexStart = start, TexCount = _textureCount - start, Corners = corners,
            });
        }

        var firstOpaque = -1;
        (_blendedFrom, _glassDrawn) = (0, false);
        for (var v = 0; v < views; v++)
        {
            if (v == opaqueView + 1)
                _blendedFrom = _draws.Count;
            if (v == mirrorViews && envAt >= 0 && mirrorViews > 0)
            {
                var env = _draws[envAt];
                _draws.RemoveAt(envAt);
                env.Kind = 6;
                _draws.Add(env);
            }
            if (v == opaqueView)
                firstOpaque = _draws.Count;
            for (var o = 0; o < count; o++)
                // Snow and rain are never picked: a tap goes through them.
                if ((list[v].Pick is not (1 or 2) || items[o].Key != Particles3D.Key) && !(list[v].Pick == 3 && items[o].Blob))
                    Surfaces(queue, t, items[o], list[v], v, style, slots, imageSize, casting, w, h);
            FinishIndividual();
            // The view's instanced draws read their objects' rows.
            foreach (var (d, rows) in _groups.Values)
                FinishRows(d, rows, separate: false);
            _groups.Clear();
            _lastRows = null;
            // The depth pre-pass: the view's opaque surfaces again, before them, depth only (the same uniforms and rows).
            if (Prepass && v == opaqueView && firstOpaque >= 0)
            {
                var end = _draws.Count;
                _depthDraws.Clear();
                for (var k = firstOpaque; k < end; k++)
                    if (_draws[k] is { Kind: 0, Blend: false, Cut: false } d)
                    {
                        d.Kind = 7;
                        _depthDraws.Add(d);
                    }
                _draws.InsertRange(firstOpaque, _depthDraws);
            }
        }

        // The floor showing the shadows, over what is drawn, under nothing that stands on it.
        if (casting > 0 && shadows.Ground > 0 && Ready(GroundOf(grid)).Error == null)
        {
            var g = GroundOf(grid);
            var vsAt = Push((int)g.T.Blocks[Glsl3D.VsBlock].Size);
            var fsAt = Push((int)g.T.Blocks[Glsl3D.FsBlock].Size);
            var vs = _staging.AsSpan((int)vsAt, (int)g.T.Blocks[Glsl3D.VsBlock].Size);
            var fs = _staging.AsSpan((int)fsAt, (int)g.T.Blocks[Glsl3D.FsBlock].Size);
            Put(vs, fs, g.ViewProj, viewProj);
            var toWorld = shadows.GroundToWorld;
            Put(g, vs, fs, "u_ground_to_world", MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref toWorld, 1)));
            var darkness = shadows.Ground;
            Put(g, vs, fs, "u_ground", MemoryMarshal.CreateReadOnlySpan(ref darkness, 1));
            ShadowValues(g, vs, fs, shadows, casting);
            // GL's fan 0 1 2 3 as a strip.
            var q = shadows.GroundQuad;
            Span<Vector3> strip = stackalloc Vector3[] { q[0], q[1], q[3], q[2] };
            var corners = Push(MemoryMarshal.AsBytes(strip));
            var start = _textureCount;
            foreach (var x in g.T.Textures)
            {
                var k = x.Name == "u_shadow1" ? 1 : 0;
                AddTexture(k < casting ? t.ShadowMaps[k].Map : _blankDepth, _shadowSampler);
            }
            _draws.Add(new DrawCall
            {
                Program = g, Map = -1, Kind = 2, Blend = true, Cull = MTLCullMode.None, VsOffset = vsAt, FsOffset = fsAt, JointsOffset = noJoints,
                TexStart = start, TexCount = _textureCount - start, Corners = corners,
            });
        }
        // Blob shadows, as the floor: over what is drawn, under nothing that stands on them.
        if (style.Blobs is { Corners: > 0 } blobs && Ready(Blob()).Error == null)
        {
            var g = _blob;
            var vsAt = Push((int)g.T.Blocks[Glsl3D.VsBlock].Size);
            var fsAt = Push((int)g.T.Blocks[Glsl3D.FsBlock].Size);
            var vs = _staging.AsSpan((int)vsAt, (int)g.T.Blocks[Glsl3D.VsBlock].Size);
            var fs = _staging.AsSpan((int)fsAt, (int)g.T.Blocks[Glsl3D.FsBlock].Size);
            Put(vs, fs, g.ViewProj, viewProj);
            var toWorld = blobs.GroundToWorld;
            Put(g, vs, fs, "u_ground_to_world", MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref toWorld, 1)));
            var z = blobs.Z;
            Put(g, vs, fs, "u_blob_z", MemoryMarshal.CreateReadOnlySpan(ref z, 1));
            var corners = Push(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(blobs.Strip)));
            _draws.Add(new DrawCall
            {
                Program = g, Map = -1, Kind = 2, Blend = true, Cull = MTLCullMode.None, VsOffset = vsAt, FsOffset = fsAt, JointsOffset = noJoints,
                TexStart = _textureCount, TexCount = 0, Corners = corners, Count = (uint)blobs.Corners,
            });
        }

        _postDraws.Clear();
        if (t.Hdr)
            PostPasses(t, _post, style, viewProj, w, h);
        Record(queue, t, casters, casting, drawMaps, w, h, picking);
        if (picking != null)
            t.Pending = picking;
    }

    /// <summary>A pass after the scene: its uniforms written by <paramref name="values"/>, its textures by name (none matching: blank).</summary>
    void Post(Program p, bool level, MTLRenderPassDescriptor pass, int w, int h, Action<Program, Span<byte>, Span<byte>> values,
        string n0, IMTLTexture v0, string n1 = null, IMTLTexture v1 = null, string n2 = null, IMTLTexture v2 = null, string n3 = null, IMTLTexture v3 = null,
        string n4 = null, IMTLTexture v4 = null, string n5 = null, IMTLTexture v5 = null,
        IMTLTexture depth = null, IMTLTexture previous = null, IMTLTexture input = null, IMTLTexture focused = null)
    {
        var vsSize = (int)p.T.Blocks[Glsl3D.VsBlock].Size;
        var fsSize = (int)p.T.Blocks[Glsl3D.FsBlock].Size;
        var vsAt = Push(vsSize);
        var fsAt = Push(fsSize);
        values?.Invoke(p, _staging.AsSpan((int)vsAt, vsSize), _staging.AsSpan((int)fsAt, fsSize));
        var start = _textureCount;
        foreach (var x in p.T.Textures)
        {
            var texture = x.Name == n0 ? v0 : x.Name == n1 ? v1 : x.Name == n2 ? v2 : x.Name == n3 ? v3 : x.Name == n4 ? v4 : x.Name == n5 ? v5 :
                x.Name switch
                {
                    "u_dof_depth" => depth,
                    "u_previous" => previous,
                    "u_input" => input,
                    "u_dofed" => focused,
                    _ => null
                };
            AddTexture(texture ?? _white, _childSampler);
        }
        _postDraws.Add(new PostDraw { Program = p, Level = level, Pass = pass, W = w, H = h, VsOffset = vsAt, FsOffset = fsAt, TexStart = start, TexCount = _textureCount - start });
    }

    static void Put(Program p, Span<byte> vs, Span<byte> fs, string name, float x, float y = float.NaN)
    {
        Span<float> v = stackalloc float[] { x, y };
        Put(p, vs, fs, name, float.IsNaN(y) ? v[..1] : v);
    }

    // A failed post shader falls back to the normal final pass and stays cached.
    readonly List<(string Source, bool Intermediate, Program Program)> _postStages = new();
    Program _gather, _focused;

    Program PostStage(string source, bool intermediate)
    {
        for (int i = 0; i < _postStages.Count; i++)
        {
            var entry = _postStages[i];
            if (entry.Source != source || entry.Intermediate != intermediate) continue;
            _postStages.RemoveAt(i);
            _postStages.Add(entry);
            return entry.Program;
        }
        Program program = null;
        try
        {
            var fs = Programs3D.PostFragment(source, intermediate, new List<Decl>());
            program = Build(Programs3D.PostVs, fs, false, intermediate ? 2 : 3);
        }
        catch (Exception error)
        {
            Super.Log($"[SkiaModel3D] Metal post shader: {error.Message}");
        }
        if (_postStages.Count >= 32) _postStages.RemoveAt(0);
        _postStages.Add((source, intermediate, program));
        return program;
    }

    static void PostInputs(Program p, Span<byte> vs, Span<byte> fs, ShaderInputs shaders,
        int width, int height, Matrix4x4 inverse, bool motion, DepthOfField? lens)
    {
        Put(p, vs, fs, "iResolution", width, height);
        Put(p, vs, fs, "iImageResolution", width, height);
        if (shaders != null)
        {
            Put(p, vs, fs, "iTime", shaders.Time);
            foreach (var (name, values) in shaders.Uniforms)
                if (Array.IndexOf(Standard, name) < 0) Put(p, vs, fs, name, values);
        }
        Put(p, vs, fs, "u_dof_inverse", MemoryMarshal.CreateReadOnlySpan(ref inverse.M11, 16));
        Put(p, vs, fs, "u_dof_ba", motion ? 1 : 0);
        Put(p, vs, fs, "u_dof_on", lens.HasValue ? 1 : 0);
        if (lens is { } d)
        {
            var v = Vector4.Max(Vector4.Zero, new Vector4(d.FocusDistance, d.FocusRange, d.Aperture, d.MaxBlur));
            Put(p, vs, fs, "u_dof", MemoryMarshal.CreateReadOnlySpan(ref v.X, 4));
        }
    }

    // Encode the intermediate passes before the final color conversion.
    Program RunPost(MtlTarget t, PostChain3D chain, ref DepthOfField? lens, ShaderInputs shaders,
        Matrix4x4 inverse, out IMTLTexture previous, out IMTLTexture input)
    {
        previous = input = t.Scene;
        if (!ReferenceEquals(t.Route, chain))
        {
            // Start all compiles before waiting. Uniform edits keep the same route.
            t.Route = chain;
            t.Stages = chain == null ? null : new Program[chain.Passes.Length];
            for (int i = 0; i < (t.Stages?.Length ?? 0); i++)
                t.Stages[i] = PostStage(chain.Passes[i].Shader, i < chain.Slots.Length);
        }
        if (lens.HasValue)
        {
            if (Ready(Gather()).Error != null) lens = null;
            else
            {
                var level = t.Gather;
                var focus = lens;
                Post(_gather, true, level.Pass, level.W, level.H, (p, vs, fs) =>
                    PostInputs(p, vs, fs, shaders, level.W, level.H, inverse, t.Motion, focus),
                    "u_scene", t.Scene, depth: t.Second);
            }
        }
        if (chain != null)
        {
            for (var i = 0; i < chain.Passes.Length; i++)
            {
                bool intermediate = i < chain.Slots.Length;
                var stage = t.Stages[i];
                if (stage == null || Ready(stage).Error != null) break;
                input = chain.Inputs[i] < 0 ? t.Scene : t.Extra[chain.Inputs[i]].Texture;
                if (!intermediate) return stage;
                var level = t.Extra[chain.Slots[i]];
                var focus = lens;
                Post(stage, true, level.Pass, level.W, level.H, (p, vs, fs) =>
                    PostInputs(p, vs, fs, shaders, level.W, level.H, inverse, t.Motion, focus),
                    "u_scene", t.Scene, depth: t.Second, previous: previous, input: input);
                previous = level.Texture;
            }
        }
        if (!lens.HasValue) return null;
        return Ready(Focused()).Error == null ? _focused : null;
    }

    /// <summary>
    /// After the scene (as GL's PostPasses): motion blur along the velocity image, the glow's chain down and back up,
    /// then the scene plus its glow, tone mapped, into the control's image.
    /// </summary>
    void PostPasses(MtlTarget t, Program[] programs, in RenderStyle style, in Matrix4x4 viewProj, int w, int h)
    {
        var (down, up, last, tiles, near, gather) = (programs[0], programs[1], programs[2], programs[3], programs[4], programs[5]);
        var blurred = style.MotionBlur != null && t.Motion;
        if (blurred)
        {
            var mb = style.MotionBlur.Value;
            var shutter = Math.Clamp(mb.Shutter, 0, 2);
            const int tile = Renderer3D.BlurTile, block = Renderer3D.BlurBlock;
            // The largest move in each block, then in each tile, then in each tile's neighbourhood.
            Post(tiles, true, t.Blocks.Pass, t.Blocks.W, t.Blocks.H, (p, vs, fs) =>
            {
                Put(p, vs, fs, "u_scale", w * shutter, h * shutter);
                Put(p, vs, fs, "u_size", w, h);
                Put(p, vs, fs, "u_tile", block);
                Put(p, vs, fs, "u_step", 2);
                Put(p, vs, fs, "u_max", tile);
            }, "u_velocity", t.Second);
            var blocks = t.Blocks;
            Post(tiles, true, t.Tiles.Pass, t.Tiles.W, t.Tiles.H, (p, vs, fs) =>
            {
                Put(p, vs, fs, "u_scale", 1, 1);
                Put(p, vs, fs, "u_size", blocks.W, blocks.H);
                Put(p, vs, fs, "u_tile", tile / block);
                Put(p, vs, fs, "u_step", 1);
                Put(p, vs, fs, "u_max", tile);
            }, "u_velocity", t.Blocks.Texture);
            Post(near, true, t.Near.Pass, t.Near.W, t.Near.H, null, "u_tiles", t.Tiles.Texture);
            Post(gather, true, t.Blurred.Pass, t.Blurred.W, t.Blurred.H, (p, vs, fs) =>
            {
                Put(p, vs, fs, "u_shutter", shutter);
                Put(p, vs, fs, "u_samples", Math.Clamp(mb.Samples, 2, 32));
                Put(p, vs, fs, "u_size", w, h);
            }, "u_scene", t.Scene, "u_velocity", t.Second, "u_near", t.Near.Texture);
        }
        // Ambient occlusion from the depth in the second target (.ba after the velocity), then blurred with the depth
        // kept apart: along the rows into AoBlurred, then along its columns back into AoRaw.
        var ao = style.AmbientOcclusion != null && t.Ao && _ao != null;
        if (ao)
        {
            var reach = MathF.Max(style.AoRadius, 1e-6f);
            var intensity = MathF.Max(style.AmbientOcclusion.Value.Intensity, 0);
            var ba = t.Motion ? 1 : 0;
            Matrix4x4.Invert(viewProj, out var inverse);
            Post(_ao[0], true, t.AoRaw.Pass, t.AoRaw.W, t.AoRaw.H, (p, vs, fs) =>
            {
                Put(p, vs, fs, "u_inverse", MemoryMarshal.CreateReadOnlySpan(ref inverse.M11, 16));
                Put(p, vs, fs, "u_radius", reach);
                Put(p, vs, fs, "u_intensity", intensity);
                Put(p, vs, fs, "u_ba", ba);
            }, "u_depth", t.Second);
            Post(_ao[1], true, t.AoBlurred.Pass, t.AoBlurred.W, t.AoBlurred.H, (p, vs, fs) =>
            {
                Put(p, vs, fs, "u_apart", reach * 0.5f);
                Put(p, vs, fs, "u_dir", 1, 0);
            }, "u_ao", t.AoRaw.Texture);
            Post(_ao[1], true, t.AoRaw.Pass, t.AoRaw.W, t.AoRaw.H, (p, vs, fs) =>
            {
                Put(p, vs, fs, "u_apart", reach * 0.5f);
                Put(p, vs, fs, "u_dir", 0, 1);
            }, "u_ao", t.AoBlurred.Texture);
        }
        // Light shafts: the sun's light along each ray toward it at a quarter of the size, then smoothed along the ray.
        var rays = style.LightShafts is { } ls && t.Shafts && _shafts != null ? Add3d.Shafts.Of(ls, style.Shaders.Lights, style.LightsToWorld, viewProj) : default;
        if (rays.Seen)
        {
            var (ba, aspect) = (t.Motion ? 1 : 0, w / (float)Math.Max(h, 1));
            foreach (var (into, from, index) in new[] { (t.ShaftsRaw, t.Second, 0), (t.ShaftsSmooth, t.ShaftsRaw.Texture, 1) })
                Post(_shafts, true, into.Pass, into.W, into.H, (p, vs, fs) =>
                {
                    Put(p, vs, fs, "u_ba", ba);
                    Put(p, vs, fs, "u_sun", rays.Sun.X, rays.Sun.Y);
                    Put(p, vs, fs, "u_disc", rays.Disc);
                    Put(p, vs, fs, "u_aspect", aspect);
                    Put(p, vs, fs, "u_length", rays.Length);
                    Put(p, vs, fs, "u_pass", index);
                }, "u_depth", t.Second, "u_src", from);
        }
        // The glow reads the scene as drawn.
        var bloom = style.Bloom ?? default;
        var n = style.Bloom != null ? t.Down.Length : 0;
        var radius = Math.Clamp(bloom.Radius, 0, 1);
        float Factor(int i) => Renderer3D.BloomFactors[i] + (1.2f - 2 * Renderer3D.BloomFactors[i]) * radius;
        if (n >= 2)
        {
            for (var i = 0; i < n; i++)
            {
                var (from, fw, fh) = i == 0 ? (t.Scene, w, h) : (t.Down[i - 1].Texture, t.Down[i - 1].W, t.Down[i - 1].H);
                var threshold = i == 0 ? MathF.Max(bloom.Threshold, 0) : -1;
                Post(down, true, t.Down[i].Pass, t.Down[i].W, t.Down[i].H, (p, vs, fs) =>
                {
                    Put(p, vs, fs, "u_texel", 1f / fw, 1f / fh);
                    Put(p, vs, fs, "u_threshold", threshold);
                }, "u_src", from);
            }
            for (var i = n - 2; i >= 0; i--)
            {
                // The smallest level's own bright parts, or the glow gathered below this level.
                var (from, gain) = i == n - 2 ? (t.Down[n - 1], Factor(n - 1)) : (t.Up[i + 1], 1f);
                var levelGain = Factor(i);
                Post(up, true, t.Up[i].Pass, t.Up[i].W, t.Up[i].H, (p, vs, fs) =>
                {
                    Put(p, vs, fs, "u_texel", 1f / from.W, 1f / from.H);
                    Put(p, vs, fs, "u_small_gain", gain);
                    Put(p, vs, fs, "u_level_gain", levelGain);
                }, "u_small", from.Texture, "u_level", t.Down[i].Texture);
            }
        }
        // A control too small for the chain shows the scene alone.
        var glow = n >= 2 && t.Up.Length > 0;
        var strength = glow ? MathF.Max(bloom.Strength, 0) : 0;
        var tone = style.Tone == ToneMapping.AcesFilmic ? 1 : 0;
        var exposure = style.Exposure;
        // Smoothing asked but the scene drawn single sampled: FXAA in the last pass.
        var aa = style.Samples > 1 && t.Samples <= 1 ? 1 : 0;
        var lens = style.DepthOfField;
        var shaders = style.Shaders;
        var worldFromClip = Matrix4x4.Identity;
        IMTLTexture previous = null, input = null;
        Program final = null;
        if ((lens.HasValue || style.PostChain != null) && Matrix4x4.Invert(viewProj, out worldFromClip))
            final = RunPost(t, style.PostChain, ref lens, shaders, worldFromClip, out previous, out input);
        Post(final ?? last, false, t.Output, w, h, (p, vs, fs) =>
        {
            if (final != null) PostInputs(p, vs, fs, shaders, w, h, worldFromClip, t.Motion, lens);
            Put(p, vs, fs, "u_strength", strength);
            Put(p, vs, fs, "u_tone", tone);
            Put(p, vs, fs, "u_exposure", exposure);
            Put(p, vs, fs, "u_blur", blurred ? 1 : 0);
            Put(p, vs, fs, "u_aa", aa);
            Put(p, vs, fs, "u_ao_on", !ao ? 0 : AoShow ? 2 : 1);
            Put(p, vs, fs, "u_shafts_on", !rays.Seen ? 0 : ShaftsShow ? 2 : 1);
            var color = rays.Color;
            Put(p, vs, fs, "u_shafts_color", MemoryMarshal.Cast<Vector3, float>(MemoryMarshal.CreateReadOnlySpan(ref color, 1)));
        }, "u_scene", t.Scene, "u_bloom", glow ? t.Up[0].Texture : t.Scene, "u_blurred", blurred ? t.Blurred.Texture : t.Scene, "u_near", blurred ? t.Near.Texture : t.Scene,
            "u_ao", ao ? t.AoRaw.Texture : t.Scene, "u_shafts", rays.Seen ? t.ShaftsSmooth.Texture : t.Scene,
            depth: t.Second, previous: previous, input: input, focused: t.Gather.Texture);
    }

    /// <summary>The surfaces a pick's first pass numbers (u_pick_id = place + 1).</summary>
    List<(int Item, int Node, int Primitive)> _pickSurfaces;
    readonly float[] _pickRead = new float[8];

    static bool Reads(Slots s) => s != null && s.Reads("iMaterialImage");

    /// <summary>The shadow values a program reads in the frame (none: no shadows, as in a shadow map).</summary>
    static void ShadowValues(Program p, Span<byte> vs, Span<byte> fs, Shadows3D shadows, int casting)
    {
        float n = casting;
        Put(p, vs, fs, "u_shadow_count", MemoryMarshal.CreateReadOnlySpan(ref n, 1));
        if (casting == 0)
            return;
        Span<float> vp = stackalloc float[16 * Shadows3D.MaxCasters];
        Span<float> light = stackalloc float[Shadows3D.MaxCasters];
        Span<float> bias = stackalloc float[Shadows3D.MaxCasters];
        for (var k = 0; k < casting; k++)
        {
            var m = shadows.Casters[k].ViewProj;
            MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref m, 1)).CopyTo(vp.Slice(16 * k));
            light[k] = shadows.Casters[k].Light;
            bias[k] = shadows.Casters[k].Bias;
        }
        Put(p, vs, fs, "u_shadow_vp", vp.Slice(0, 16 * casting));
        Put(p, vs, fs, "u_shadow_light", light.Slice(0, casting));
        Put(p, vs, fs, "u_shadow_bias", bias.Slice(0, casting));
        var soft = shadows.Soft;
        Put(p, vs, fs, "u_shadow_soft", MemoryMarshal.CreateReadOnlySpan(ref soft, 1));
    }

    /// <summary>What a program reads for one view (GL's glUseProgram), made once per program and view of the frame.</summary>
    void Template(Program p, in View view, int index, in RenderStyle style, Vector2 imageSize, int w, int h, int casting)
    {
        var run = _run * 16 + index;
        if (p.TemplateRun == run)
            return;
        p.TemplateRun = run;
        var vsSize = (int)p.T.Blocks[Glsl3D.VsBlock].Size;
        var fsSize = (int)p.T.Blocks[Glsl3D.FsBlock].Size;
        if (p.TemplateVs?.Length != vsSize)
            p.TemplateVs = new byte[vsSize];
        if (p.TemplateFs?.Length != fsSize)
            p.TemplateFs = new byte[fsSize];
        var drawSize = (int)p.T.Blocks[Glsl3D.Draw].Size;
        if (p.TemplateDraw?.Length != drawSize)
            p.TemplateDraw = new byte[drawSize];
        Span<byte> vs = p.TemplateVs, fs = p.TemplateFs;
        vs.Clear();
        fs.Clear();
        p.TemplateDraw.AsSpan().Clear();
        Put(vs, fs, p.Pick, view.Pick);
        Put(vs, fs, p.OutlinePass, view.Outline ? 1 : 0);
        Put(vs, fs, p.Outline, view.Outline ? style.Outline : 0);
        Put(vs, fs, p.ViewProj, view.ViewProj);
        if (view.Glass)
            Put(vs, fs, p.TransmitVp, view.ViewProj);
        void Set(string name, ReadOnlySpan<float> values) => Put(p.TemplateVs, p.TemplateFs, p.TemplateDraw, p.Find(name), values);
        var light = Shadows3D.OwnLight;
        Set("u_light", MemoryMarshal.Cast<Vector3, float>(MemoryMarshal.CreateReadOnlySpan(ref light, 1)));
        // The camera's eye in every view, shadow maps included (as on GL).
        var eye = view.Mirror != null ? Renderer3D.Eye(view.ViewProj) : _eye;
        Set("u_eye", MemoryMarshal.Cast<Vector4, float>(MemoryMarshal.CreateReadOnlySpan(ref eye, 1)));
        if (view.Mirror is { } mirror)
        {
            var plane = mirror.Plane;
            Set("u_mirror", MemoryMarshal.Cast<Vector4, float>(MemoryMarshal.CreateReadOnlySpan(ref plane, 1)));
            var fade = mirror.Fade;
            Set("u_mirror_fade", MemoryMarshal.Cast<Vector2, float>(MemoryMarshal.CreateReadOnlySpan(ref fade, 1)));
        }
        Set("u_look", stackalloc float[] { (int)style.Look });
        Set("u_tone", stackalloc float[] { style.Tone == ToneMapping.AcesFilmic ? 1 : 0 });
        Set("u_exposure", stackalloc float[] { style.Exposure });
        var fog = style.Fog;
        var c = fog.Color;
        var color = c == null ? Vector3.Zero : new Vector3(MathF.Pow(c.Red, 2.2f), MathF.Pow(c.Green, 2.2f), MathF.Pow(c.Blue, 2.2f));
        Set("u_fog", stackalloc float[] { (int)fog.Kind });
        Set("u_fog_color", MemoryMarshal.Cast<Vector3, float>(MemoryMarshal.CreateReadOnlySpan(ref color, 1)));
        if (fog.Kind == FogKind.Linear)
            Set("u_fog_range", stackalloc float[] { fog.Near, fog.Far });
        else
            Set("u_fog_range", stackalloc float[] { fog.Density, 0 });
        Set("u_viewport", stackalloc float[] { w, h });
        var outlineColor = style.OutlineColor;
        Set("u_outline_color", MemoryMarshal.Cast<Vector4, float>(MemoryMarshal.CreateReadOnlySpan(ref outlineColor, 1)));
        var shaders = style.Shaders;
        if (shaders != null)
        {
            Set("u_shader_size", stackalloc float[] { shaders.Size.X, shaders.Size.Y });
            Set("iTime", stackalloc float[] { shaders.Time });
            Set("iResolution", stackalloc float[] { shaders.Size.X, shaders.Size.Y });
            Set("iImageResolution", stackalloc float[] { imageSize.X, imageSize.Y });
            Set("iOffset", stackalloc float[] { 0, 0 });
            // An environment lights from all around in place of the lights' sky.
            foreach (var (name, values) in shaders.Uniforms)
                if (Array.IndexOf(Standard, name) < 0 && !(style.Env != null && name is "iSkyTop" or "iSkyBottom"))
                    Set(name, values);
        }
        // With bloom: light out as it is (linear, brighter than white kept), the last pass tone maps it.
        Set("u_hdr", stackalloc float[] { style.Hdr ? 1 : 0 });
        if (style.Env is { } env)
        {
            Set("u_env_on", stackalloc float[] { 1 });
            Set("u_env_sh", env.Sh);
            var look = env.Look(style.Environment.Value);
            Set("u_env_look", MemoryMarshal.Cast<Vector4, float>(MemoryMarshal.CreateReadOnlySpan(ref look, 1)));
        }
        ShadowValues(p, vs, fs, style.Shadows, view.Pick == 0 ? casting : 0);
    }

    void FinishRows(int draw, List<float> rows, bool separate)
    {
        ref var call = ref CollectionsMarshal.AsSpan(_draws)[draw];
        call.Instances = Push(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(rows)));
        call.Copies = (uint)(rows.Count / (InstanceStride / 4));
        call.SeparateDraws = separate;
        rows.Clear();
        _rowLists.Push(rows);
    }

    // Individual objects keep their draw order and one Metal call per object. Only
    // consecutive compatible surfaces share the material, textures and uniform blocks.
    void FinishIndividual()
    {
        if (_individualDraw < 0)
            return;
        FinishRows(_individualDraw, _lastRows, separate: true);
        _lastRows = null;
        _individualDraw = -1;
    }

    /// <summary>The last surface's program: a crowd asks for the same one surface after surface.</summary>
    Slots _lastSlots;
    Program _lastProgram;

    /// <summary>The surfaces of one object in one view: their uniforms, textures and draws.</summary>
    void Surfaces(IMTLCommandQueue queue, MtlTarget t, in RenderItem item, in View view, int index, in RenderStyle style, Slots slots,
        Vector2 imageSize, int casting, int w, int h)
    {
        if (item.LeftOut)
            return;
        var scene = item.Scene;
        var gpu = Model(scene);
        var nodes = scene.Nodes;
        var shaders = style.Shaders;
        // Surfaces outside the view's frustum (the camera's, a light's for a shadow map) are not drawn.
        // One frustum per pass, not per object (its planes are normalized).
        if (!_frustumMade || _frustumOf != view.ViewProj)
            (_frustum, _frustumOf, _frustumMade) = (new Frustum3D(view.ViewProj), view.ViewProj, true);
        ref readonly var frustum = ref _frustum;
        var kept = Frustum3D.Kept(item, slots);
        for (var i = 0; i < nodes.Length; i++)
        {
            var node = nodes[i];
            if (node.Mesh < 0 || node.Mesh >= gpu.Offsets.Length || item.Hidden[i] || view.Outline && !style.Outlines(item.Key, i))
                continue;
            var skinned = node.Skin >= 0 && node.Skin < scene.Skins.Length;
            var primitives = scene.Meshes[node.Mesh];
            // A skinned mesh is placed by its joints only (glTF ignores its node's transform); the object's place is in
            // the joints' world matrices.
            var model = skinned ? Matrix4x4.Identity : item.Pose[i];
            var joints = uint.MaxValue;
            for (var k = 0; k < primitives.Length; k++)
            {
                var p = primitives[k];
                var materialIndex = p.Material;
                var material = materialIndex >= 0 && materialIndex < scene.Materials.Length ? scene.Materials[materialIndex] : null;
                var changed = item.Materials != null && materialIndex >= 0 && materialIndex < item.Materials.Length ? item.Materials[materialIndex] : default;
                var keyed = Ready3D.KeyOf(scene, material, changed, skinned && p.Joints.Length > 0, p, slots, view.Map < 0 && view.Pick == 0, view.Glass,
                    out var cut, out var finish, out var glass);
                if (!ReferenceEquals(keyed, _lastSlots))
                {
                    _lastSlots = keyed;
                    _lastProgram = Get(keyed, _mirrorScene);
                    if (_lastProgram.Error != null)
                        _lastProgram = Get(Fallback(keyed), _mirrorScene);
                }

                var program = _lastProgram;
                // Thin glass is drawn with the blended surfaces in every view.
                var trans = Finish3D.GlassOf(material, changed);
                var blend = (material?.Blend ?? false) || program.Blend || trans.X > 0;
                if (changed.Hidden || blend != view.Blend)
                    continue;
                if (!kept && !frustum.MayShow(item, i, p, view.Map >= 0))
                    continue;
                var color = changed.HasColor ? changed.Color : material?.Color ?? new Vector4(0.8f, 0.8f, 0.8f, 1);
                var level = view.Pick is 1 or 2 || skinned ? 0 : Lod3D.Of(item, i, p, k, _frameVp, _frameW, _frameH, view.Map >= 0 ? style.Shadows.Casters[view.Map].Bias : 0);
                if (level > 0 && LodOf(gpu, node.Mesh, k, p) == null)
                    level = 0;
                // Both Auto and Individual can read transforms and colors from the instance stream.
                // Keep the full uniform path for non-affine transforms in Individual mode.
                var instanced = !NoInstancing && !skinned && p.TargetCount == 0 && !blend && view.Pick is 0 or 3 && program.T.Instances;
                if (style.DisableAutoInstance && (model.M14 != 0 || model.M24 != 0 || model.M34 != 0 || model.M44 != 1 || item.Field.M44 != 1))
                    instanced = false;
                if (item.Batch != null)
                {
                    if (view.Pick is 1 or 2) continue;
                    if (!program.T.Instances)
                        throw new NotSupportedException("InstancedMesh3D requires an instancing-capable shader translator.");
                    instanced = true;
                    model = item.Batch.Parameters;
                }
                else if (instanced)
                {
                    ref readonly var f = ref item.Field;
                    var rough = changed.HasRoughness ? changed.Roughness : float.NaN;
                    var keyColor = program.ReadsMaterialImage ? color : default;
                    // Copies of one model come in a row: the group of the surface before, compared field by field
                    // without building a key (a large struct a frame would build and compare once per object per pass).
                    // A different draw between two matching surfaces breaks an individual run.
                    if (_lastRows != null && (_individualDraw < 0 || _individualDraw == _draws.Count - 1)
                        && SameAsLast(program, gpu, node.Mesh, k, level, cut, rough, finish, changed.Image, keyColor, item.Mouse, f))
                    {
                        Row(_lastRows, model, color, f, BeforeOf(style, view, item, i, model, false));
                        continue;
                    }
                    var key = new InstanceKey(program, gpu, node.Mesh, k, level, cut, rough, finish, changed.Image, keyColor, item.Mouse,
                        new Matrix4x4(f.M11, f.M12, f.M13, f.M14, f.M21, f.M22, f.M23, f.M24, f.M31, f.M32, f.M33, f.M34, 0, 0, 0, 0));
                    if (style.DisableAutoInstance)
                        FinishIndividual();
                    else if (_groups.TryGetValue(key, out var group))
                    {
                        (_lastKey, _lastRows, _lastField) = (key, group.Rows, f);
                        Row(group.Rows, model, color, f, BeforeOf(style, view, item, i, model, false));
                        continue;
                    }
                    var rows = _rowLists.Count > 0 ? _rowLists.Pop() : new List<float>();
                    Row(rows, model, color, f, BeforeOf(style, view, item, i, model, false));
                    if (style.DisableAutoInstance)
                        _individualDraw = _draws.Count;
                    else
                        _groups[key] = (_draws.Count, rows);
                    (_lastKey, _lastRows, _lastField) = (key, rows, f);
                }
                if (joints == uint.MaxValue)
                {
                    joints = 0;
                    if (skinned)
                    {
                        // Only the skin's joints, made in place: glTF's joint indices stay below the skin's count,
                        // so the rest of the bound range is never read.
                        scene.OverJoints(node.Skin, MaxJoints);
                        var n = Math.Min(scene.Skins[node.Skin].Joints.Length, MaxJoints);
                        var at = Reserve(n * 64);
                        scene.JointMatrices(node.Skin, item.Pose, MemoryMarshal.Cast<byte, Matrix4x4>(_staging.AsSpan(at, n * 64)));
                        joints = (uint)at;
                    }
                }
                Template(program, view, index, style, imageSize, w, h, casting);
                // The pass's stage blocks once per program, each surface its draw block (a program whose surfaces
                // write a stage block, a surface with a finish, glass or animated shapes, whose values are in a stage block: its own copy of them).
                uint vsAt, fsAt;
                if (program.SurfaceInStages || finish != default || glass || p.TargetCount > 0)
                {
                    vsAt = Push(program.TemplateVs);
                    fsAt = Push(program.TemplateFs);
                }
                else
                {
                    if (program.TemplatePushed != program.TemplateRun)
                    {
                        program.TemplatePushed = program.TemplateRun;
                        program.TemplateVsAt = Push(program.TemplateVs);
                        program.TemplateFsAt = Push(program.TemplateFs);
                    }
                    vsAt = program.TemplateVsAt;
                    fsAt = program.TemplateFsAt;
                }
                var drawSize = program.TemplateDraw.Length;
                var drawAt = drawSize > 0 ? Push(program.TemplateDraw) : 0;
                var vs = _staging.AsSpan((int)vsAt, program.TemplateVs.Length);
                var fs = _staging.AsSpan((int)fsAt, program.TemplateFs.Length);
                var dr = _staging.AsSpan((int)drawAt, drawSize);

                // An image put on the material from code, else the file's own.
                var image = changed.Image?.Pixels ?? (material != null && material.Texture >= 0 && material.Texture < scene.Images.Length ? scene.Images[material.Texture] : null);
                var texture = changed.Image != null ? ImageTexture(changed.Image.Pixels)
                    : material != null && material.Texture >= 0 && material.Texture < gpu.Textures.Length ? gpu.Textures[material.Texture] : null;
                IMTLTexture MapOf(int imageIndex) => material != null && imageIndex >= 0 && imageIndex < gpu.Textures.Length ? gpu.Textures[imageIndex] : null;
                var normalMap = MapOf(material?.NormalMap ?? -1);
                var mrMap = MapOf(material?.MetalRoughMap ?? -1);
                var emissiveMap = MapOf(material?.EmissiveMap ?? -1);
                var occlusionMap = MapOf(material?.OcclusionMap ?? -1);
                var maps = view.Pick == 0 ? (normalMap != null ? 1 : 0) | (mrMap != null ? 2 : 0) | (emissiveMap != null ? 4 : 0) | (occlusionMap != null ? 8 : 0) | (material is { Unlit: true } ? 16 : 0) | (program.OwnStreams && p.NormalMetalUvs != null ? 32 : 0) : 0;
                Put(vs, fs, dr, program.Model, model);
                Put(vs, fs, dr, program.Color, color);
                Put(vs, fs, dr, program.Rough, changed.HasRoughness ? changed.Roughness : material?.Roughness ?? 1);
                Put(vs, fs, dr, program.Cut, cut);
                Put(vs, fs, dr, program.Maps, maps);
                Put(vs, fs, dr, program.NormalScale, material?.NormalScale ?? 1);
                Put(vs, fs, dr, program.Metal, material?.Metallic ?? 0);
                if (finish != default)
                {
                    Put(vs, fs, dr, program.Coat, [finish.X, finish.Y]);
                    Put(vs, fs, dr, program.Aniso, [finish.Z, MathF.Cos(finish.W), MathF.Sin(finish.W)]);
                }

                if (glass)
                {
                    Put(vs, fs, dr, program.Transmission, trans);
                    _glassDrawn = true;
                }

                if (p.TargetCount > 0)
                {
                    var weights = item.Morph == null ? node.Rest.Morph : item.Morph[i];
                    Put(vs, fs, dr, program.MorphCount, p.TargetCount);
                    Put(vs, fs, dr, program.MorphWeights, new ReadOnlySpan<float>(&weights, p.TargetCount));
                }

                Put(vs, fs, dr, program.Emissive, material?.Emissive ?? Vector3.Zero);
                Put(vs, fs, dr, program.Occlusion, material?.OcclusionStrength ?? 1);
                Put(vs, fs, dr, program.Textured, texture != null ? 1 : 0);
                Put(vs, fs, dr, program.Mouse, item.Mouse);
                Put(vs, fs, dr, program.Field, item.Field);
                Put(vs, fs, dr, program.Instanced, instanced ? 1 : 0);
                Put(vs, fs, dr, program.MaterialIndex, materialIndex);
                Put(vs, fs, dr, program.MaterialImageResolution, new Vector4(image?.Width ?? 1, image?.Height ?? 1, 0, 0));
                if (style.SecondOut != 0 && view.Map < 0 && view.Pick == 0)
                {
                    // Where the node was the frame before: its camera, its matrix then (a skinned mesh: the camera's
                    // move only; a new object: where it is now, no blur). Blended surfaces leave the move and depth under them.
                    if (style.Velocity)
                        Put(vs, fs, dr, program.Before, BeforeOf(style, view, item, i, model, skinned));
                    Put(vs, fs, dr, program.Velocity, view.Blend ? 0 : style.SecondOut);
                }

                // The textures the program declares, from what this surface has.
                var start = _textureCount;
                foreach (var x in program.T.Textures)
                    switch (x.Name)
                    {
                        case "u_texture": AddTexture(texture ?? _white, _sampler); break;
                        case "u_normal_map": AddTexture(normalMap ?? _white, _sampler); break;
                        case "u_mr_map": AddTexture(mrMap ?? _white, _sampler); break;
                        case "u_emissive_map": AddTexture(emissiveMap ?? _white, _sampler); break;
                        case "u_occlusion_map": AddTexture(occlusionMap ?? _white, _sampler); break;
                        case "u_env": AddTexture(_env.Levels ?? _white, _envSampler); break;
                        case "u_env_rough": AddTexture(_env.Rough ?? _white, _envSampler); break;
                        case "u_shadow0": AddTexture(view.Map < 0 && view.Pick == 0 && casting > 0 ? t.ShadowMaps[0].Map : _blankDepth, _shadowSampler); break;
                        case "u_shadow1": AddTexture(view.Map < 0 && view.Pick == 0 && casting > 1 ? t.ShadowMaps[1].Map : _blankDepth, _shadowSampler); break;
                        case "u_transmit_map": AddTexture(glass ? t.Behind : _white, glass ? _behindSampler : _sampler); break;
                        case "u_morph_data": AddTexture(gpu.Morph != null && gpu.Morph.TryGetValue(p, out var deltas) ? deltas : _white, _sampler); break;
                        case "iMaterialImage":
                            AddTexture(texture ?? (_colorTextures.TryGetValue(Srgb8(color), out var own) ? own : _white), _childSampler);
                            break;
                        default:
                            IMTLTexture child = null;
                            if (shaders != null)
                                foreach (var (name, img) in shaders.Images)
                                    if (name == x.Name)
                                        child = ImageTexture(img.Pixels);
                            AddTexture(child ?? _white, _childSampler);
                            break;
                    }
                if (view.Pick == 1)
                {
                    _pickSurfaces.Add((item.Key, i, k));
                    Put(vs, fs, dr, program.PickId, (float)_pickSurfaces.Count);
                }
                var picking = view.Pick is 1 or 2;
                var cull = !view.Outline && (material?.DoubleSided ?? false) ? MTLCullMode.None : view.Outline ? MTLCullMode.Front : MTLCullMode.Back;
                _draws.Add(new DrawCall
                {
                    Program = program, Map = view.Map, Kind = view.Map >= 0 ? 1 : picking ? 3 : 0, Cut = cut > 0, Pick = picking ? view.Pick : 0, Blend = blend && !picking, Cull = cull, Mirrored = view.Mirror != null, VsOffset = vsAt, FsOffset = fsAt, DrawOffset = drawAt,
                    JointsOffset = skinned ? joints : 0, TexStart = start, TexCount = _textureCount - start, Model = gpu, Mesh = node.Mesh, Primitive = k, Level = level,
                    Stream = item.Batch?.Stream,
                    Instances = item.Batch == null ? _oneRow : 0, Copies = (uint)(item.Batch?.Count ?? 1),
                });
            }
        }
    }

    /// <summary>
    /// Where a node was the frame before, as the frame's camera sees it: its camera, its matrix then (a skinned mesh: the
    /// camera's move only; a new object: where it is now, no blur). Identity outside the motion-blurred frame.
    /// </summary>
    static Matrix4x4 BeforeOf(in RenderStyle style, in View view, in RenderItem item, int node, in Matrix4x4 model, bool skinned)
    {
        if (!(style.Velocity && view.Map < 0 && view.Pick == 0))
            return Matrix4x4.Identity;
        var camera = style.Before is { } b ? (view.Mirror is { } m ? m.Matrix * b : b) : view.ViewProj;
        return skinned ? camera : item.Before != null && node < item.Before.Length ? Math3D.Multiply(in item.Before[node], in camera) : Math3D.Multiply(in model, in view.ViewProj);
    }

    /// <summary>The surface would join the group of the surface before (<see cref="InstanceKey"/>'s fields, the turn's last row ignored).</summary>
    bool SameAsLast(Program program, GpuModel gpu, int mesh, int primitive, int level, float cut, float rough, Vector4 finish, object image, Vector4 color, Vector4 mouse, in Matrix4x4 f)
    {
        ref readonly var l = ref _lastKey;
        ref readonly var t = ref _lastField;
        return ReferenceEquals(l.Program, program) && ReferenceEquals(l.Model, gpu) && l.Mesh == mesh && l.Primitive == primitive && l.Level == level
            && l.Cut.Equals(cut) && l.Rough.Equals(rough) && l.Finish.Equals(finish) && ReferenceEquals(l.Image, image) && l.Color.Equals(color) && l.Mouse.Equals(mouse)
            && t.M11 == f.M11 && t.M12 == f.M12 && t.M13 == f.M13 && t.M14 == f.M14 && t.M21 == f.M21 && t.M22 == f.M22 && t.M23 == f.M23 && t.M24 == f.M24
            && t.M31 == f.M31 && t.M32 == f.M32 && t.M33 == f.M33 && t.M34 == f.M34;
    }

    /// <summary>An object's row of an instanced draw (<see cref="InstanceStride"/>): the shaders read matrices by columns, so its rows are System.Numerics' columns.</summary>
    static void Row(List<float> rows, in Matrix4x4 m, Vector4 color, in Matrix4x4 field, in Matrix4x4 before)
    {
        Span<float> r = stackalloc float[20]
        {
            m.M11, m.M21, m.M31, m.M41, m.M12, m.M22, m.M32, m.M42, m.M13, m.M23, m.M33, m.M43,
            color.X, color.Y, color.Z, color.W, field.M41, field.M42, field.M43, field.M44,
        };
        rows.AddRange(r);
        rows.AddRange(MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in before), 1)));
    }

    /// <summary>
    /// Encodes the frame into one command buffer and commits it: the shadow maps to draw, the control's frame, then with
    /// <paramref name="picking"/> a pick's two passes, each copied to the target's buffer.
    /// </summary>
    void Record(IMTLCommandQueue queue, MtlTarget t, Caster[] casters, int casting, bool drawMaps, int w, int h, Picking picking)
    {
        // Room past the last bytes for a joints block's whole declared array (it may end shorter).
        var frame = NextFrame(_used + MaxJoints * 64);
        fixed (byte* src = _staging)
            Buffer.MemoryCopy(src, (void*)frame.Buffer.Contents, (long)frame.Buffer.Length, _used);
        frame.Busy = true;
        // ponytail: the command buffer and encoders are new ObjC wrappers each frame (Metal has no reusable ones).
        using var cb = queue.CommandBuffer();
        cb.AddCompletedHandler(done =>
        {
            frame.Busy = false;
            if (picking != null)
            {
                picking.Failed = done.Status == MTLCommandBufferStatus.Error;
                picking.Done = true;
            }
        });
        if (drawMaps)
            for (var k = 0; k < casting; k++)
            {
                using var maps = cb.CreateRenderCommandEncoder(t.ShadowMaps[k].Pass);
                maps.SetViewport(new MTLViewport(0, 0, t.ShadowSize, t.ShadowSize, 0, 1));
                // A shadow map keeps the surfaces' depth a little behind, the sun's by as much as Vulkan's and GL's maps:
                // a step of a 32-bit float is 2^-26 where the sun sees the model, of 16 bits (Vulkan's maps) 2^-16.
                maps.SetDepthBias(casters[k].ViewProj.M34 == 0 && ShadowFormat == MTLPixelFormat.Depth32Float ? 4096 : 4, 1.5f, 0);
                DrawAll(maps, frame, k, 0, 1);
                maps.EndEncoding();
            }
        if (_glassDrawn)
        {
            using (var before = cb.CreateRenderCommandEncoder(t.Before))
            {
                before.SetViewport(new MTLViewport(0, 0, w, h, 0, 1));
                DrawAll(before, frame, -1, 0, t.Samples, t.Kind, 0, _blendedFrom);
                before.EndEncoding();
            }

            // What is behind the glass, with its mipmaps (GL's CopyBehind).
            using var copy = cb.BlitCommandEncoder;
            copy.CopyFromTexture(t.Hdr ? t.Scene : t.Color, 0, 0, new MTLOrigin(0, 0, 0), new MTLSize(w, h, 1), t.Behind, 0, 0, new MTLOrigin(0, 0, 0));
            if (t.Behind.MipmapLevelCount > 1)
                copy.GenerateMipmapsForTexture(t.Behind);
            copy.EndEncoding();
        }

        using var encoder = cb.CreateRenderCommandEncoder(_glassDrawn ? t.After : t.Pass);
        encoder.SetViewport(new MTLViewport(0, 0, w, h, 0, 1));
        DrawAll(encoder, frame, -1, 0, t.Samples, t.Kind, _glassDrawn ? _blendedFrom : 0);
        encoder.EndEncoding();
        // The passes after the scene: each a triangle over its whole level, the last into the control's image.
        foreach (var d in _postDraws)
        {
            var pipeline = Pipeline(d.Program, d.Level ? 4 : 5, 1, false);
            using var post = cb.CreateRenderCommandEncoder(d.Pass);
            if (pipeline != null)
            {
                post.SetViewport(new MTLViewport(0, 0, d.W, d.H, 0, 1));
                post.SetRenderPipelineState(pipeline);
                post.SetVertexBuffer(frame.Buffer, d.VsOffset, (nuint)Glsl3D.MslBuffers[Glsl3D.VsBlock]);
                post.SetVertexBuffer(frame.Buffer, 0, (nuint)Glsl3D.MslBuffers[Glsl3D.Joints]);
                post.SetFragmentBuffer(frame.Buffer, d.FsOffset, (nuint)Glsl3D.MslBuffers[Glsl3D.FsBlock]);
                var textures = d.Program.T.Textures;
                for (var i = 0; i < d.TexCount; i++)
                {
                    var (texture, sampler) = _textures[d.TexStart + i];
                    var at = (nuint)(textures[i].Binding / 2);
                    post.SetFragmentTexture(texture, at);
                    post.SetFragmentSamplerState(sampler, at);
                }
                post.DrawPrimitives(MTLPrimitiveType.Triangle, 0, 3);
            }
            post.EndEncoding();
        }
        if (picking != null)
            for (var mode = 1; mode <= 2; mode++)
            {
                using (var pick = cb.CreateRenderCommandEncoder(t.PickPass))
                {
                    pick.SetViewport(new MTLViewport(0, 0, 1, 1, 0, 1));
                    DrawAll(pick, frame, -1, mode, 1);
                    pick.EndEncoding();
                }
                using var blit = cb.BlitCommandEncoder;
                blit.CopyFromTexture(t.PickColor, 0, 0, new MTLOrigin(0, 0, 0), new MTLSize(1, 1, 1), t.PickBuffer, (nuint)((mode - 1) * 16), 16, 16);
                blit.EndEncoding();
            }
        cb.Commit();
    }

    static void BindVertexUniform(IMTLRenderCommandEncoder encoder, IMTLBuffer uniforms, int block, uint offset, ref uint bound)
    {
        if (bound == offset)
            return;
        var slot = (nuint)Glsl3D.MslBuffers[block];
        if (bound == uint.MaxValue)
            encoder.SetVertexBuffer(uniforms, offset, slot);
        else
            encoder.SetVertexBufferOffset(offset, slot);
        bound = offset;
    }

    void DrawAll(IMTLRenderCommandEncoder encoder, FrameBuffer slotFrame, int map, int pick, int samples, int target = 0, int from = 0, int to = int.MaxValue)
    {
        var uniforms = slotFrame.Buffer;
        // The image keeps GL's row order (the vertex shader turns y over), so GL's counter-clockwise front faces are
        // clockwise here (counter-clockwise in a mirror floor's view: the shaders light the side they are told is the front).
        encoder.SetFrontFacingWinding(MTLWinding.Clockwise);
        var mirrored = false;
        IMTLRenderPipelineState bound = null;
        MTLCullMode? cull = null;
        IMTLDepthStencilState depth = null;
        // Buffer slots 8â€“11 hold uniforms for the lifetime of this encoder.
        uint vs = uint.MaxValue, joints = uint.MaxValue, fs = uint.MaxValue, draw = uint.MaxValue;
        var calls = CollectionsMarshal.AsSpan(_draws);
        bool instBound = false;
        IMTLBuffer lastInstBuffer = null;
        nuint lastInst = nuint.MaxValue;
        int previous = -1;
        to = Math.Min(to, calls.Length);
        for (var k = from; k < to; k++)
        {
            ref readonly var d = ref calls[k];
            if (d.Map != map || d.Pick != pick)
                continue;
            var frame = d.Kind is not (1 or 3);
            var pipeline = Pipeline(d.Program, d.Kind, frame ? samples : 1, d.Blend, frame ? target : 0);
            if (pipeline == null)
                continue;
            if (pipeline != bound)
            {
                encoder.SetRenderPipelineState(pipeline);
                bound = pipeline;
            }
            // With the pre-pass the frame's surfaces meet their own depth: less or equal.
            var state = d.Kind == 6 ? _depthNone : Prepass && d.Kind == 0 ? d.Blend ? _depthReadEqual : _depthWriteEqual : d.Blend ? _depthRead : _depthWrite;
            if (depth != state)
            {
                encoder.SetDepthStencilState(state);
                depth = state;
            }
            if (mirrored != d.Mirrored)
            {
                encoder.SetFrontFacingWinding(d.Mirrored ? MTLWinding.CounterClockwise : MTLWinding.Clockwise);
                mirrored = d.Mirrored;
            }

            if (cull != d.Cull)
            {
                encoder.SetCullMode(d.Cull);
                cull = d.Cull;
            }
            BindVertexUniform(encoder, uniforms, Glsl3D.VsBlock, d.VsOffset, ref vs);
            BindVertexUniform(encoder, uniforms, Glsl3D.Joints, d.JointsOffset, ref joints);
            if (fs != d.FsOffset)
            {
                var slot = (nuint)Glsl3D.MslBuffers[Glsl3D.FsBlock];
                if (fs == uint.MaxValue)
                    encoder.SetFragmentBuffer(uniforms, d.FsOffset, slot);
                else
                    encoder.SetFragmentBufferOffset(d.FsOffset, slot);
                fs = d.FsOffset;
            }
            if (d.Program.T.Blocks[Glsl3D.Draw].Size > 0 && draw != d.DrawOffset)
            {
                var slot = (nuint)Glsl3D.MslBuffers[Glsl3D.Draw];
                if (draw == uint.MaxValue)
                {
                    encoder.SetVertexBuffer(uniforms, d.DrawOffset, slot);
                    encoder.SetFragmentBuffer(uniforms, d.DrawOffset, slot);
                }
                else
                {
                    encoder.SetVertexBufferOffset(d.DrawOffset, slot);
                    encoder.SetFragmentBufferOffset(d.DrawOffset, slot);
                }
                draw = d.DrawOffset;
            }

            // Every surface appends a fresh slice. Only the resources identify identical bindings.
            bool first = previous < 0;
            ref readonly var last = ref calls[first ? k : previous];
            previous = k;
            bool sameLayout = !first && last.Program == d.Program;
            var textures = d.Program.T.Textures;
            for (var i = 0; i < d.TexCount; i++)
            {
                var (texture, sampler) = _textures[d.TexStart + i];
                var at = (nuint)(textures[i].Binding / 2);
                var wasBound = sameLayout && i < last.TexCount;
                var old = wasBound ? _textures[last.TexStart + i] : default;
                if (!wasBound || !ReferenceEquals(old.Texture, texture))
                {
                    encoder.SetFragmentTexture(texture, at);
                    encoder.SetVertexTexture(texture, at);
                }
                if (!wasBound || !ReferenceEquals(old.Sampler, sampler))
                {
                    encoder.SetFragmentSamplerState(sampler, at);
                    encoder.SetVertexSamplerState(sampler, at);
                }
            }
            if (d.Model == null)
            {
                instBound = false;
                encoder.SetVertexBuffer(uniforms, d.Corners, 0);
                encoder.DrawPrimitives(MTLPrimitiveType.TriangleStrip, 0, d.Count == 0 ? 4 : d.Count);
                continue;
            }
            var lod = d.Level > 0 ? d.Model.Lods[d.Mesh][d.Primitive] : null;
            var streams = lod?.Offsets[d.Level - 1] ?? d.Model.Offsets[d.Mesh][d.Primitive];
            var vertices = lod?.Buffer ?? d.Model.Buffer;
            // Ground and blob draws overwrite slot zero, so rebind after either.
            if (first || last.Model != d.Model || last.Mesh != d.Mesh || last.Primitive != d.Primitive || last.Level != d.Level)
                for (var a = 0; a < Streams; a++)
                    encoder.SetVertexBuffer(vertices, streams[a], (nuint)a);
            var instBuffer = d.Stream == null ? uniforms : InstanceBuffer(slotFrame, d.Stream);
            if (d.Program.OwnStreams)
            {
                for (var a = 0; a < OwnBuffers.Length; a++)
                    encoder.SetVertexBuffer(vertices, streams[Streams + a], (nuint)OwnBuffers[a]);
                instBound = false;
            }
            else if (!instBound || !ReferenceEquals(instBuffer, lastInstBuffer))
            {
                encoder.SetVertexBuffer(instBuffer, d.Instances, Streams);
                instBound = true; lastInstBuffer = instBuffer; lastInst = d.Instances;
            }
            else if (lastInst != d.Instances)
            {
                encoder.SetVertexBufferOffset(d.Instances, Streams);
                lastInst = d.Instances;
            }
            var range = lod == null ? d.Model.Indices[d.Mesh][d.Primitive] : lod.Indices[d.Level - 1];
            var offset = d.Blend || d.Pick != 0 || d.Cut ? range.Offset : range.OpaqueOffset;
            encoder.DrawIndexedPrimitives(MTLPrimitiveType.Triangle, (nuint)range.Count, range.Type, vertices, offset,
                d.SeparateDraws ? 1u : d.Copies);
            if (d.SeparateDraws)
            {
                for (uint row = 1; row < d.Copies; row++)
                {
                    lastInst += InstanceStride;
                    encoder.SetVertexBufferOffset(lastInst, Streams);
                    encoder.DrawIndexedPrimitives(MTLPrimitiveType.Triangle, (nuint)range.Count, range.Type, vertices, offset, 1);
                }
            }
        }
    }

    #endregion
}

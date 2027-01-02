#nullable disable
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DrawnUi.Draw;
using DrawnUi.Views;
using SkiaSharp;
using static DrawnUi.Add3d.Vk3d;

namespace DrawnUi.Add3d;

/// <summary>
/// The 3D renderer on a canvas drawing with Vulkan (DrawnUi.Maui on Android by default): the same drawing as the GL
/// renderer from the same shader texts (<see cref="Programs3D"/>), every program (the plain one, each set of SkSL
/// slots, the shadow floor) translated to SPIR-V while the app runs (<see cref="Glsl3D"/>, the translator of DrawnUI
/// for Rust), as DrawnUI for Rust draws on Vulkan. Programs are built on a thread of their own; translated programs and
/// the pipeline cache are kept in the app's cache folder, so a later launch starts warm.
/// Clip space stays GL's: the image comes out bottom-up as on GL, and GL's counter-clockwise front faces read as
/// clockwise here. Each draw records one command buffer, submitted at once on the canvas's queue while it draws (before
/// Skia's work of that frame): the shadow maps first (each a depth-only pass), then the control's frame.
/// </summary>
internal sealed unsafe class VulkanRenderer3D
{
    const int MaxJoints = Programs3D.MaxJoints, JointBytes = MaxJoints * 64, SubmissionCount = 32;
    /// <summary>The range each stage's uniform block is bound with (Vulkan guarantees 16 KB).</summary>
    const int BlockRange = 16 * 1024;
    /// <summary>
    /// Where a uniform block may start in the buffer: the device's minUniformBufferOffsetAlignment (16 on Mali), 256
    /// (the largest Vulkan allows) until it is read. A crowd's blocks padded to 256 doubled the bytes sent per frame.
    /// </summary>
    int _align = 256;
    /// <summary>The vertex streams: positions, normals, texture coordinates, joints, weights, outline normals, tangents.</summary>
    const int Streams = 7;
    static readonly uint[] Strides = { 12, 12, 8, 16, 16, 12, 16 };
    static readonly uint[] Formats = { FORMAT_R32G32B32_SFLOAT, FORMAT_R32G32B32_SFLOAT, FORMAT_R32G32_SFLOAT, FORMAT_R32G32B32A32_SFLOAT, FORMAT_R32G32B32A32_SFLOAT, FORMAT_R32G32B32_SFLOAT, FORMAT_R32G32B32A32_SFLOAT };
    /// <summary>
    /// Bytes per object in an instanced draw (GL's InstanceFloats): its matrix's 3 rows, its color, its field space's
    /// place, its matrix the frame before; per input its location and offset (formats: vec4, the field's place vec3).
    /// </summary>
    const uint InstanceStride = 144;
    /// <summary>The streams of <see cref="Slots.OwnStreams"/>, four floats each: vertex colors, the texture coordinates of the normal and metal maps, of the glow and occlusion maps (locations 7 to 9).</summary>
    const int OwnStreams = 3;
    static readonly (uint Location, uint Offset)[] InstanceInputs = { (7, 0), (8, 16), (9, 32), (10, 48), (15, 64), (11, 80), (12, 96), (13, 112), (14, 128) };
    const uint VERTEX_INPUT_RATE_INSTANCE = 1;
    /// <summary>DRAWNUI_3D_DEBUG=noinst draws every surface on its own (as DrawnUI for Rust's flag).</summary>
    static readonly bool NoInstancing = Environment.GetEnvironmentVariable("DRAWNUI_3D_DEBUG")?.Contains("noinst") == true;
    /// <summary>
    /// The frame's opaque surfaces write their depth first, then each pixel is lit once: a tiled phone GPU otherwise
    /// lights every surface behind the nearest one (City on a Mali-G57: 12 fps without, 36 with).
    /// DRAWNUI_3D_DEBUG=noprepass turns it off (measurement).
    /// </summary>
    static readonly bool Prepass = Environment.GetEnvironmentVariable("DRAWNUI_3D_DEBUG")?.Contains("noprepass") != true;
    /// <summary>
    /// Shadow maps read with 4 compared taps (each a hardware 2 x 2 filter) over the 16-tap footprint, as phone engines
    /// do (City on a Mali-G57: +27%). DRAWNUI_3D_DEBUG=taps16 reads all 16 (measurement).
    /// </summary>
    static readonly bool Taps4 = Environment.GetEnvironmentVariable("DRAWNUI_3D_DEBUG")?.Contains("taps16") != true;
    /// <summary>SkSL inputs the draw sets itself: an app uniform of the same name is not written over them.</summary>
    static readonly string[] Standard = { "iTime", "iResolution", "iImageResolution", "iOffset", "iMouse", "iPosition", "iNormal", "iViewDirection", "iMaterialIndex", "iMaterialImageResolution" };

    /// <summary>A control's frame on Vulkan, in <see cref="RenderTarget.Native"/>.</summary>
    sealed class VkTarget
    {
        /// <summary>The renderer of the canvas it was made on; it frees the target on that canvas's render thread.</summary>
        public VulkanRenderer3D Owner;
        public IntPtr Device;
        public ulong Color, ColorMemory, ColorView, Depth, DepthMemory, DepthView, Framebuffer;
        public ulong ColorSize;
        /// <summary>Smooth edges on: the multisampled color drawn into and resolved into Color; 0 when off.</summary>
        public ulong MsaaColor, MsaaColorMemory, MsaaColorView;
        public int Samples = 1;
        /// <summary>With shadows: per casting light a depth map and the frame drawing into it.</summary>
        public readonly List<(GpuTexture Map, ulong Frame)> ShadowMaps = new();
        public int ShadowSize;
        /// <summary>A pick's float pixel and its depth, their frame, and the buffer its two pixels are copied to; made the first time the control is picked on.</summary>
        public ulong PickColor, PickColorMemory, PickColorView, PickDepth, PickDepthMemory, PickDepthView, PickFrame, PickBuffer, PickBufferMemory;
        public byte* PickMapped;
        /// <summary>A pick whose pixels the GPU is still writing: nothing waits for it.</summary>
        public Picking Pending;
        /// <summary>
        /// Bloom, motion blur or ambient occlusion: the scene is drawn in half floats into <see cref="Framebuffer"/>
        /// (resolved into <see cref="Scene"/>, and <see cref="Second"/>: the velocity, the depth or both), the passes after
        /// it read it and the last one draws into Color through <see cref="Output"/>.
        /// </summary>
        public bool Hdr, Motion, Ao, Shafts;
        public ulong Output, Scene, Second;
        /// <summary>The scene's pass (<see cref="ScenePass"/>): 0 the control's image, 1 half floats, 2 with a second target of two half floats, 3 of four.</summary>
        public int Kind;
        /// <summary>Ambient occlusion (half size): the light reaching each pixel, then blurred (rows into AoBlurred, columns back).</summary>
        public VkLevel AoRaw, AoBlurred;
        /// <summary>Light shafts (a quarter of the size): the sun's light along each ray, then smoothed along it.</summary>
        public VkLevel ShaftsRaw, ShaftsSmooth;
        public VkLevel[] Down, Up;
        /// <summary>Motion blur: the blurred scene (half size), the largest move per block, per tile and per tile's neighbourhood.</summary>
        public VkLevel Blurred, Blocks, Tiles, Near;
        /// <summary>The app's passes (<see cref="PostChain3D"/>): an image per slot of the chain, and the slots' divisors.</summary>
        public VkLevel[] Extra = [];
        public int[] Scales = [];
        /// <summary>Depth of field: the scene gathered over each pixel's blur circle (half size); no frame when off.</summary>
        public VkLevel Gather;
        /// <summary>The post images and frames, freed with the target.</summary>
        public readonly List<(ulong Image, ulong Memory, ulong View)> PostImages = new();
        /// <summary>The frame has thin glass: its samples and depth outlive a pass, and what is behind the glass is copied into <see cref="Behind"/> with its mipmaps.</summary>
        public bool Glass;
        /// <summary>The scene's resolved image, copied from.</summary>
        public ulong SceneImage;
        public ulong Behind, BehindView;
        public uint BehindLevels;
        public readonly List<ulong> PostFrames = new();
    }

    /// <summary>A level of the passes after the scene: a half-float image and the frame drawing into it.</summary>
    struct VkLevel
    {
        public ulong View, Frame;
        public int W, H;
    }

    /// <summary>One pass after the scene: a triangle over the whole of a level (or of the control's image).</summary>
    struct PostDraw
    {
        public Program Program;
        /// <summary>Into a half-float level; false = into the control's image.</summary>
        public bool Level;
        public ulong Frame;
        public int W, H;
        public uint VsOffset, FsOffset;
        public int TexStart, TexCount;
    }

    /// <summary>A pick on its way back: what it asked, the surfaces its first pass numbered, and the submission that draws it.</summary>
    sealed record Picking(PickRequest Request, List<(int Item, int Node, int Primitive)> Surfaces, Submission Slot, ulong Serial);

    sealed class GpuTexture
    {
        public ulong Image, Memory, View;
        /// <summary>The rows on the GPU so far; all of them = it can be drawn.</summary>
        public int Row;
    }

    /// <summary>One model on the GPU: its vertex data in one buffer, per mesh, per primitive the offsets of each stream.</summary>
    sealed class GpuModel : Uploaded3D
    {
        public ulong Buffer, Memory;
        /// <summary>The buffer's bytes, and how many of them are written.</summary>
        public byte* Mapped;
        public ulong At;
        public ulong[][][] Offsets; // [mesh][primitive][0..6 streams, 7 indices]
        public int[][] Counts;
        public GpuTexture[] Textures;
        /// <summary>The changes of each primitive with animated shapes (<see cref="Primitive3D.Deltas"/>); null = the model has none.</summary>
        public Dictionary<Primitive3D, GpuTexture> Morph;
        /// <summary>Per mesh, per primitive its levels of detail on the device (<see cref="Lod3D"/>), uploaded once made.</summary>
        public LodBuffer[][] Lods;
    }

    /// <summary>A primitive's levels of detail in one buffer: per level the offsets of its streams and indices (as <see cref="GpuModel.Offsets"/>) and its index count.</summary>
    sealed class LodBuffer
    {
        public ulong Buffer, Memory;
        public ulong[][] Offsets;
        public int[] Counts;
    }

    /// <summary>One submission: its command buffer, its fence, the uniforms its draws read and the pools of their texture sets.</summary>
    sealed class Submission
    {
        public IntPtr Commands;
        public ulong Fence, Buffer, Memory, Set;
        public byte* Mapped;
        public ulong Size;
        public readonly List<ulong> Pools = new();
        /// <summary>An upload's own copy of the data, freed once the GPU has read it.</summary>
        public ulong Staging, StagingMemory;
        /// <summary>GPU times (DRAWNUI_3D_DEBUG=gputimes): its timestamp pool and how many stamps its last frame wrote.</summary>
        public ulong Times;
        public int Stamped;
        /// <summary>Counts the slot's submissions: a pick knows its own is finished once the slot moved on.</summary>
        public ulong Serial;
    }

    /// <summary>Where a uniform is in each stage's block (a uniform both stages read is written in both).</summary>
    struct At
    {
        public bool InVs, InFs, InDraw;
        public Glsl3D.Member Vs, Fs, Draw;
    }

    /// <summary>A program on the device: its two shaders, its blocks and textures, the layout of its textures (set 1) and its pipelines.</summary>
    sealed class Program
    {
        /// <summary>A pipeline of this program failed and the log has it: one line per program, not one per pass and sample count.</summary>
        public bool PipelineSaid;
        /// <summary>It reads vertex colors and the maps' own texture coordinates in place of the instance rows (<see cref="Slots.OwnStreams"/>).</summary>
        public bool OwnStreams;
        public Task Built;
        /// <summary>The pipelines asked for, by <see cref="PipelineKey"/>, each made on a thread of its own (<see cref="Soon(Program, int, uint, bool, uint, int, bool)"/>).</summary>
        public readonly Dictionary<int, Task> Asked = new();
        /// <summary>The cull modes of its surfaces, a bit each: a first tap draws with them (<see cref="Later"/>).</summary>
        public uint Culls;
        /// <summary>Why it did not build; null = it did (or is not finished).</summary>
        public string Error;
        public Glsl3D.Program T;
        public ulong Vs, Fs, SetLayout, Layout;
        /// <summary>An alpha slot: drawn with the blended surfaces.</summary>
        public bool Blend;
        public readonly Dictionary<int, ulong> Pipelines = new();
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
        /// <summary>0 the frame, 1 a shadow map, 2 the shadow floor, 3 a pick's pixel.</summary>
        public int Kind;
        /// <summary>The pick pass it draws in (1, 2); 0 = none.</summary>
        public int Pick;
        public bool Blend;
        public uint Cull;
        /// <summary>In a mirror floor's view: its triangles are turned.</summary>
        public bool Mirrored;
        public uint VsOffset, FsOffset, JointsOffset, DrawOffset;
        public int TexStart, TexCount;
        public GpuModel Model;
        public int Mesh, Primitive;
        /// <summary>Its level of detail: 0 = in full, k = the primitive's level k - 1.</summary>
        public int Level;
        /// <summary>The floor's corners: their offset in the slot's buffer.</summary>
        public uint Corners;
        /// <summary>How many corners it draws (0 = the floor's 4).</summary>
        public uint Count;
        /// <summary>Its objects' rows (<see cref="InstanceStride"/> each): their offset in the slot's buffer and count.</summary>
        public uint Instances, Copies;
        public InstanceStream3D Stream;
        /// <summary>A cut surface (its fragments can be discarded): no depth pre-pass.</summary>
        public bool Cut;
        /// <summary>A depth pre-pass draw: 1 + the index of the draw it repeats (its textures); 0 = none.</summary>
        public int Twin;
    }

    /// <summary>What surfaces drawn in one instanced call share (GL's BatchKey; the view follows from the group's list).</summary>
    readonly record struct InstanceKey(Program Program, GpuModel Model, int Mesh, int Primitive, int Level, float Cut, float Rough, Vector4 Finish, object Image, Vector4 Color, Vector4 Mouse, Matrix4x4 Turn)
    {
        // Looked up per object per pass (2000 barrels: thousands a frame): hashed by what tells groups apart, not all 44 numbers.
        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(Program), RuntimeHelpers.GetHashCode(Model), Mesh, Primitive, Level);
    }

    /// <summary>The instanced draws of the view being listed: per key its draw and its objects' rows.</summary>
    readonly Dictionary<InstanceKey, (int Draw, List<float> Rows)> _groups = new();
    InstanceKey _lastKey;
    /// <summary>The frame's camera and size: what every pass's levels of detail are measured with.</summary>
    Matrix4x4 _frameVp;
    int _frameW, _frameH;
    Frustum3D _frustum;
    Matrix4x4 _frustumOf;
    bool _frustumMade;
    List<float> _lastRows;
    readonly Stack<List<float>> _rowLists = new();
    /// <summary>The row a draw of one object reads (never used: u_instanced is off there).</summary>
    uint _oneRow;

    IntPtr _device, _physical, _queue;
    uint _family;
    uint _depthFormat, _shadowFormat;
    ulong _renderPass, _shadowPass, _pickPass, _uniformsLayout, _pool, _descriptorPool, _sampler, _childSampler, _shadowSampler, _cache;
    /// <summary>Smooth edges: the sample counts (2, 4 as bits) the device offers for our color and depth.</summary>
    uint _msaaCounts;
    /// <summary>The multisampled render passes, 2 then 4 samples, each made the first time something asks for that count.</summary>
    readonly ulong[] _renderPassMsaa = new ulong[2];
    /// <summary>The scene's passes in half floats: 1, 2, 4 samples, then the same with a second target of two half floats, then of four; made when first asked for.</summary>
    readonly ulong[] _scenePasses = new ulong[9];
    /// <summary>The scene's passes of a frame with thin glass: before its blended surfaces and from them on (<see cref="GlassPass"/>).</summary>
    readonly ulong[] _glassPasses = new ulong[24];
    /// <summary>The frame's blended surfaces start at this draw; a surface of them is thin glass: the frame before them is copied for it.</summary>
    int _blendedFrom;
    bool _glassDrawn;
    /// <summary>The device draws and blends half floats: bloom and motion blur can be on. Their passes into a level and into the control's image.</summary>
    bool _hdr;
    uint _hdrMsaa;
    ulong _postLevelPass, _postOutputPass, _envSampler, _behindSampler;
    /// <summary>Bloom's and motion blur's programs (down, up, last, tiles, near, gather), each built when an effect first needs it, and the environment behind the scene.</summary>
    readonly Program[] _post = new Program[6];
    /// <summary>Ambient occlusion's programs (shade, blur), built the first time a control asks for it.</summary>
    Program[] _ao;
    Program _shafts;
    Program _envBack;
    readonly List<PostDraw> _postDraws = new();
    /// <summary>The panoramas on the device by their id: their levels with mipmaps and their rough bands.</summary>
    readonly Dictionary<long, (GpuTexture Levels, GpuTexture Rough)> _envs = new();
    /// <summary>The frame's panorama (null: none).</summary>
    (GpuTexture Levels, GpuTexture Rough) _env;
    static bool _saidNoHdr;
    Submission[] _slots;
    int _nextSlot;
    GpuTexture _white, _blankDepth;
    uint[] _memoryTypes;
    ConditionalWeakTable<Scene3D, GpuModel> _models = new();
    /// <summary>Images put on materials from code (Texture3D), by their pixels: uploaded once per device.</summary>
    ConditionalWeakTable<Image3D, GpuTexture> _images = new();
    /// <summary>1 x 1 textures of a color (sRGB), for iMaterialImage on surfaces without a texture.</summary>
    readonly Dictionary<uint, GpuTexture> _colorTextures = new();
    /// <summary>Every model and texture uploaded on the device (the blank ones aside), freed with <see cref="FreeUploads"/>.</summary>
    readonly List<GpuModel> _uploadedModels = new();

    // An immutable stream can be shared by all submissions. Retire it only after
    // the fence of the last submission using it has been waited on.
    sealed class UploadedStream
    {
        public WeakReference<InstanceStream3D> Owner;
        public ulong Buffer, Memory, Serial;
        public Submission Last;
    }

    readonly List<UploadedStream> _streams = new();

    ulong InstanceBuffer(InstanceStream3D stream, Submission slot)
    {
        foreach (var upload in _streams)
            if (upload.Owner.TryGetTarget(out var current) && current == stream)
            {
                upload.Last = slot;
                upload.Serial = slot.Serial;
                return upload.Buffer;
            }
        var size = (ulong)stream.Rows.Length * sizeof(float);
        var buffer = HostBuffer(size, BUFFER_USAGE_VERTEX_BUFFER_BIT, out var memory, out var mapped);
        fixed (float* src = stream.Rows)
            Buffer.MemoryCopy(src, mapped, size, size);
        _streams.Add(new UploadedStream { Owner = new(stream), Buffer = buffer, Memory = memory, Last = slot, Serial = slot.Serial });
        return buffer;
    }

    void FreeStreams(bool all)
    {
        for (int i = _streams.Count - 1; i >= 0; i--)
        {
            var upload = _streams[i];
            if (!all && (upload.Last.Serial == upload.Serial || upload.Owner.TryGetTarget(out _)))
                continue;
            vkDestroyBuffer(_device, upload.Buffer, IntPtr.Zero);
            vkFreeMemory(_device, upload.Memory, IntPtr.Zero);
            _streams.RemoveAt(i);
        }
    }
    readonly List<GpuTexture> _uploadedTextures = new();
    readonly List<RenderTarget> _released = new();
    /// <summary>Programs by their slots; <see cref="Slots.Empty"/> = the plain one.</summary>
    readonly Dictionary<Slots, Program> _programs = new();
    /// <summary>The programs of scenes with a mirror floor: only they keep its clipping. Scenes without one draw programs
    /// with no mirror clipping (as the Metal and GL renderers): a discard, even behind a uniform branch, can turn off
    /// early depth tests on tiled GPUs (Mali, Adreno).</summary>
    readonly Dictionary<Slots, Program> _mirrorPrograms = new();
    bool _mirrorScene;
    /// <summary>The shadow floor's programs by taps per side (<see cref="Slots.ShadowGrid"/>); [0] = the default filter.</summary>
    readonly Program[] _grounds = new Program[5];
    /// <summary>Blob shadows' program (Blobs3D): drawn as the floor.</summary>
    Program _blob;
    // A frame's draws, uniforms and texture descriptors before they go to its slot (kept: no allocation per frame).
    readonly List<DrawCall> _draws = new();
    byte[] _staging = new byte[64 * 1024];
    int _used;
    DescriptorImageInfo[] _textures = new DescriptorImageInfo[256];
    int _textureCount;
    int _run;
    bool _failed;
    /// <summary>An unskinned draw's joints, never read: one matrix (the frame's buffer has room past it).</summary>
    static readonly float[] Identity = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };

    /// <summary>
    /// One renderer per Vulkan device. A device belongs to one canvas at a time, and a closed window's device is kept for
    /// the next window, so the renderer and its objects (pipelines, models, textures, the images of controls freed after
    /// the window closed) go on with the device: made, used and freed only on the render thread of the canvas that
    /// draws with it now.
    /// </summary>
    static readonly Dictionary<IntPtr, VulkanRenderer3D> Renderers = new();

    /// <summary>The renderer each Skia context draws through, for the calls that only know the context (programs asked ahead).</summary>
    static readonly ConditionalWeakTable<GRContext, VulkanRenderer3D> ByContext = new();


    /// <summary>Frees a control's images at the next draw of its canvas (on that canvas's render thread).</summary>
    public static void Release(RenderTarget target)
    {
        target.Image?.Dispose();
        target.Image = null;
        if (target.Native is VkTarget { Owner: { } owner })
            lock (owner._released)
                owner._released.Add(target);
    }

    /// <summary>Draws and <see cref="ReleaseNow"/> never run at the same time on one device.</summary>
    readonly object _gate = new();

    /// <summary>
    /// Frees a control's images now: its canvas left the screen (its window closed). Called while that canvas cannot
    /// draw, with the device alive; the GPU finishes the work already sent first. The next draw makes them again.
    /// </summary>
    public static void ReleaseNow(RenderTarget target)
    {
        target.Image?.Dispose();
        target.Image = null;
        if (target.Native is VkTarget { Owner: { } owner } t)
        {
            lock (owner._gate)
            {
                lock (owner._released)
                    owner._released.Remove(target);
                if (t.Device == owner._device && !owner._failed)
                {
                    vkQueueWaitIdle(owner._queue);
                    owner.Destroy(t);
                    // No canvas draws on this device now (one canvas uses a device at a time): its uploads go too,
                    // the next window uploads what it shows again.
                    owner.FreeUploads();
                }
            }
        }
        target.Native = null;
    }

    /// <summary>Frees every uploaded model and texture (the queue is idle): the next draw uploads what it needs again.</summary>
    void FreeUploads()
    {
        FreeStreams(true);
        foreach (var texture in _uploadedTextures)
            FreeTexture(texture);
        foreach (var model in _uploadedModels)
        {
            vkDestroyBuffer(_device, model.Buffer, IntPtr.Zero);
            vkFreeMemory(_device, model.Memory, IntPtr.Zero);
            if (model.Lods != null)
                foreach (var lods in model.Lods)
                    foreach (var lod in lods)
                        if (lod != null)
                        {
                            vkDestroyBuffer(_device, lod.Buffer, IntPtr.Zero);
                            vkFreeMemory(_device, lod.Memory, IntPtr.Zero);
                        }
        }
        _uploadedTextures.Clear();
        _uploadedModels.Clear();
        _colorTextures.Clear();
        _envs.Clear();
        _models = new ConditionalWeakTable<Scene3D, GpuModel>();
        _images = new ConditionalWeakTable<Image3D, GpuTexture>();
    }

    /// <summary>A primitive's levels of detail on the device, uploaded the first time they are asked for once made; null before, and while a picture has no time left for them.</summary>
    LodBuffer LodOf(GpuModel model, int mesh, int prim, Primitive3D p)
    {
        if (model.Lods[mesh][prim] is { } done)
            return done;
        if (p.Levels is not { Length: > 0 } levels || !_levelUploads.Level())
            return null;
        ulong total = 0;
        foreach (var l in levels)
            total += BytesOf(l.Surface);
        var buffer = HostBuffer(total, BUFFER_USAGE_VERTEX_BUFFER_BIT | BUFFER_USAGE_INDEX_BUFFER_BIT, out var memory, out var mapped);
        ulong at = 0;
        var lod = new LodBuffer
        {
            Buffer = buffer,
            Memory = memory,
            Offsets = Array.ConvertAll(levels, l => Write(l.Surface, mapped, ref at)),
            Counts = Array.ConvertAll(levels, l => l.Surface.Indices.Length),
        };
        _levelUploads.Done();
        return model.Lods[mesh][prim] = lod;
    }

    void FreeTexture(GpuTexture texture)
    {
        vkDestroyImageView(_device, texture.View, IntPtr.Zero);
        vkDestroyImage(_device, texture.Image, IntPtr.Zero);
        vkFreeMemory(_device, texture.Memory, IntPtr.Zero);
    }

    /// <summary>Draws the objects into the control's image on the canvas's Vulkan device; null when it cannot.</summary>
    public static SKImage Draw(DrawnView canvas, GRContext gr, RenderTarget target, RenderItem[] items, int count, in RenderStyle style, in Matrix4x4 viewProj, int w, int h)
    {
        if (PlatformCanvas.View(canvas) is not SkiaVulkanTextureView view
            || view.VkDevice is var device && device == IntPtr.Zero)
        {
            target.NoView = true;
            return null;
        }

        VulkanRenderer3D renderer;
        lock (Renderers)
            if (!Renderers.TryGetValue(device, out renderer))
                Renderers[device] = renderer = new VulkanRenderer3D();
        ByContext.AddOrUpdate(gr, renderer);
        lock (renderer._gate)
            return renderer.DrawOn(view, gr, target, items, count, style, viewProj, w, h);
    }

    /// <summary>The renderer of the canvas's device, made and set up before its first 3D control draws; null while the canvas has no device.</summary>
    static VulkanRenderer3D Of(DrawnView canvas, GRContext gr)
    {
        if (PlatformCanvas.View(canvas) is not SkiaVulkanTextureView view || view.VkDevice is var device && device == IntPtr.Zero)
            return null;
        VulkanRenderer3D renderer;
        lock (Renderers)
            if (!Renderers.TryGetValue(device, out renderer))
                Renderers[device] = renderer = new VulkanRenderer3D();
        ByContext.AddOrUpdate(gr, renderer);
        lock (renderer._gate)
            if (device != renderer._device && !renderer._failed)
                try
                {
                    renderer.Init(view);
                }
                catch (Exception e)
                {
                    renderer._failed = true;
                    Super.Log($"[SkiaModel3D] Vulkan: {e.Message}");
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
            if (r._failed || !r._hdr)
                return true;
            var all = r.PostSoon(true, false);
            var asked = Add3dSettings.Samples(null);
            (r._askSamples, r._askTarget) = (r.SampleCount(Math.Min(asked, Add3dSettings.HdrSamples), true, Add3dSettings.HdrSamples < asked), 1);
            foreach (var p in r._programs.Values)
                all &= r.EverySoon(p, Ready3D.Draws.Opaque | Ready3D.Draws.Blended);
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

    SKImage DrawOn(SkiaVulkanTextureView view, GRContext gr, RenderTarget target, RenderItem[] items, int count, in RenderStyle style, in Matrix4x4 viewProj, int w, int h)
    {
        if (_failed)
            return null;
        (_frameVp, _frameW, _frameH) = (viewProj, w, h);
        _levelUploads.Frame();
        var device = view.VkDevice;
        if (device == IntPtr.Zero)
            return null;
        try
        {
            if (device != _device)
                Init(view);
            if (_released.Count > 0)
                DeleteReleased();
            var ready = target.Ready;
            if (target.Context != gr || target.Image == null)
                ready.Forget();
            ready.Begin();
            // Bloom and motion blur: the scene in half floats (light brighter than white kept), the passes after it
            // make the control's image; with motion blur a velocity image is drawn with the scene.
            var s = style;
            // Ambient occlusion: the depth as a second target, shaded and blurred at half size.
            // The app's passes and depth of field read the same depth.
            var readDepth = s.PostChain != null || s.DepthOfField.HasValue;
            var wantsPost = s.WantsPost || readDepth;
            var hdr = wantsPost && _hdr;
            if (!_hdr && wantsPost && !_saidNoHdr)
            {
                _saidNoHdr = true;
                if (Add3dSettings.LogEnabled)
                    Super.Log("[SkiaModel3D] this GPU cannot draw into half-float targets; the effects after the scene are off");
            }
            // The passes after the scene are not built yet: this frame is not drawn, and the surfaces are asked for as
            // if they will be.
            var late = hdr && !PostSoon(s);
            if (hdr && !late && PostPrograms(s.Bloom != null, s.MotionBlur != null) == null)
            {
                // ponytail: a pass that did not build turns bloom off on this device; its error is in the log.
                _hdr = hdr = false;
                Super.Log("[SkiaModel3D] the passes after the scene did not build; the effects after the scene are off");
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
            (_askSamples, _askTarget) = (SampleCount(s.Samples, hdr, down), TargetOf(hdr, s.Velocity, ao || shafts || readDepth));
            var slots = Key(s, out var casting, out var grid);
            if (late | !PassesSoon(s, casting, grid))
                ready.FrameLate();
            _broken = false;
            _askOutline = s.Outline > 0;
            ready.Surfaces(items, count, s, slots, casting > 0, _soon ??= Soon);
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

            var t = EnsureTarget(gr, target, w, h, s.Samples, hdr, s.Velocity, ao, shafts, Finish3D.HasGlass(items, count), down,
                hdr ? s.PostChain : null, hdr && s.DepthOfField.HasValue);
            Render(t, target, items, count, s, slots, casting, grid, viewProj, w, h);
            ready.HasPicture = true;
            if (!ready.Waiting)
                Later();
            return target.Image;
        }
        catch (Exception e)
        {
            // ponytail: one failure turns the 3D off on this canvas; a device lost mid-frame is the likely cause.
            _failed = true;
            Super.Log($"[SkiaModel3D] Vulkan: {e.Message}");
            return null;
        }
    }

    static void Check(int result, string what)
    {
        if (result != SUCCESS)
            throw new InvalidOperationException($"{what} failed ({result})");
    }

    #region Device objects

    /// <summary>A new device (the first one, or the canvas made a new one): everything is made again on it.</summary>
    void Init(SkiaVulkanTextureView view)
    {
        // The objects of an old device died with it; its programs' threads finish on it and are dropped.
        _device = view.VkDevice;
        _physical = view.VkPhysicalDevice;
        _queue = view.VkQueue;
        _family = view.VkQueueFamily;
        _models = new ConditionalWeakTable<Scene3D, GpuModel>();
        _images = new ConditionalWeakTable<Image3D, GpuTexture>();
        _streams.Clear();
        _uploadedModels.Clear();
        _uploadedTextures.Clear();
        _colorTextures.Clear();
        _envs.Clear();
        _programs.Clear();
        _refused.Clear();
        _mirrorPrograms.Clear();
        Array.Clear(_grounds);
        Array.Clear(_post);
        _ao = null;
        _shafts = null;
        _postStages.Clear();
        _gather = _focused = null;
        _envBack = null;
        lock (_released)
            _released.Clear();

        // VkPhysicalDeviceProperties: limits at 296, minUniformBufferOffsetAlignment at 320 in them.
        var device = stackalloc byte[1024];
        vkGetPhysicalDeviceProperties(_physical, device);
        var align = *(ulong*)(device + 296 + 320);
        _tickNs = *(float*)(device + 296 + 424);
        _align = align is >= 1 and <= 256 && (align & (align - 1)) == 0 ? (int)align : 256;

        var props = stackalloc byte[520];
        vkGetPhysicalDeviceMemoryProperties(_physical, props);
        var typeCount = *(uint*)props;
        _memoryTypes = new uint[typeCount];
        for (var i = 0; i < typeCount; i++)
            _memoryTypes[i] = *(uint*)(props + 4 + i * 8);

        uint Features(uint format)
        {
            FormatProperties fp;
            vkGetPhysicalDeviceFormatProperties(_physical, format, &fp);
            return fp.optimalTilingFeatures;
        }
        _depthFormat = FORMAT_D16_UNORM;
        foreach (var f in new[] { FORMAT_D32_SFLOAT, FORMAT_X8_D24_UNORM_PACK32, FORMAT_D24_UNORM_S8_UINT })
            if ((Features(f) & FORMAT_FEATURE_DEPTH_STENCIL_ATTACHMENT_BIT) != 0)
            {
                _depthFormat = f;
                break;
            }
        // A shadow map is drawn into and read, a 2 x 2 comparison per read where the device filters it.
        const uint map = FORMAT_FEATURE_DEPTH_STENCIL_ATTACHMENT_BIT | FORMAT_FEATURE_SAMPLED_IMAGE_BIT;
        var shadowFormats = new[] { FORMAT_D16_UNORM, FORMAT_D32_SFLOAT, FORMAT_X8_D24_UNORM_PACK32 };
        _shadowFormat = shadowFormats.FirstOrDefault(f => (Features(f) & (map | FORMAT_FEATURE_SAMPLED_IMAGE_FILTER_LINEAR_BIT)) == (map | FORMAT_FEATURE_SAMPLED_IMAGE_FILTER_LINEAR_BIT),
            shadowFormats.FirstOrDefault(f => (Features(f) & map) == map, FORMAT_D16_UNORM));
        var linearShadows = (Features(_shadowFormat) & FORMAT_FEATURE_SAMPLED_IMAGE_FILTER_LINEAR_BIT) != 0;

        _msaaCounts = MsaaCounts(FORMAT_R8G8B8A8_UNORM);
        _renderPass = MakeRenderPass(1);
        Array.Clear(_renderPassMsaa);
        Array.Clear(_scenePasses);
        Array.Clear(_glassPasses);
        // Bloom and motion blur: the scene drawn (and blended) in half floats, the chain read linearly.
        const uint hdrNeeds = FORMAT_FEATURE_COLOR_ATTACHMENT_BIT | FORMAT_FEATURE_COLOR_ATTACHMENT_BLEND_BIT | FORMAT_FEATURE_SAMPLED_IMAGE_FILTER_LINEAR_BIT;
        _hdr = (Features(FORMAT_R16G16B16A16_SFLOAT) & hdrNeeds) == hdrNeeds && (Features(FORMAT_R16G16_SFLOAT) & hdrNeeds) == hdrNeeds;
        _hdrMsaa = _hdr ? MsaaCounts(FORMAT_R16G16B16A16_SFLOAT) & MsaaCounts(FORMAT_R16G16_SFLOAT) : 0;
        _postLevelPass = _hdr ? MakeColorPass(FORMAT_R16G16B16A16_SFLOAT) : 0;
        _postOutputPass = _hdr ? MakeColorPass(FORMAT_R8G8B8A8_UNORM) : 0;
        _shadowPass = MakeShadowPass();
        // A pick reads the point and the normal as they are: into a float pixel, where the device can draw one.
        _pickPass = (Features(FORMAT_R32G32B32A32_SFLOAT) & FORMAT_FEATURE_COLOR_ATTACHMENT_BIT) != 0 ? MakePickPass() : 0;

        var uniforms = stackalloc DescriptorSetLayoutBinding[4];
        for (uint b = 0; b < 4; b++)
            uniforms[b] = new DescriptorSetLayoutBinding { binding = b, descriptorType = DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC, descriptorCount = 1, stageFlags = SHADER_STAGE_VERTEX_BIT | SHADER_STAGE_FRAGMENT_BIT };
        var lInfo = new DescriptorSetLayoutCreateInfo { sType = STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO, bindingCount = 4, pBindings = uniforms };
        fixed (ulong* p = &_uniformsLayout)
            Check(vkCreateDescriptorSetLayout(_device, &lInfo, IntPtr.Zero, p), "set layout");

        // The pipelines an earlier launch built (the driver ignores data of another device or driver).
        var saved = ReadPipelines();
        fixed (byte* data = saved)
        {
            var cInfo = new PipelineCacheCreateInfo { sType = STRUCTURE_TYPE_PIPELINE_CACHE_CREATE_INFO, initialDataSize = (nuint)(saved?.Length ?? 0), pInitialData = data };
            fixed (ulong* p = &_cache)
                Check(vkCreatePipelineCache(_device, &cInfo, IntPtr.Zero, p), "pipeline cache");
        }

        var poolInfo = new CommandPoolCreateInfo { sType = STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO, flags = COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT, queueFamilyIndex = _family };
        fixed (ulong* p = &_pool)
            Check(vkCreateCommandPool(_device, &poolInfo, IntPtr.Zero, p), "command pool");

        var size = new DescriptorPoolSize { type = DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC, descriptorCount = SubmissionCount * 4 };
        var dpInfo = new DescriptorPoolCreateInfo { sType = STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO, maxSets = SubmissionCount, poolSizeCount = 1, pPoolSizes = &size };
        fixed (ulong* p = &_descriptorPool)
            Check(vkCreateDescriptorPool(_device, &dpInfo, IntPtr.Zero, p), "descriptor pool");

        // Materials' textures: repeat, mipmaps, anisotropic. Text and fine lines on a surface at an angle (a tilted card)
        // stay sharp, as on GL and Metal: up to 8 samples where the device has the feature on.
        var sInfo = new SamplerCreateInfo
        {
            sType = STRUCTURE_TYPE_SAMPLER_CREATE_INFO, magFilter = FILTER_LINEAR, minFilter = FILTER_LINEAR, mipmapMode = SAMPLER_MIPMAP_MODE_LINEAR,
            addressModeU = SAMPLER_ADDRESS_MODE_REPEAT, addressModeV = SAMPLER_ADDRESS_MODE_REPEAT, addressModeW = SAMPLER_ADDRESS_MODE_REPEAT,
            maxLod = 16, anisotropyEnable = view.VkSamplerAnisotropy ? 1u : 0u, maxAnisotropy = view.VkSamplerAnisotropy ? 8 : 1,
        };
        fixed (ulong* p = &_sampler)
            Check(vkCreateSampler(_device, &sInfo, IntPtr.Zero, p), "sampler");
        // The slots' children, as 2D effects sample: linear, clamped, no mipmaps.
        sInfo = new SamplerCreateInfo
        {
            sType = STRUCTURE_TYPE_SAMPLER_CREATE_INFO, magFilter = FILTER_LINEAR, minFilter = FILTER_LINEAR, mipmapMode = SAMPLER_MIPMAP_MODE_NEAREST,
            addressModeU = SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE, addressModeV = SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE, addressModeW = SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE,
        };
        fixed (ulong* p = &_childSampler)
            Check(vkCreateSampler(_device, &sInfo, IntPtr.Zero, p), "sampler");
        // The shadow maps, compared.
        var filter = linearShadows ? FILTER_LINEAR : FILTER_NEAREST;
        sInfo = new SamplerCreateInfo
        {
            sType = STRUCTURE_TYPE_SAMPLER_CREATE_INFO, magFilter = filter, minFilter = filter, mipmapMode = SAMPLER_MIPMAP_MODE_NEAREST,
            addressModeU = SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE, addressModeV = SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE, addressModeW = SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE,
            compareEnable = 1, compareOp = COMPARE_OP_LESS_OR_EQUAL,
        };
        fixed (ulong* p = &_shadowSampler)
            Check(vkCreateSampler(_device, &sInfo, IntPtr.Zero, p), "sampler");
        // A panorama: around in x (the seam), clamped at the poles, its mipmaps blended.
        sInfo = new SamplerCreateInfo
        {
            sType = STRUCTURE_TYPE_SAMPLER_CREATE_INFO, magFilter = FILTER_LINEAR, minFilter = FILTER_LINEAR, mipmapMode = SAMPLER_MIPMAP_MODE_LINEAR,
            addressModeU = SAMPLER_ADDRESS_MODE_REPEAT, addressModeV = SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE, addressModeW = SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE,
            maxLod = 16,
        };
        fixed (ulong* p = &_envSampler)
            Check(vkCreateSampler(_device, &sInfo, IntPtr.Zero, p), "sampler");
        // What thin glass shows behind it: clamped, its mipmaps blended (rough glass reads the small ones).
        sInfo.addressModeU = SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE;
        fixed (ulong* p = &_behindSampler)
            Check(vkCreateSampler(_device, &sInfo, IntPtr.Zero, p), "sampler");

        _slots = new Submission[SubmissionCount];
        _nextSlot = 0;
        // Programs are built on their own threads when something first needs them (Soon), none ahead.
        _blob = null;
        _white = UploadTexture(new Image3D(1, 1, [255, 255, 255, 255]));
        _blankDepth = DepthMap(1);
    }

    uint MemoryType(uint bits, uint flags)
    {
        for (var i = 0; i < _memoryTypes.Length; i++)
            if ((bits & (1u << i)) != 0 && (_memoryTypes[i] & flags) == flags)
                return (uint)i;
        // Lazily allocated memory is a saving where it exists (tile GPUs), not a need.
        if ((flags & MEMORY_PROPERTY_LAZILY_ALLOCATED_BIT) != 0)
            return MemoryType(bits, flags & ~MEMORY_PROPERTY_LAZILY_ALLOCATED_BIT);
        if ((flags & MEMORY_PROPERTY_DEVICE_LOCAL_BIT) != 0)
            return MemoryType(bits, flags & ~MEMORY_PROPERTY_DEVICE_LOCAL_BIT);
        throw new InvalidOperationException("no memory type");
    }

    ulong Allocate(MemoryRequirements req, uint flags)
    {
        var info = new MemoryAllocateInfo { sType = STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO, allocationSize = req.size, memoryTypeIndex = MemoryType(req.memoryTypeBits, flags) };
        ulong memory;
        Check(vkAllocateMemory(_device, &info, IntPtr.Zero, &memory), "memory");
        return memory;
    }

    ulong HostBuffer(ulong size, uint usage, out ulong memory, out byte* mapped)
    {
        var info = new BufferCreateInfo { sType = STRUCTURE_TYPE_BUFFER_CREATE_INFO, size = size, usage = usage };
        ulong buffer;
        Check(vkCreateBuffer(_device, &info, IntPtr.Zero, &buffer), "buffer");
        MemoryRequirements req;
        vkGetBufferMemoryRequirements(_device, buffer, &req);
        memory = Allocate(req, MEMORY_PROPERTY_HOST_VISIBLE_BIT | MEMORY_PROPERTY_HOST_COHERENT_BIT);
        Check(vkBindBufferMemory(_device, buffer, memory, 0), "bind buffer");
        void* data;
        Check(vkMapMemory(_device, memory, 0, ~0ul, 0, &data), "map");
        mapped = (byte*)data;
        return buffer;
    }

    /// <summary>The sample counts (2, 4 as bits) both this color format and our depth format can be drawn with.</summary>
    uint MsaaCounts(uint format)
    {
        ImageFormatProperties color, depth;
        var usage = IMAGE_USAGE_TRANSIENT_ATTACHMENT_BIT;
        if (vkGetPhysicalDeviceImageFormatProperties(_physical, format, IMAGE_TYPE_2D, IMAGE_TILING_OPTIMAL, IMAGE_USAGE_COLOR_ATTACHMENT_BIT | usage, 0, &color) != SUCCESS
            || vkGetPhysicalDeviceImageFormatProperties(_physical, _depthFormat, IMAGE_TYPE_2D, IMAGE_TILING_OPTIMAL, IMAGE_USAGE_DEPTH_STENCIL_ATTACHMENT_BIT | usage, 0, &depth) != SUCCESS)
            return 0;
        return color.sampleCounts & depth.sampleCounts & 6;
    }

    /// <summary>The sample count the device offers for <paramref name="wanted"/> (0, 2, 4): itself, else the other
    /// multisampled one, else 1.</summary>
    uint SampleCount(int wanted, bool hdr = false, bool down = false) => (uint)Math3D.SampleChoice(hdr ? _hdrMsaa : _msaaCounts, wanted, down);

    /// <summary>The scene's pass at a sample count: <paramref name="target"/> 0 into the control's image, 1 in half
    /// floats, 2 in half floats with a second target of two half floats (velocity or depth), 3 of four (both); made the
    /// first time it is asked for.</summary>
    ulong ScenePass(uint samples, int target)
    {
        if (target == 0)
            return samples > 1 ? RenderPassMsaa(samples) : _renderPass;
        var i = (target - 1) * 3 + (samples == 1 ? 0 : samples == 2 ? 1 : 2);
        lock (_scenePasses)
        {
            if (_scenePasses[i] == 0)
                _scenePasses[i] = MakeRenderPass(samples, target);
            return _scenePasses[i];
        }
    }

    /// <summary>
    /// The scene's pass in a frame with thin glass, in two parts around the copy of what is behind the glass:
    /// <paramref name="part"/> 1 keeps color and depth, 2 goes on from them. Compatible with <see cref="ScenePass"/>: the
    /// same framebuffers and pipelines.
    /// </summary>
    ulong GlassPass(uint samples, int target, int part)
    {
        ref var pass = ref _glassPasses[(target * 3 + (samples == 1 ? 0 : samples == 2 ? 1 : 2)) * 2 + part - 1];
        if (pass == 0)
            pass = MakeRenderPass(samples, target, part);
        return pass;
    }

    /// <summary>The multisampled render pass of a sample count (2 or 4), made the first time it is asked for.</summary>
    ulong RenderPassMsaa(uint samples)
    {
        var i = samples == 2 ? 0 : 1;
        lock (_renderPassMsaa)
        {
            if (_renderPassMsaa[i] == 0)
                _renderPassMsaa[i] = MakeRenderPass(samples);
            return _renderPassMsaa[i];
        }
    }

    /// <summary>
    /// An image with its memory and view. <paramref name="samples"/> above 1: a multisampled attachment that lives only
    /// during the render pass, in lazily allocated memory where the GPU has it (tile GPUs keep it on chip).
    /// </summary>
    (ulong image, ulong memory, ulong view) Image(uint w, uint h, uint levels, uint format, uint usage, uint aspect, uint samples = 1)
    {
        var info = new ImageCreateInfo
        {
            sType = STRUCTURE_TYPE_IMAGE_CREATE_INFO, imageType = 1, format = format, extent = new Extent3D { width = w, height = h, depth = 1 },
            mipLevels = levels, arrayLayers = 1, samples = samples, usage = usage, initialLayout = IMAGE_LAYOUT_UNDEFINED,
        };
        ulong image;
        Check(vkCreateImage(_device, &info, IntPtr.Zero, &image), "image");
        MemoryRequirements req;
        vkGetImageMemoryRequirements(_device, image, &req);
        var memory = Allocate(req, MEMORY_PROPERTY_DEVICE_LOCAL_BIT | (samples > 1 ? MEMORY_PROPERTY_LAZILY_ALLOCATED_BIT : 0));
        Check(vkBindImageMemory(_device, image, memory, 0), "bind image");
        var vInfo = new ImageViewCreateInfo
        {
            sType = STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO, image = image, viewType = 1, format = format,
            subresourceRange = new ImageSubresourceRange { aspectMask = aspect, levelCount = levels, layerCount = 1 },
        };
        ulong view;
        Check(vkCreateImageView(_device, &vInfo, IntPtr.Zero, &view), "image view");
        return (image, memory, view);
    }

    /// <summary>
    /// The render pass: one sample, the color stored for Skia; or multisampled, the samples resolved into that color
    /// at the end (attachments: multisampled color, depth, then the resolved color). <paramref name="target"/> 1: the
    /// color in half floats, read by the passes after it; 2: the same plus the velocity image (and its resolve) after them.
    /// <paramref name="part"/>: 0 the whole scene, 1 and 2 its two parts around thin glass (<see cref="GlassPass"/>).
    /// </summary>
    ulong MakeRenderPass(uint samples, int target = 0, int part = 0)
    {
        var msaa = samples > 1;
        var format = target == 0 ? FORMAT_R8G8B8A8_UNORM : FORMAT_R16G16B16A16_SFLOAT;
        var attachments = stackalloc AttachmentDescription[5];
        attachments[0] = new AttachmentDescription
        {
            format = format, samples = samples, loadOp = ATTACHMENT_LOAD_OP_CLEAR,
            storeOp = msaa ? ATTACHMENT_STORE_OP_DONT_CARE : ATTACHMENT_STORE_OP_STORE,
            stencilLoadOp = ATTACHMENT_LOAD_OP_DONT_CARE, stencilStoreOp = ATTACHMENT_STORE_OP_DONT_CARE,
            initialLayout = IMAGE_LAYOUT_UNDEFINED, finalLayout = msaa ? IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL : IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
        };
        attachments[1] = new AttachmentDescription
        {
            format = _depthFormat, samples = samples, loadOp = ATTACHMENT_LOAD_OP_CLEAR, storeOp = ATTACHMENT_STORE_OP_DONT_CARE,
            stencilLoadOp = ATTACHMENT_LOAD_OP_DONT_CARE, stencilStoreOp = ATTACHMENT_STORE_OP_DONT_CARE,
            initialLayout = IMAGE_LAYOUT_UNDEFINED, finalLayout = IMAGE_LAYOUT_DEPTH_STENCIL_ATTACHMENT_OPTIMAL,
        };
        attachments[2] = new AttachmentDescription
        {
            format = format, samples = 1, loadOp = ATTACHMENT_LOAD_OP_DONT_CARE, storeOp = ATTACHMENT_STORE_OP_STORE,
            stencilLoadOp = ATTACHMENT_LOAD_OP_DONT_CARE, stencilStoreOp = ATTACHMENT_STORE_OP_DONT_CARE,
            initialLayout = IMAGE_LAYOUT_UNDEFINED, finalLayout = IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
        };
        var count = msaa ? 3u : 2u;
        var colors = stackalloc AttachmentReference[2];
        var resolves = stackalloc AttachmentReference[2];
        colors[0] = new AttachmentReference { attachment = 0, layout = IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL };
        resolves[0] = new AttachmentReference { attachment = 2, layout = IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL };
        var depth = new AttachmentReference { attachment = 1, layout = IMAGE_LAYOUT_DEPTH_STENCIL_ATTACHMENT_OPTIMAL };
        // The second color (velocity, depth; multisampled: resolved as the color is): two half floats, four for both.
        var velocity = target >= 2;
        if (velocity)
        {
            var second = target == 3 ? FORMAT_R16G16B16A16_SFLOAT : FORMAT_R16G16_SFLOAT;
            colors[1] = new AttachmentReference { attachment = count, layout = IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL };
            attachments[count++] = attachments[0] with { format = second };
            if (msaa)
            {
                resolves[1] = new AttachmentReference { attachment = count, layout = IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL };
                attachments[count++] = attachments[2] with { format = second };
            }
        }
        // Around thin glass only what is loaded, stored and left where changes: the rest has to stay equal for the passes
        // to share framebuffers and pipelines, so the copy between them brings its own barriers (CopyBehind).
        if (part == 1)
        {
            for (var i = 0; i < count; i++)
                if (attachments[i].loadOp == ATTACHMENT_LOAD_OP_CLEAR)
                {
                    attachments[i].storeOp = ATTACHMENT_STORE_OP_STORE;
                    if (i != 1)
                        attachments[i].finalLayout = IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL;
                }
            attachments[msaa ? 2 : 0].finalLayout = IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL;
        }
        else if (part == 2)
            for (var i = 0; i < count; i++)
                if (attachments[i].loadOp == ATTACHMENT_LOAD_OP_CLEAR)
                {
                    attachments[i].loadOp = ATTACHMENT_LOAD_OP_LOAD;
                    attachments[i].initialLayout = i == 1 ? IMAGE_LAYOUT_DEPTH_STENCIL_ATTACHMENT_OPTIMAL : IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL;
                }

        var subpass = new SubpassDescription
        {
            pipelineBindPoint = PIPELINE_BIND_POINT_GRAPHICS, colorAttachmentCount = velocity ? 2u : 1u, pColorAttachments = colors, pDepthStencilAttachment = &depth,
            pResolveAttachments = msaa ? resolves : null,
        };
        var draw = PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT | PIPELINE_STAGE_EARLY_FRAGMENT_TESTS_BIT | PIPELINE_STAGE_LATE_FRAGMENT_TESTS_BIT;
        var deps = stackalloc SubpassDependency[2];
        // Before: the previous frame's reads of the image (Skia sampling it) end before it is drawn again.
        deps[0] = new SubpassDependency
        {
            srcSubpass = SUBPASS_EXTERNAL, dstSubpass = 0, srcStageMask = PIPELINE_STAGE_FRAGMENT_SHADER_BIT | draw, dstStageMask = draw,
            dstAccessMask = ACCESS_COLOR_ATTACHMENT_WRITE_BIT | ACCESS_DEPTH_STENCIL_ATTACHMENT_WRITE_BIT,
        };
        // After: Skia's fragment shaders read what we wrote.
        deps[1] = new SubpassDependency
        {
            srcSubpass = 0, dstSubpass = SUBPASS_EXTERNAL,
            srcStageMask = PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT, dstStageMask = PIPELINE_STAGE_FRAGMENT_SHADER_BIT,
            srcAccessMask = ACCESS_COLOR_ATTACHMENT_WRITE_BIT, dstAccessMask = ACCESS_SHADER_READ_BIT,
        };
        var info = new RenderPassCreateInfo
        {
            sType = STRUCTURE_TYPE_RENDER_PASS_CREATE_INFO, attachmentCount = count, pAttachments = attachments, subpassCount = 1, pSubpasses = &subpass,
            dependencyCount = 2, pDependencies = deps,
        };
        ulong pass;
        Check(vkCreateRenderPass(_device, &info, IntPtr.Zero, &pass), "render pass");
        return pass;
    }

    /// <summary>A pass into one color image drawn over whole (a pass after the scene), left for the next pass or Skia to read.</summary>
    ulong MakeColorPass(uint format)
    {
        var color = new AttachmentDescription
        {
            format = format, samples = 1, loadOp = ATTACHMENT_LOAD_OP_DONT_CARE, storeOp = ATTACHMENT_STORE_OP_STORE,
            stencilLoadOp = ATTACHMENT_LOAD_OP_DONT_CARE, stencilStoreOp = ATTACHMENT_STORE_OP_DONT_CARE,
            initialLayout = IMAGE_LAYOUT_UNDEFINED, finalLayout = IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
        };
        var colorRef = new AttachmentReference { attachment = 0, layout = IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL };
        var subpass = new SubpassDescription { pipelineBindPoint = PIPELINE_BIND_POINT_GRAPHICS, colorAttachmentCount = 1, pColorAttachments = &colorRef };
        var deps = stackalloc SubpassDependency[2];
        // Earlier reads of the image (the previous frame's passes, Skia) end before it is drawn again.
        deps[0] = new SubpassDependency
        {
            srcSubpass = SUBPASS_EXTERNAL, dstSubpass = 0, srcStageMask = PIPELINE_STAGE_FRAGMENT_SHADER_BIT | PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT,
            dstStageMask = PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT, dstAccessMask = ACCESS_COLOR_ATTACHMENT_WRITE_BIT,
        };
        // Drawn before the next pass or Skia samples it.
        deps[1] = new SubpassDependency
        {
            srcSubpass = 0, dstSubpass = SUBPASS_EXTERNAL, srcStageMask = PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT, dstStageMask = PIPELINE_STAGE_FRAGMENT_SHADER_BIT,
            srcAccessMask = ACCESS_COLOR_ATTACHMENT_WRITE_BIT, dstAccessMask = ACCESS_SHADER_READ_BIT,
        };
        var info = new RenderPassCreateInfo
        {
            sType = STRUCTURE_TYPE_RENDER_PASS_CREATE_INFO, attachmentCount = 1, pAttachments = &color, subpassCount = 1, pSubpasses = &subpass,
            dependencyCount = 2, pDependencies = deps,
        };
        ulong pass;
        Check(vkCreateRenderPass(_device, &info, IntPtr.Zero, &pass), "post pass");
        return pass;
    }

    /// <summary>
    /// A pass into a pick's one float pixel and its depth, the pixel left ready to copy to the CPU's buffer; drawn twice
    /// per pick, each waiting for the copy of the one before.
    /// </summary>
    ulong MakePickPass()
    {
        var attachments = stackalloc AttachmentDescription[2];
        attachments[0] = new AttachmentDescription
        {
            format = FORMAT_R32G32B32A32_SFLOAT, samples = 1, loadOp = ATTACHMENT_LOAD_OP_CLEAR, storeOp = ATTACHMENT_STORE_OP_STORE,
            stencilLoadOp = ATTACHMENT_LOAD_OP_DONT_CARE, stencilStoreOp = ATTACHMENT_STORE_OP_DONT_CARE,
            initialLayout = IMAGE_LAYOUT_UNDEFINED, finalLayout = IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
        };
        attachments[1] = new AttachmentDescription
        {
            format = _depthFormat, samples = 1, loadOp = ATTACHMENT_LOAD_OP_CLEAR, storeOp = ATTACHMENT_STORE_OP_DONT_CARE,
            stencilLoadOp = ATTACHMENT_LOAD_OP_DONT_CARE, stencilStoreOp = ATTACHMENT_STORE_OP_DONT_CARE,
            initialLayout = IMAGE_LAYOUT_UNDEFINED, finalLayout = IMAGE_LAYOUT_DEPTH_STENCIL_ATTACHMENT_OPTIMAL,
        };
        var color = new AttachmentReference { attachment = 0, layout = IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL };
        var depth = new AttachmentReference { attachment = 1, layout = IMAGE_LAYOUT_DEPTH_STENCIL_ATTACHMENT_OPTIMAL };
        var subpass = new SubpassDescription { pipelineBindPoint = PIPELINE_BIND_POINT_GRAPHICS, colorAttachmentCount = 1, pColorAttachments = &color, pDepthStencilAttachment = &depth };
        var draw = PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT | PIPELINE_STAGE_EARLY_FRAGMENT_TESTS_BIT | PIPELINE_STAGE_LATE_FRAGMENT_TESTS_BIT;
        var deps = stackalloc SubpassDependency[2];
        // Before: the copy of the pass before has read the pixel.
        deps[0] = new SubpassDependency
        {
            srcSubpass = SUBPASS_EXTERNAL, dstSubpass = 0, srcStageMask = PIPELINE_STAGE_TRANSFER_BIT | draw, dstStageMask = draw,
            dstAccessMask = ACCESS_COLOR_ATTACHMENT_WRITE_BIT | ACCESS_DEPTH_STENCIL_ATTACHMENT_WRITE_BIT,
        };
        // After: the pixel is written before it is copied.
        deps[1] = new SubpassDependency
        {
            srcSubpass = 0, dstSubpass = SUBPASS_EXTERNAL, srcStageMask = PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT, dstStageMask = PIPELINE_STAGE_TRANSFER_BIT,
            srcAccessMask = ACCESS_COLOR_ATTACHMENT_WRITE_BIT, dstAccessMask = ACCESS_TRANSFER_READ_BIT,
        };
        var info = new RenderPassCreateInfo
        {
            sType = STRUCTURE_TYPE_RENDER_PASS_CREATE_INFO, attachmentCount = 2, pAttachments = attachments, subpassCount = 1, pSubpasses = &subpass,
            dependencyCount = 2, pDependencies = deps,
        };
        ulong pass;
        Check(vkCreateRenderPass(_device, &info, IntPtr.Zero, &pass), "pick pass");
        return pass;
    }

    /// <summary>A depth-only pass into a shadow map, left ready for the frame's fragment shaders to read.</summary>
    ulong MakeShadowPass()
    {
        var depth = new AttachmentDescription
        {
            format = _shadowFormat, samples = 1, loadOp = ATTACHMENT_LOAD_OP_CLEAR, storeOp = ATTACHMENT_STORE_OP_STORE,
            stencilLoadOp = ATTACHMENT_LOAD_OP_DONT_CARE, stencilStoreOp = ATTACHMENT_STORE_OP_DONT_CARE,
            initialLayout = IMAGE_LAYOUT_UNDEFINED, finalLayout = IMAGE_LAYOUT_DEPTH_STENCIL_READ_ONLY_OPTIMAL,
        };
        var depthRef = new AttachmentReference { attachment = 0, layout = IMAGE_LAYOUT_DEPTH_STENCIL_ATTACHMENT_OPTIMAL };
        var subpass = new SubpassDescription { pipelineBindPoint = PIPELINE_BIND_POINT_GRAPHICS, pDepthStencilAttachment = &depthRef };
        var tests = PIPELINE_STAGE_EARLY_FRAGMENT_TESTS_BIT | PIPELINE_STAGE_LATE_FRAGMENT_TESTS_BIT;
        var deps = stackalloc SubpassDependency[2];
        // The previous frame's reads of the map end before it is drawn again.
        deps[0] = new SubpassDependency
        {
            srcSubpass = SUBPASS_EXTERNAL, dstSubpass = 0, srcStageMask = PIPELINE_STAGE_FRAGMENT_SHADER_BIT, dstStageMask = tests,
            dstAccessMask = ACCESS_DEPTH_STENCIL_ATTACHMENT_WRITE_BIT,
        };
        // The map is written before the frame reads it.
        deps[1] = new SubpassDependency
        {
            srcSubpass = 0, dstSubpass = SUBPASS_EXTERNAL, srcStageMask = tests, dstStageMask = PIPELINE_STAGE_FRAGMENT_SHADER_BIT,
            srcAccessMask = ACCESS_DEPTH_STENCIL_ATTACHMENT_WRITE_BIT, dstAccessMask = ACCESS_SHADER_READ_BIT,
        };
        var info = new RenderPassCreateInfo
        {
            sType = STRUCTURE_TYPE_RENDER_PASS_CREATE_INFO, attachmentCount = 1, pAttachments = &depth, subpassCount = 1, pSubpasses = &subpass,
            dependencyCount = 2, pDependencies = deps,
        };
        ulong pass;
        Check(vkCreateRenderPass(_device, &info, IntPtr.Zero, &pass), "shadow pass");
        return pass;
    }

    #endregion

    #region Programs

    /// <summary>Where translated programs and the pipeline cache are kept: the app's cache folder; null = nothing kept.</summary>
    static readonly Lazy<string> CacheDir = new(() =>
    {
        try
        {
            var dir = Path.Combine(PlatformCanvas.CacheFolder, "drawnui-3d");
            Directory.CreateDirectory(dir);
            return dir;
        }
        catch
        {
            return null;
        }
    });

    const string PipelinesFile = "pipelines.bin";
    static readonly object Saving = new();

    static byte[] ReadPipelines()
    {
        try
        {
            var path = CacheDir.Value == null ? null : Path.Combine(CacheDir.Value, PipelinesFile);
            return path != null && File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Writes the pipeline cache to its file (once a picture is complete, so the next launch starts warm).</summary>
    void SavePipelines(IntPtr device, ulong cache)
    {
        if (CacheDir.Value == null)
            return;
        lock (Saving)
        {
            try
            {
                nuint size;
                if (vkGetPipelineCacheData(device, cache, &size, null) != SUCCESS || size == 0)
                    return;
                var data = new byte[(int)size];
                fixed (byte* p = data)
                    if (vkGetPipelineCacheData(device, cache, &size, p) != SUCCESS)
                        return;
                var path = Path.Combine(CacheDir.Value, PipelinesFile);
                File.WriteAllBytes(path + ".tmp", data.AsSpan(0, (int)size).ToArray());
                File.Move(path + ".tmp", path, true);
            }
            catch (Exception e)
            {
                if (Add3dSettings.LogEnabled)
                    Super.Log($"[SkiaModel3D] pipeline cache: {e.Message}");
            }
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
            var (vs, fs, _) = Programs3D.SlotTexts(slots);
            return (vs, mirror ? fs : fs.Replace("if (u_mirror_fade.x > 0.0)", "if (false)"));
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

    /// <summary>The scene's samples and target (<see cref="ScenePass"/>) programs are asked for.</summary>
    uint _askSamples;
    int _askTarget;
    /// <summary>The app's shaders this device refused, for <see cref="SlotsError"/>.</summary>
    readonly Refused3D _refused = new();
    /// <summary>Not even the program without own shaders builds on this device: no 3D here.</summary>
    bool _broken;
    Func<Slots, Ready3D.Draws, bool> _soon;
    /// <summary>The view draws an outline: its opaque surfaces again, their back sides.</summary>
    bool _askOutline;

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
        var cull = (draws & Ready3D.Draws.DoubleSided) != 0 ? CULL_MODE_NONE : CULL_MODE_BACK_BIT;
        p.Culls |= 1u << (int)cull;
        if ((draws & Ready3D.Draws.Opaque) != 0)
        {
            all &= Soon(p, 0, _askSamples, false, cull, _askTarget);
            if (Prepass)
                all &= Soon(p, 7, _askSamples, false, cull, _askTarget);
            if (_mirrorScene)
                all &= Soon(p, 0, _askSamples, false, cull, _askTarget, true);
            if (_askOutline)
                all &= Soon(p, 0, _askSamples, false, CULL_MODE_FRONT_BIT, _askTarget);
            if (_askOutline && _mirrorScene)
                all &= Soon(p, 0, _askSamples, false, CULL_MODE_FRONT_BIT, _askTarget, true);
        }

        if ((draws & Ready3D.Draws.Blended) != 0)
        {
            all &= Soon(p, 0, _askSamples, true, cull, _askTarget);
            if (_mirrorScene)
                all &= Soon(p, 0, _askSamples, true, cull, _askTarget, true);
        }

        if ((draws & Ready3D.Draws.Shadow) != 0)
            all &= Soon(p, 1, 1, false, cull, 0);
        if ((draws & Ready3D.Draws.Pick) != 0)
            all &= Soon(p, 3, 1, false, cull, 0);
        return all;
    }

    /// <summary>The pipeline is made (<see cref="Pipeline"/>); the first time it starts on a thread of its own.</summary>
    bool Soon(Program p, int kind, uint samples, bool blend, uint cull, int target, bool mirrored = false)
    {
        var key = PipelineKey(kind, samples, blend, cull, target, mirrored);
        if (!p.Asked.TryGetValue(key, out var made))
            p.Asked[key] = made = Task.Run(() =>
            {
                Pipeline(p, kind, samples, blend, cull, target, mirrored);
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
        var all = Soon(p, 2, _askSamples, true, CULL_MODE_NONE, _askTarget);
        // The environment under a mirror floor's reflection has a pipeline of its own.
        if (_mirrorScene && p == _envBack)
            all &= Soon(p, 6, _askSamples, true, CULL_MODE_NONE, _askTarget);
        return all;
    }

    /// <summary>As <see cref="Soon(Program, Ready3D.Draws)"/> for surfaces not known yet: one-sided and two-sided ones.</summary>
    bool EverySoon(Program p, Ready3D.Draws draws)
    {
        (_mirrorScene, _askOutline) = (false, false);
        return Soon(p, draws) & Soon(p, draws | Ready3D.Draws.DoubleSided);
    }

    /// <summary>A program prepared ahead of any frame has every pipeline a frame can ask for, single sampled and at the app's antialias level.</summary>
    bool AllSoon(Program p)
    {
        const Ready3D.Draws every = Ready3D.Draws.Opaque | Ready3D.Draws.Blended | Ready3D.Draws.Shadow | Ready3D.Draws.Pick;
        (_askSamples, _askTarget) = (1, 0);
        var all = EverySoon(p, every);
        _askSamples = SampleCount(Add3dSettings.Samples(null));
        return all & EverySoon(p, every);
    }

    /// <summary>A pipeline was made since <see cref="Later"/> ran.</summary>
    volatile bool _news;
    Task _later;

    /// <summary>
    /// Once a picture is complete, on one thread: the pipelines a first tap needs, and the cache file the next launch
    /// starts with. Before that they would only hold up what the first picture waits for.
    /// </summary>
    void Later()
    {
        if (!_news || _later is { IsCompleted: false })
            return;
        _news = false;
        var surfaces = _programs.Values.Concat(_mirrorPrograms.Values).Where(p => p.Built.IsCompleted && p.Error == null).Select(p => (p, p.Culls)).ToArray();
        var (device, cache) = (_device, _cache);
        _later = Task.Run(() =>
        {
            foreach (var (p, culls) in surfaces)
                foreach (var cull in new[] { CULL_MODE_BACK_BIT, CULL_MODE_NONE })
                    if ((culls & 1u << (int)cull) != 0)
                        Pipeline(p, 3, 1, false, cull);
            SavePipelines(device, cache);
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
        var device = _device;
        program.Built = Task.Run(() =>
        {
            try
            {
                var (vs, fs) = texts();
                program.OwnStreams = vs.Contains("#define DUI_MAP_UV", StringComparison.Ordinal);
                // the default filter here: 4 taps (2 per side), unless the program carries its own count
                if (Taps4 && !Programs3D.HasShadowGrid(fs))
                    fs = fs.Replace("#version 300 es", "#version 300 es\n" + Programs3D.ShadowGridDefines(2).TrimEnd('\n'));
                // The depth pre-pass and the lit pass compute the same position: invariant, or a driver may
                // compile the two pipelines differently and the lit pass misses its own depth (speckles).
                var t = Glsl3D.Translate(Programs3D.WithJoints(vs, MaxJoints).Replace("#version 300 es", "#version 300 es\ninvariant gl_Position;"), fs, CacheDir.Value);
                if (t.Blocks[Glsl3D.VsBlock].Size > BlockRange || t.Blocks[Glsl3D.FsBlock].Size > BlockRange || t.Blocks[Glsl3D.Draw].Size > BlockRange)
                    throw new InvalidOperationException($"the uniforms take more than {BlockRange / 1024} KB");
                program.T = t;
                program.Vs = Module(device, t.Vs);
                program.Fs = Module(device, t.Fs);
                MakeLayouts(device, program);
                Find(program);
                if (prebuild >= 2)
                    Pipeline(program, prebuild + 2, 1, false, CULL_MODE_NONE);
            }
            catch (Exception e)
            {
                program.Error = e.Message;
                Super.Log($"[SkiaModel3D] shader: {e.Message}");
            }
        });
        return program;
    }

    static ulong Module(IntPtr device, uint[] words)
    {
        fixed (uint* p = words)
        {
            var info = new ShaderModuleCreateInfo { sType = STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO, codeSize = (nuint)(words.Length * 4), pCode = p };
            ulong module;
            Check(vkCreateShaderModule(device, &info, IntPtr.Zero, &module), "shader module");
            return module;
        }
    }

    /// <summary>The program's textures (set 1: each an image and, at the next binding, its sampler) and its pipeline layout.</summary>
    void MakeLayouts(IntPtr device, Program program)
    {
        var textures = program.T.Textures;
        var bindings = stackalloc DescriptorSetLayoutBinding[Math.Max(1, textures.Length * 2)];
        for (var i = 0; i < textures.Length; i++)
        {
            var stages = SHADER_STAGE_VERTEX_BIT | SHADER_STAGE_FRAGMENT_BIT;
            bindings[2 * i] = new DescriptorSetLayoutBinding { binding = textures[i].Binding, descriptorType = DESCRIPTOR_TYPE_SAMPLED_IMAGE, descriptorCount = 1, stageFlags = stages };
            bindings[2 * i + 1] = new DescriptorSetLayoutBinding { binding = textures[i].Binding + 1, descriptorType = DESCRIPTOR_TYPE_SAMPLER, descriptorCount = 1, stageFlags = stages };
        }
        var info = new DescriptorSetLayoutCreateInfo { sType = STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO, bindingCount = (uint)textures.Length * 2, pBindings = bindings };
        ulong setLayout;
        Check(vkCreateDescriptorSetLayout(device, &info, IntPtr.Zero, &setLayout), "set layout");
        program.SetLayout = setLayout;
        var layouts = stackalloc ulong[] { _uniformsLayout, setLayout };
        var pInfo = new PipelineLayoutCreateInfo { sType = STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO, setLayoutCount = 2, pSetLayouts = layouts };
        ulong layout;
        Check(vkCreatePipelineLayout(device, &pInfo, IntPtr.Zero, &layout), "pipeline layout");
        program.Layout = layout;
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

    static int PipelineKey(int kind, uint samples, bool blend, uint cull, int target, bool mirrored) => kind | (int)samples << 3 | (blend ? 1 << 6 : 0) | (int)cull << 7 | target << 9 | (mirrored ? 1 << 11 : 0);

    /// <summary>
    /// The pipeline of a program for a pass (0 the frame, 1 a shadow map, 2 the shadow floor, 3 a pick, 4 a pass after
    /// the scene into a half-float level, 5 the last one into the control's image) at a sample count, blended or not,
    /// with a cull mode, into the scene's <paramref name="target"/> (<see cref="ScenePass"/>): made the first time it is asked for.
    /// <paramref name="mirrored"/>: a mirror floor's view, which turns the triangles.
    /// </summary>
    ulong Pipeline(Program program, int kind, uint samples, bool blend, uint cull, int target = 0, bool mirrored = false)
    {
        var key = PipelineKey(kind, samples, blend, cull, target, mirrored);
        lock (program.Pipelines)
            if (program.Pipelines.TryGetValue(key, out var made))
                return made;
        var post = kind is 4 or 5;
        // 6: the environment under a mirror floor's reflection, drawn where it left the frame uncovered, at any depth.
        var under = kind == 6;
        var renderPass = kind switch { 1 => _shadowPass, 3 => _pickPass, 4 => _postLevelPass, 5 => _postOutputPass, _ => ScenePass(samples, target) };
        if (renderPass == 0)
            return 0;
        var main = stackalloc byte[] { (byte)'m', (byte)'a', (byte)'i', (byte)'n', 0 };
        var stages = stackalloc PipelineShaderStageCreateInfo[2];
        stages[0] = new PipelineShaderStageCreateInfo { sType = STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO, stage = SHADER_STAGE_VERTEX_BIT, module = program.Vs, pName = main };
        stages[1] = new PipelineShaderStageCreateInfo { sType = STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO, stage = SHADER_STAGE_FRAGMENT_BIT, module = program.Fs, pName = main };
        var ground = kind is 2 or 6;
        // A pass after the scene: a triangle made from the vertex index, over the whole frame, no depth.
        var streams = post ? 0u : ground ? 1u : Streams;
        var bindings = stackalloc VertexInputBindingDescription[Streams + OwnStreams];
        var attributes = stackalloc VertexInputAttributeDescription[Streams + 9];
        for (uint i = 0; i < streams; i++)
        {
            bindings[i] = new VertexInputBindingDescription { binding = i, stride = Strides[i] };
            attributes[i] = new VertexInputAttributeDescription { location = i, binding = i, format = Formats[i] };
        }
        var bindingCount = streams;
        var attributeCount = streams;
        // A mesh's objects: one row each (InstanceInputs), one row for a draw of one.
        if (streams == Streams && program.OwnStreams)
        {
            for (uint i = Streams; i < Streams + OwnStreams; i++)
            {
                bindings[bindingCount++] = new VertexInputBindingDescription { binding = i, stride = 16 };
                attributes[attributeCount++] = new VertexInputAttributeDescription { location = i, binding = i, format = FORMAT_R32G32B32A32_SFLOAT };
            }
        }
        else if (streams == Streams)
        {
            bindings[bindingCount++] = new VertexInputBindingDescription { binding = Streams, stride = InstanceStride, inputRate = VERTEX_INPUT_RATE_INSTANCE };
            foreach (var (location, offset) in InstanceInputs)
                attributes[attributeCount++] = new VertexInputAttributeDescription
                {
                    location = location, binding = Streams, format = location == 15 ? FORMAT_R32G32B32_SFLOAT : FORMAT_R32G32B32A32_SFLOAT, offset = offset,
                };
        }
        var vertexInput = new PipelineVertexInputStateCreateInfo
        {
            sType = STRUCTURE_TYPE_PIPELINE_VERTEX_INPUT_STATE_CREATE_INFO, vertexBindingDescriptionCount = bindingCount, pVertexBindingDescriptions = bindings,
            vertexAttributeDescriptionCount = attributeCount, pVertexAttributeDescriptions = attributes,
        };
        var assembly = new PipelineInputAssemblyStateCreateInfo
        {
            sType = STRUCTURE_TYPE_PIPELINE_INPUT_ASSEMBLY_STATE_CREATE_INFO, topology = ground ? PRIMITIVE_TOPOLOGY_TRIANGLE_STRIP : PRIMITIVE_TOPOLOGY_TRIANGLE_LIST,
        };
        var viewport = new PipelineViewportStateCreateInfo { sType = STRUCTURE_TYPE_PIPELINE_VIEWPORT_STATE_CREATE_INFO, viewportCount = 1, scissorCount = 1 };
        var shadow = kind == 1;
        // The image keeps GL's row order (shown bottom-left first), so GL's counter-clockwise front faces are clockwise
        // in Vulkan's framebuffer space (counter-clockwise in a mirror floor's view: the shaders light the side they are told is the front). A shadow map keeps the surfaces' depth a little behind (GL's glPolygonOffset(1.5, 4)).
        var raster = new PipelineRasterizationStateCreateInfo
        {
            sType = STRUCTURE_TYPE_PIPELINE_RASTERIZATION_STATE_CREATE_INFO, cullMode = cull, frontFace = mirrored ? FRONT_FACE_COUNTER_CLOCKWISE : FRONT_FACE_CLOCKWISE, lineWidth = 1,
            depthBiasEnable = shadow ? 1u : 0u, depthBiasConstantFactor = 4, depthBiasSlopeFactor = 1.5f,
        };
        var multisample = new PipelineMultisampleStateCreateInfo { sType = STRUCTURE_TYPE_PIPELINE_MULTISAMPLE_STATE_CREATE_INFO, rasterizationSamples = shadow || post ? 1 : samples };
        var depth = new PipelineDepthStencilStateCreateInfo
        {
            sType = STRUCTURE_TYPE_PIPELINE_DEPTH_STENCIL_STATE_CREATE_INFO, depthTestEnable = post || under ? 0u : 1u, depthWriteEnable = blend || post ? 0u : 1u, depthCompareOp = Prepass && kind == 0 ? COMPARE_OP_LESS_OR_EQUAL : COMPARE_OP_LESS,
            maxDepthBounds = 1,
        };
        // Motion blur's frame: the velocity image blends as the color (a blended surface writes none: 0 with alpha 0).
        var attachments = stackalloc PipelineColorBlendAttachmentState[2];
        attachments[0] = attachments[1] = new PipelineColorBlendAttachmentState
        {
            blendEnable = blend ? 1u : 0u, srcColorBlendFactor = under ? BLEND_FACTOR_ONE_MINUS_DST_ALPHA : BLEND_FACTOR_ONE, dstColorBlendFactor = under ? BLEND_FACTOR_ONE : BLEND_FACTOR_ONE_MINUS_SRC_ALPHA, colorBlendOp = BLEND_OP_ADD,
            srcAlphaBlendFactor = under ? BLEND_FACTOR_ONE_MINUS_DST_ALPHA : BLEND_FACTOR_ONE, dstAlphaBlendFactor = under ? BLEND_FACTOR_ONE : BLEND_FACTOR_ONE_MINUS_SRC_ALPHA, alphaBlendOp = BLEND_OP_ADD, colorWriteMask = kind == 7 ? 0u : COLOR_COMPONENT_ALL,
        };
        var colorBlend = new PipelineColorBlendStateCreateInfo
        {
            sType = STRUCTURE_TYPE_PIPELINE_COLOR_BLEND_STATE_CREATE_INFO, attachmentCount = shadow ? 0u : target >= 2 && kind is 0 or 2 or 6 or 7 ? 2u : 1u, pAttachments = attachments,
        };
        var dynamic = stackalloc uint[] { DYNAMIC_STATE_VIEWPORT, DYNAMIC_STATE_SCISSOR };
        var dynamicState = new PipelineDynamicStateCreateInfo { sType = STRUCTURE_TYPE_PIPELINE_DYNAMIC_STATE_CREATE_INFO, dynamicStateCount = 2, pDynamicStates = dynamic };
        var info = new GraphicsPipelineCreateInfo
        {
            sType = STRUCTURE_TYPE_GRAPHICS_PIPELINE_CREATE_INFO, stageCount = kind == 7 ? 1u : 2u, pStages = stages, pVertexInputState = &vertexInput,
            pInputAssemblyState = &assembly, pViewportState = &viewport, pRasterizationState = &raster, pMultisampleState = &multisample,
            pDepthStencilState = &depth, pColorBlendState = &colorBlend, pDynamicState = &dynamicState, layout = program.Layout,
            renderPass = renderPass, basePipelineIndex = -1,
        };
        ulong pipeline;
        var result = vkCreateGraphicsPipelines(_device, _cache, 1, &info, IntPtr.Zero, &pipeline);
        if (result != SUCCESS)
        {
            if (!program.PipelineSaid)
                Super.Log($"[SkiaModel3D] pipeline failed ({result})");
            program.PipelineSaid = true;
            pipeline = 0;
        }
        lock (program.Pipelines)
            program.Pipelines[key] = pipeline;
        return pipeline;
    }

    #endregion

    #region Uploads

    /// <summary>
    /// Records and submits one command buffer, for uploads: what is submitted after it sees what it did. Its data is
    /// freed when its slot is used again.
    /// </summary>
    void OneShot(ulong staging, ulong stagingMemory, Action<IntPtr> record)
    {
        var slot = NextSlot();
        (slot.Staging, slot.StagingMemory) = (staging, stagingMemory);
        record(slot.Commands);
        Check(vkEndCommandBuffer(slot.Commands), "end");
        Submit(slot);
    }

    /// <summary>One RGBA image as a mipmapped texture, a piece of it at a time (<see cref="UploadTime"/>); true = it is complete.</summary>
    bool UploadTexture(Image3D source, ref GpuTexture texture)
    {
        var w = (uint)source.Width;
        var h = (uint)source.Height;
        var levels = (uint)Math.Floor(Math.Log2(Math.Max(w, h))) + 1;
        var first = texture == null;
        if (first)
        {
            var (made, memory, view) = Image(w, h, levels, FORMAT_R8G8B8A8_UNORM,
                IMAGE_USAGE_SAMPLED_BIT | IMAGE_USAGE_TRANSFER_DST_BIT | IMAGE_USAGE_TRANSFER_SRC_BIT, IMAGE_ASPECT_COLOR_BIT);
            texture = new GpuTexture { Image = made, Memory = memory, View = view };
            _uploadedTextures.Add(texture);
        }

        var (row, rows) = (texture.Row, UploadTime.Rows(source, texture.Row));
        var bytes = (long)rows * w * 4;
        var staging = HostBuffer((ulong)bytes, BUFFER_USAGE_TRANSFER_SRC_BIT, out var stagingMemory, out var mapped);
        fixed (byte* p = source.Rgba)
            Buffer.MemoryCopy(p + (long)row * w * 4, mapped, bytes, bytes);
        GC.KeepAlive(source);

        var image = texture.Image;
        var last = row + rows == source.Height;
        OneShot(staging, stagingMemory, cb =>
        {
            if (first)
                Barrier(cb, image, 0, levels, IMAGE_LAYOUT_UNDEFINED, IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 0, ACCESS_TRANSFER_WRITE_BIT,
                    PIPELINE_STAGE_TOP_OF_PIPE_BIT, PIPELINE_STAGE_TRANSFER_BIT);
            var copy = new BufferImageCopy
            {
                imageSubresource = new ImageSubresourceLayers { aspectMask = IMAGE_ASPECT_COLOR_BIT, layerCount = 1 },
                imageOffset = new Offset3D { y = row },
                imageExtent = new Extent3D { width = w, height = (uint)rows, depth = 1 },
            };
            vkCmdCopyBufferToImage(cb, staging, image, IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 1, &copy);
            if (last)
                Mipmaps(cb, image, (int)w, (int)h, levels);
        });
        texture.Row = row + rows;
        return last;
    }

    /// <summary>A small picture as a texture, at once.</summary>
    GpuTexture UploadTexture(Image3D source)
    {
        GpuTexture texture = null;
        while (!UploadTexture(source, ref texture))
        {
        }

        return texture;
    }

    /// <summary>The changes of a primitive's animated shapes as a texture the vertex shader reads texel by texel, 2048 wide (<see cref="Primitive3D.Deltas"/>).</summary>
    GpuTexture UploadDeltas(Vector4[] deltas)
    {
        var (w, h) = (2048u, (uint)(deltas.Length / 2048));
        var (image, memory, view) = Image(w, h, 1, FORMAT_R32G32B32A32_SFLOAT, IMAGE_USAGE_SAMPLED_BIT | IMAGE_USAGE_TRANSFER_DST_BIT, IMAGE_ASPECT_COLOR_BIT);
        var bytes = (long)w * h * sizeof(Vector4);
        var staging = HostBuffer((ulong)bytes, BUFFER_USAGE_TRANSFER_SRC_BIT, out var stagingMemory, out var mapped);
        fixed (Vector4* source = deltas)
            Buffer.MemoryCopy(source, mapped, bytes, bytes);
        OneShot(staging, stagingMemory, cb =>
        {
            Barrier(cb, image, 0, 1, IMAGE_LAYOUT_UNDEFINED, IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 0, ACCESS_TRANSFER_WRITE_BIT,
                PIPELINE_STAGE_TOP_OF_PIPE_BIT, PIPELINE_STAGE_TRANSFER_BIT);
            var copy = new BufferImageCopy
            {
                imageSubresource = new ImageSubresourceLayers { aspectMask = IMAGE_ASPECT_COLOR_BIT, layerCount = 1 },
                imageExtent = new Extent3D { width = w, height = h, depth = 1 },
            };
            vkCmdCopyBufferToImage(cb, staging, image, IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 1, &copy);
            Barrier(cb, image, 0, 1, IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                ACCESS_TRANSFER_WRITE_BIT, ACCESS_SHADER_READ_BIT, PIPELINE_STAGE_TRANSFER_BIT, PIPELINE_STAGE_VERTEX_SHADER_BIT);
        });
        return new GpuTexture { Image = image, Memory = memory, View = view };
    }

    /// <summary>A panorama's textures (half floats: its levels as mipmaps, its rough bands), uploaded the first time; null = none.</summary>
    (GpuTexture Levels, GpuTexture Rough) EnvTextures(EnvData data)
    {
        if (data == null)
            return default;
        if (_envs.TryGetValue(data.Id, out var have))
            return have;
        GpuTexture Upload((int W, int H, ushort[] Px)[] levels)
        {
            var count = (uint)levels.Length;
            var (image, memory, view) = Image((uint)levels[0].W, (uint)levels[0].H, count, FORMAT_R16G16B16A16_SFLOAT,
                IMAGE_USAGE_SAMPLED_BIT | IMAGE_USAGE_TRANSFER_DST_BIT, IMAGE_ASPECT_COLOR_BIT);
            var bytes = 0L;
            foreach (var l in levels)
                bytes += l.Px.Length * 2L;
            var staging = HostBuffer((ulong)bytes, BUFFER_USAGE_TRANSFER_SRC_BIT, out var stagingMemory, out var mapped);
            var copies = new BufferImageCopy[count];
            var at = 0L;
            for (var k = 0; k < levels.Length; k++)
            {
                var n = levels[k].Px.Length * 2L;
                fixed (ushort* px = levels[k].Px)
                    Buffer.MemoryCopy(px, mapped + at, n, n);
                copies[k] = new BufferImageCopy
                {
                    bufferOffset = (ulong)at, imageSubresource = new ImageSubresourceLayers { aspectMask = IMAGE_ASPECT_COLOR_BIT, mipLevel = (uint)k, layerCount = 1 },
                    imageExtent = new Extent3D { width = (uint)levels[k].W, height = (uint)levels[k].H, depth = 1 },
                };
                at += n;
            }
            OneShot(staging, stagingMemory, cb =>
            {
                Barrier(cb, image, 0, count, IMAGE_LAYOUT_UNDEFINED, IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 0, ACCESS_TRANSFER_WRITE_BIT,
                    PIPELINE_STAGE_TOP_OF_PIPE_BIT, PIPELINE_STAGE_TRANSFER_BIT);
                fixed (BufferImageCopy* c = copies)
                    vkCmdCopyBufferToImage(cb, staging, image, IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, count, c);
                Barrier(cb, image, 0, count, IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                    ACCESS_TRANSFER_WRITE_BIT, ACCESS_SHADER_READ_BIT, PIPELINE_STAGE_TRANSFER_BIT, PIPELINE_STAGE_FRAGMENT_SHADER_BIT);
            });
            var texture = new GpuTexture { Image = image, Memory = memory, View = view };
            _uploadedTextures.Add(texture);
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

    /// <summary>A square shadow map, cleared to far and ready to be read (what a map not drawn shows).</summary>
    GpuTexture DepthMap(int size)
    {
        var (image, memory, view) = Image((uint)size, (uint)size, 1, _shadowFormat,
            IMAGE_USAGE_DEPTH_STENCIL_ATTACHMENT_BIT | IMAGE_USAGE_SAMPLED_BIT | IMAGE_USAGE_TRANSFER_DST_BIT, IMAGE_ASPECT_DEPTH_BIT);
        OneShot(0, 0, cb =>
        {
            var range = new ImageSubresourceRange { aspectMask = IMAGE_ASPECT_DEPTH_BIT, levelCount = 1, layerCount = 1 };
            var barrier = new ImageMemoryBarrier
            {
                sType = STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER, dstAccessMask = ACCESS_TRANSFER_WRITE_BIT, oldLayout = IMAGE_LAYOUT_UNDEFINED,
                newLayout = IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, srcQueueFamilyIndex = QUEUE_FAMILY_IGNORED, dstQueueFamilyIndex = QUEUE_FAMILY_IGNORED,
                image = image, subresourceRange = range,
            };
            vkCmdPipelineBarrier(cb, PIPELINE_STAGE_TOP_OF_PIPE_BIT, PIPELINE_STAGE_TRANSFER_BIT, 0, 0, IntPtr.Zero, 0, IntPtr.Zero, 1, &barrier);
            var far = new ClearDepthStencilValue { depth = 1 };
            vkCmdClearDepthStencilImage(cb, image, IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, &far, 1, &range);
            barrier.srcAccessMask = ACCESS_TRANSFER_WRITE_BIT;
            barrier.dstAccessMask = ACCESS_SHADER_READ_BIT;
            barrier.oldLayout = IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL;
            barrier.newLayout = IMAGE_LAYOUT_DEPTH_STENCIL_READ_ONLY_OPTIMAL;
            vkCmdPipelineBarrier(cb, PIPELINE_STAGE_TRANSFER_BIT, PIPELINE_STAGE_FRAGMENT_SHADER_BIT, 0, 0, IntPtr.Zero, 0, IntPtr.Zero, 1, &barrier);
        });
        return new GpuTexture { Image = image, Memory = memory, View = view };
    }

    /// <summary>
    /// An image's mipmaps, each level blitted from the one above, as glGenerateMipmap: from all levels ready to be written
    /// (the first one written) to all ready to be read.
    /// </summary>
    static void Mipmaps(IntPtr cb, ulong image, int w, int h, uint levels)
    {
        int mw = w, mh = h;
        for (uint level = 1; level < levels; level++)
        {
            Barrier(cb, image, level - 1, 1, IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
                ACCESS_TRANSFER_WRITE_BIT, ACCESS_TRANSFER_READ_BIT, PIPELINE_STAGE_TRANSFER_BIT, PIPELINE_STAGE_TRANSFER_BIT);
            var blit = new ImageBlit
            {
                srcSubresource = new ImageSubresourceLayers { aspectMask = IMAGE_ASPECT_COLOR_BIT, mipLevel = level - 1, layerCount = 1 },
                src1 = new Offset3D { x = mw, y = mh, z = 1 },
                dstSubresource = new ImageSubresourceLayers { aspectMask = IMAGE_ASPECT_COLOR_BIT, mipLevel = level, layerCount = 1 },
                dst1 = new Offset3D { x = Math.Max(1, mw / 2), y = Math.Max(1, mh / 2), z = 1 },
            };
            vkCmdBlitImage(cb, image, IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, image, IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 1, &blit, FILTER_LINEAR);
            Barrier(cb, image, level - 1, 1, IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                ACCESS_TRANSFER_READ_BIT, ACCESS_SHADER_READ_BIT, PIPELINE_STAGE_TRANSFER_BIT, PIPELINE_STAGE_FRAGMENT_SHADER_BIT);
            mw = Math.Max(1, mw / 2);
            mh = Math.Max(1, mh / 2);
        }
        Barrier(cb, image, levels - 1, 1, IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
            ACCESS_TRANSFER_WRITE_BIT, ACCESS_SHADER_READ_BIT, PIPELINE_STAGE_TRANSFER_BIT, PIPELINE_STAGE_FRAGMENT_SHADER_BIT);
    }

    static void Barrier(IntPtr cb, ulong image, uint level, uint levels, uint from, uint to, uint srcAccess, uint dstAccess, uint srcStage, uint dstStage)
    {
        var barrier = new ImageMemoryBarrier
        {
            sType = STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER, srcAccessMask = srcAccess, dstAccessMask = dstAccess, oldLayout = from, newLayout = to,
            srcQueueFamilyIndex = QUEUE_FAMILY_IGNORED, dstQueueFamilyIndex = QUEUE_FAMILY_IGNORED, image = image,
            subresourceRange = new ImageSubresourceRange { aspectMask = IMAGE_ASPECT_COLOR_BIT, baseMipLevel = level, levelCount = levels, layerCount = 1 },
        };
        vkCmdPipelineBarrier(cb, srcStage, dstStage, 0, 0, IntPtr.Zero, 0, IntPtr.Zero, 1, &barrier);
    }

    static ulong Align16(ulong v) => (v + 15) & ~15ul;

    static ulong BytesOf(Primitive3D p)
    {
        var n = (ulong)p.Positions.Length;
        return Align16(n * 12) * 3 + Align16(n * 8) + Align16(n * 16) * 3 + Align16((ulong)p.Indices.Length * 4) + (p.HasOwnStreams ? Align16(n * 16) * OwnStreams : 0);
    }

    /// <summary>Writes a surface's vertices and triangles from <paramref name="at"/> on; the offsets of its streams (<see cref="GpuModel.Offsets"/>).</summary>
    static ulong[] Write(Primitive3D p, byte* mapped, ref ulong at)
    {
        var next = at;
        // Streams a primitive lacks get the values GL's generic attributes give (uv, joints and tangents 0, weight 1
        // on the first joint).
        ulong Put<T>(T[] data, int count, T fill) where T : unmanaged
        {
            var start = next;
            var dst = (T*)(mapped + start);
            if (data != null && data.Length == count)
                fixed (T* src = data)
                    Buffer.MemoryCopy(src, dst, (long)count * sizeof(T), (long)count * sizeof(T));
            else
                for (var i = 0; i < count; i++)
                    dst[i] = fill;
            next = Align16(start + (ulong)(count * sizeof(T)));
            return start;
        }

        var n = p.Positions.Length;
        ulong[] offsets =
        [
            Put(p.Positions, n, Vector3.Zero),
            Put(p.Normals, n, Vector3.Zero),
            Put(p.Uvs, n, Vector2.Zero),
            Put(p.Joints, n, Vector4.Zero),
            Put(p.Weights, n, new Vector4(1, 0, 0, 0)),
            Put(p.OutlineDirections(), n, Vector3.Zero),
            Put(p.Tangents, n, Vector4.Zero),
            Put(p.Indices, p.Indices.Length, 0u),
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
        ulong total = 0;
        foreach (var primitives in scene.Meshes)
        foreach (var p in primitives)
            total += BytesOf(p);

        var model = new GpuModel
        {
            Textures = new GpuTexture[scene.Images.Length],
            Offsets = scene.Meshes.Select(m => new ulong[m.Length][]).ToArray(),
            Counts = scene.Meshes.Select(m => new int[m.Length]).ToArray(),
            Lods = scene.Meshes.Select(m => new LodBuffer[m.Length]).ToArray(),
        };
        model.Buffer = HostBuffer(Math.Max(16, total), BUFFER_USAGE_VERTEX_BUFFER_BIT | BUFFER_USAGE_INDEX_BUFFER_BIT, out model.Memory, out model.Mapped);
        model.Skip(scene);
        _uploadedModels.Add(model);
        return model;
    }

    /// <summary>The next piece of a model: some rows of a picture, or a surface.</summary>
    void Upload(Scene3D scene, GpuModel model)
    {
        if (model.Image < scene.Images.Length)
        {
            if (UploadTexture(scene.Images[model.Image], ref model.Textures[model.Image]))
                model.Image++;
        }
        else
        {
            var (m, k) = (model.Mesh, model.Surface);
            var p = scene.Meshes[m][k];
            model.Offsets[m][k] = Write(p, model.Mapped, ref model.At);
            model.Counts[m][k] = p.Indices.Length;
            if (p.TargetCount > 0)
            {
                var deltas = UploadDeltas(p.Deltas);
                _uploadedTextures.Add(deltas);
                (model.Morph ??= new())[p] = deltas;
            }

            model.Next(scene);
        }

        if (model.Complete(scene))
            Lod3D.Start(scene);
    }

    readonly UploadTime _uploads = new();

    /// <summary>For levels of detail, apart from the models: a crowd is drawn in them from its first picture on.</summary>
    readonly UploadTime _levelUploads = new();
    Func<Scene3D, bool> _modelSoon;
    Func<Image3D, bool> _imageSoon;

    /// <summary>Hands over the texture of an image as far as this frame has time; true = it can be drawn.</summary>
    bool ImageSoon(Image3D image) => ImageSoon(image, false);

    bool ImageSoon(Image3D image, bool now)
    {
        _images.TryGetValue(image, out var texture);
        while (texture == null || texture.Row < image.Height)
        {
            if (!now && !_uploads.Left())
                return false;
            var first = texture == null;
            UploadTexture(image, ref texture);
            if (first)
                _images.AddOrUpdate(image, texture);
            _uploads.Done();
        }

        return true;
    }

    /// <summary>The texture of an image put on a material or given to a slot, uploaded before the first frame that draws it.</summary>
    GpuTexture ImageTexture(Image3D image)
    {
        if (!_images.TryGetValue(image, out var texture) || texture.Row < image.Height)
        {
            ImageSoon(image, true);
            _images.TryGetValue(image, out texture);
        }

        return texture;
    }

    /// <summary>A linear color as 8-bit sRGB (how images are stored), alpha as it is, packed RGBA.</summary>
    static uint Srgb8(Vector4 c)
    {
        static uint E(float v) => (uint)MathF.Round(MathF.Pow(Math.Clamp(v, 0, 1), 1 / 2.2f) * 255);
        return E(c.X) | E(c.Y) << 8 | E(c.Z) << 16 | (uint)MathF.Round(Math.Clamp(c.W, 0, 1) * 255) << 24;
    }

    /// <summary>A 1 x 1 texture of this color (sRGB), made the first time.</summary>
    GpuTexture ColorTexture(Vector4 color)
    {
        var key = Srgb8(color);
        if (!_colorTextures.TryGetValue(key, out var t))
        {
            t = UploadTexture(new Image3D(1, 1, BitConverter.GetBytes(key)));
            _colorTextures[key] = t;
        }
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

    /// <summary>The scene's target (<see cref="ScenePass"/>) with these effects.</summary>
    static int TargetOf(bool hdr, bool motion, bool depth) => !hdr ? 0 : motion && depth ? 3 : motion || depth ? 2 : 1;

    VkTarget EnsureTarget(GRContext gr, RenderTarget target, int w, int h, int samplesWanted, bool hdr, bool motion, bool ao, bool shafts, bool glass, bool down,
        PostChain3D chain, bool lens)
    {
        var samples = (int)SampleCount(samplesWanted, hdr, down);
        var scales = chain?.Scales ?? [];
        var t = target.Native as VkTarget;
        var old = t;
        if (t != null && t.Owner != this)
        {
            // The control moved to another canvas: its old objects are freed by the old canvas.
            Release(target);
            t = null;
        }
        // A new window draws with a new Skia context on the same device: the image made for the old context is
        // made again for this one (its own Vulkan images are made again with it).
        if (t != null && t.Device == _device && target.Width == w && target.Height == h && t.Samples == samples && target.Image != null
            && target.Context == gr && t.Hdr == hdr && t.Motion == motion && t.Ao == ao && t.Shafts == shafts && t.Glass == glass
            && (t.Gather.Frame != 0) == lens && t.Scales.AsSpan().SequenceEqual(scales))
            return t;
        // A pick the old target still waited for: the CPU ray answers it.
        if (old?.Pending is { } lost)
        {
            old.Pending = null;
            Renderer3D.Picks.Answered.Add((lost.Request, true, null));
        }
        target.Image?.Dispose();
        target.Image = null;
        if (t != null && t.Device == _device)
        {
            // A resize, or smooth edges switched: the GPU may still read the old images.
            vkQueueWaitIdle(_queue);
            Destroy(t);
        }
        t = new VkTarget { Owner = this, Device = _device };
        target.Native = t;
        target.Context = gr;
        target.ShadowKey = null;
        (t.Color, t.ColorMemory, t.ColorView) = Image((uint)w, (uint)h, 1, FORMAT_R8G8B8A8_UNORM,
            IMAGE_USAGE_COLOR_ATTACHMENT_BIT | IMAGE_USAGE_SAMPLED_BIT | IMAGE_USAGE_TRANSFER_SRC_BIT | IMAGE_USAGE_TRANSFER_DST_BIT, IMAGE_ASPECT_COLOR_BIT);
        MemoryRequirements req;
        vkGetImageMemoryRequirements(_device, t.Color, &req);
        t.ColorSize = req.size;
        t.Samples = samples;
        var msaa = samples > 1;
        (t.Depth, t.DepthMemory, t.DepthView) = Image((uint)w, (uint)h, 1, _depthFormat,
            IMAGE_USAGE_DEPTH_STENCIL_ATTACHMENT_BIT | (msaa && !glass ? IMAGE_USAGE_TRANSIENT_ATTACHMENT_BIT : 0), IMAGE_ASPECT_DEPTH_BIT, (uint)samples);
        if (msaa && !hdr)
            (t.MsaaColor, t.MsaaColorMemory, t.MsaaColorView) = Image((uint)w, (uint)h, 1, FORMAT_R8G8B8A8_UNORM,
                IMAGE_USAGE_COLOR_ATTACHMENT_BIT | (glass ? 0 : IMAGE_USAGE_TRANSIENT_ATTACHMENT_BIT), IMAGE_ASPECT_COLOR_BIT, (uint)samples);
        t.Hdr = hdr;
        t.Motion = motion;
        t.Ao = ao;
        t.Shafts = shafts;
        t.Glass = glass;
        t.SceneImage = t.Color;
        t.Scales = scales;
        // The depth for ambient occlusion, light shafts, depth of field and the app's passes.
        var depth = ao || shafts || lens || chain != null;
        t.Kind = TargetOf(hdr, motion, depth);
        var views = stackalloc ulong[5];
        if (hdr)
            PostFrames(t, w, h, (uint)samples, motion, ao, shafts, lens);
        else
        {
            if (msaa)
            {
                views[0] = t.MsaaColorView;
                views[1] = t.DepthView;
                views[2] = t.ColorView;
            }
            else
            {
                views[0] = t.ColorView;
                views[1] = t.DepthView;
            }
            t.Framebuffer = Frame(ScenePass((uint)samples, 0), views, msaa ? 3u : 2u, w, h);
        }
        if (glass)
        {
            // The glass shader reads up to level 6, at full roughness.
            t.BehindLevels = Math.Min(7, (uint)Math.Floor(Math.Log2(Math.Max(w, h))) + 1);
            var behind = Image((uint)w, (uint)h, t.BehindLevels, hdr ? FORMAT_R16G16B16A16_SFLOAT : FORMAT_R8G8B8A8_UNORM,
                IMAGE_USAGE_SAMPLED_BIT | IMAGE_USAGE_TRANSFER_DST_BIT | IMAGE_USAGE_TRANSFER_SRC_BIT, IMAGE_ASPECT_COLOR_BIT);
            t.PostImages.Add(behind);
            (t.Behind, t.BehindView) = (behind.image, behind.view);
        }
        target.Width = w;
        target.Height = h;

        // Skia samples the image in the layout the render pass leaves it in; the rows are in GL's order, so it is
        // shown bottom-left first like the GL texture.
        var imageInfo = new GRVkImageInfo
        {
            Image = t.Color,
            Alloc = new GRVkAlloc { Memory = t.ColorMemory, Offset = 0, Size = t.ColorSize },
            ImageTiling = 0,
            ImageLayout = IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
            Format = FORMAT_R8G8B8A8_UNORM,
            ImageUsageFlags = IMAGE_USAGE_COLOR_ATTACHMENT_BIT | IMAGE_USAGE_SAMPLED_BIT | IMAGE_USAGE_TRANSFER_SRC_BIT | IMAGE_USAGE_TRANSFER_DST_BIT,
            SampleCount = 1,
            LevelCount = 1,
            CurrentQueueFamily = _family,
            SharingMode = 0,
        };
        using var backend = new GRBackendTexture(w, h, imageInfo);
        target.Image = SKImage.FromTexture(gr, backend, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888, SKAlphaType.Premul);
        return t;
    }

    ulong Frame(ulong pass, ulong* views, uint count, int w, int h)
    {
        var info = new FramebufferCreateInfo
        {
            sType = STRUCTURE_TYPE_FRAMEBUFFER_CREATE_INFO, renderPass = pass, attachmentCount = count, pAttachments = views, width = (uint)w, height = (uint)h, layers = 1,
        };
        ulong frame;
        Check(vkCreateFramebuffer(_device, &info, IntPtr.Zero, &frame), "framebuffer");
        return frame;
    }

    /// <summary>
    /// Bloom's and motion blur's frames: the scene in half floats (multisampled with <paramref name="samples"/>, its depth
    /// the target's) with the velocity image for motion blur, the chain's levels, each half the one before, down to 4
    /// pixels or <see cref="Renderer3D.BloomLevels"/> of them, motion blur's levels, and the last pass's frame into Color.
    /// </summary>
    void PostFrames(VkTarget t, int w, int h, uint samples, bool motion, bool ao, bool shafts, bool lens)
    {
        const uint usage = IMAGE_USAGE_COLOR_ATTACHMENT_BIT | IMAGE_USAGE_SAMPLED_BIT;
        var transient = IMAGE_USAGE_COLOR_ATTACHMENT_BIT | (t.Glass ? 0 : IMAGE_USAGE_TRANSIENT_ATTACHMENT_BIT);
        ulong Make(int iw, int ih, uint format, uint use, uint s = 1)
        {
            var made = Image((uint)iw, (uint)ih, 1, format, use, IMAGE_ASPECT_COLOR_BIT, s);
            t.PostImages.Add(made);
            return made.view;
        }
        VkLevel Level(int lw, int lh)
        {
            var view = Make(lw, lh, FORMAT_R16G16B16A16_SFLOAT, usage);
            var frame = Frame(_postLevelPass, &view, 1, lw, lh);
            t.PostFrames.Add(frame);
            return new VkLevel { View = view, Frame = frame, W = lw, H = lh };
        }
        var msaa = samples > 1;
        var views = stackalloc ulong[5];
        var n = 0u;
        t.Scene = Make(w, h, FORMAT_R16G16B16A16_SFLOAT, usage | (t.Glass ? IMAGE_USAGE_TRANSFER_SRC_BIT : 0));
        t.SceneImage = t.PostImages[^1].Image;
        if (msaa)
        {
            views[n++] = Make(w, h, FORMAT_R16G16B16A16_SFLOAT, transient, samples);
            views[n++] = t.DepthView;
            views[n++] = t.Scene;
        }
        else
        {
            views[n++] = t.Scene;
            views[n++] = t.DepthView;
        }
        // The second target: the velocity, the depth (two half floats) or both (four).
        if (t.Kind >= 2)
        {
            var format = t.Kind == 3 ? FORMAT_R16G16B16A16_SFLOAT : FORMAT_R16G16_SFLOAT;
            t.Second = Make(w, h, format, usage);
            if (msaa)
                views[n++] = Make(w, h, format, transient, samples);
            views[n++] = t.Second;
        }
        t.Framebuffer = Frame(ScenePass(samples, t.Kind), views, n, w, h);
        var color = t.ColorView;
        t.Output = Frame(_postOutputPass, &color, 1, w, h);
        var down = new List<VkLevel>();
        // The chain starts at a quarter of the size: the bright pass's 4 reads cover 4 x 4.
        int sw = w / 2, sh = h / 2;
        while (down.Count < Renderer3D.BloomLevels && sw >= 4 && sh >= 4)
        {
            sw /= 2;
            sh /= 2;
            down.Add(Level(sw, sh));
        }
        t.Down = down.ToArray();
        t.Up = down.Take(Math.Max(0, down.Count - 1)).Select(l => Level(l.W, l.H)).ToArray();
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
            var (qw, qh) = Shafts.Size(w, h);
            t.ShaftsRaw = Level(qw, qh);
            t.ShaftsSmooth = Level(qw, qh);
        }
        t.Extra = t.Scales.Select(by => Level(Math.Max(1, w / by), Math.Max(1, h / by))).ToArray();
        if (lens)
            t.Gather = Level(Math.Max(1, w / 2), Math.Max(1, h / 2));
    }

    /// <summary>The target's shadow maps: <paramref name="count"/> of <paramref name="size"/>, made again when the size changed.</summary>
    void EnsureShadowMaps(VkTarget t, RenderTarget target, int count, int size)
    {
        if (t.ShadowSize != size && t.ShadowMaps.Count > 0)
        {
            vkQueueWaitIdle(_queue);
            DestroyShadowMaps(t);
        }
        t.ShadowSize = size;
        while (t.ShadowMaps.Count < count)
        {
            var map = DepthMap(size);
            var view = map.View;
            var info = new FramebufferCreateInfo
            {
                sType = STRUCTURE_TYPE_FRAMEBUFFER_CREATE_INFO, renderPass = _shadowPass, attachmentCount = 1, pAttachments = &view,
                width = (uint)size, height = (uint)size, layers = 1,
            };
            ulong frame;
            Check(vkCreateFramebuffer(_device, &info, IntPtr.Zero, &frame), "shadow framebuffer");
            t.ShadowMaps.Add((map, frame));
            target.ShadowKey = null;
        }
    }

    void DestroyShadowMaps(VkTarget t)
    {
        foreach (var (map, frame) in t.ShadowMaps)
        {
            vkDestroyFramebuffer(_device, frame, IntPtr.Zero);
            FreeTexture(map);
        }
        t.ShadowMaps.Clear();
    }

    void Destroy(VkTarget t)
    {
        vkDestroyFramebuffer(_device, t.Framebuffer, IntPtr.Zero);
        vkDestroyImageView(_device, t.ColorView, IntPtr.Zero);
        vkDestroyImage(_device, t.Color, IntPtr.Zero);
        vkFreeMemory(_device, t.ColorMemory, IntPtr.Zero);
        vkDestroyImageView(_device, t.DepthView, IntPtr.Zero);
        vkDestroyImage(_device, t.Depth, IntPtr.Zero);
        vkFreeMemory(_device, t.DepthMemory, IntPtr.Zero);
        if (t.MsaaColor != 0)
        {
            vkDestroyImageView(_device, t.MsaaColorView, IntPtr.Zero);
            vkDestroyImage(_device, t.MsaaColor, IntPtr.Zero);
            vkFreeMemory(_device, t.MsaaColorMemory, IntPtr.Zero);
        }
        DestroyShadowMaps(t);
        foreach (var frame in t.PostFrames)
            vkDestroyFramebuffer(_device, frame, IntPtr.Zero);
        if (t.Output != 0)
            vkDestroyFramebuffer(_device, t.Output, IntPtr.Zero);
        foreach (var (image, memory, view) in t.PostImages)
        {
            vkDestroyImageView(_device, view, IntPtr.Zero);
            vkDestroyImage(_device, image, IntPtr.Zero);
            vkFreeMemory(_device, memory, IntPtr.Zero);
        }
        t.PostFrames.Clear();
        t.PostImages.Clear();
        t.Output = 0;
        if (t.PickFrame != 0)
        {
            vkDestroyFramebuffer(_device, t.PickFrame, IntPtr.Zero);
            vkDestroyImageView(_device, t.PickColorView, IntPtr.Zero);
            vkDestroyImage(_device, t.PickColor, IntPtr.Zero);
            vkFreeMemory(_device, t.PickColorMemory, IntPtr.Zero);
            vkDestroyImageView(_device, t.PickDepthView, IntPtr.Zero);
            vkDestroyImage(_device, t.PickDepth, IntPtr.Zero);
            vkFreeMemory(_device, t.PickDepthMemory, IntPtr.Zero);
            vkDestroyBuffer(_device, t.PickBuffer, IntPtr.Zero);
            vkFreeMemory(_device, t.PickBufferMemory, IntPtr.Zero);
            t.PickFrame = 0;
        }
    }

    /// <summary>The target's pick pixel, made the first time; false where the device cannot draw one.</summary>
    bool PickTarget(VkTarget t)
    {
        if (t.PickFrame != 0)
            return true;
        if (_pickPass == 0)
            return false;
        (t.PickColor, t.PickColorMemory, t.PickColorView) = Image(1, 1, 1, FORMAT_R32G32B32A32_SFLOAT, IMAGE_USAGE_COLOR_ATTACHMENT_BIT | IMAGE_USAGE_TRANSFER_SRC_BIT, IMAGE_ASPECT_COLOR_BIT);
        (t.PickDepth, t.PickDepthMemory, t.PickDepthView) = Image(1, 1, 1, _depthFormat, IMAGE_USAGE_DEPTH_STENCIL_ATTACHMENT_BIT, IMAGE_ASPECT_DEPTH_BIT);
        var views = stackalloc ulong[] { t.PickColorView, t.PickDepthView };
        var info = new FramebufferCreateInfo
        {
            sType = STRUCTURE_TYPE_FRAMEBUFFER_CREATE_INFO, renderPass = _pickPass, attachmentCount = 2, pAttachments = views, width = 1, height = 1, layers = 1,
        };
        ulong frame;
        Check(vkCreateFramebuffer(_device, &info, IntPtr.Zero, &frame), "pick framebuffer");
        t.PickBuffer = HostBuffer(32, BUFFER_USAGE_TRANSFER_DST_BIT, out t.PickBufferMemory, out t.PickMapped);
        t.PickFrame = frame;
        return true;
    }

    void DeleteReleased()
    {
        lock (_released)
        {
            var waited = false;
            foreach (var target in _released)
            {
                if (target.Native is not VkTarget t || t.Device != _device)
                    continue;
                if (!waited)
                {
                    vkQueueWaitIdle(_queue);
                    waited = true;
                }
                Destroy(t);
                target.Native = null;
            }
            _released.Clear();
        }
    }

    /// <summary>The next slot, its last submission finished, its texture sets' pools emptied; its command buffer reset and begun.</summary>
    Submission NextSlot()
    {
        var index = _nextSlot;
        _nextSlot = (_nextSlot + 1) % SubmissionCount;
        var slot = _slots[index];
        if (slot == null)
        {
            slot = new Submission();
            var alloc = new CommandBufferAllocateInfo { sType = STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO, commandPool = _pool, commandBufferCount = 1 };
            IntPtr cb;
            Check(vkAllocateCommandBuffers(_device, &alloc, &cb), "command buffer");
            slot.Commands = cb;
            var fInfo = new FenceCreateInfo { sType = STRUCTURE_TYPE_FENCE_CREATE_INFO, flags = FENCE_CREATE_SIGNALED_BIT };
            ulong created;
            Check(vkCreateFence(_device, &fInfo, IntPtr.Zero, &created), "fence");
            slot.Fence = created;
            _slots[index] = slot;
        }
        var fence = slot.Fence;
        // Some older Mali drivers end an endless wait with TIMEOUT when a signal reaches the thread, as .NET's garbage
        // collector sends. The GPU may still use the slot's buffers then: wait again.
        while (vkWaitForFences(_device, 1, &fence, 1, ulong.MaxValue) == TIMEOUT)
        {
        }

        vkResetFences(_device, 1, &fence);
        if (GpuTimes && slot.Stamped > 0)
            ReadTimes(slot);
        if (slot.Staging != 0)
        {
            vkDestroyBuffer(_device, slot.Staging, IntPtr.Zero);
            vkFreeMemory(_device, slot.StagingMemory, IntPtr.Zero);
            slot.Staging = slot.StagingMemory = 0;
        }

        slot.Serial++;
        FreeStreams(false);
        foreach (var pool in slot.Pools)
            vkResetDescriptorPool(_device, pool, 0);
        vkResetCommandBuffer(slot.Commands, 0);
        var begin = new CommandBufferBeginInfo { sType = STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO, flags = COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT };
        Check(vkBeginCommandBuffer(slot.Commands, &begin), "begin");
        return slot;
    }

    /// <summary>DRAWNUI_3D_DEBUG=gputimes: the GPU time of each pass, averaged over 60 frames, in the log (as Rust's debug.drawnui.gputimes).</summary>
    static readonly bool GpuTimes = Environment.GetEnvironmentVariable("DRAWNUI_3D_DEBUG")?.Contains("gputimes") == true;
    const int TimeStamps = 8;
    float _tickNs;
    /// <summary>A tick in ms; devices that report no period (0) get thousands of ticks.</summary>
    double Tick => _tickNs > 0 ? _tickNs / 1e6 : 1e-3;
    readonly double[] _timeSums = new double[TimeStamps];
    int _timeFrames;

    /// <summary>Writes a stamp after the work recorded so far (the first: before any).</summary>
    void Stamp(IntPtr cb, Submission slot)
    {
        if (!GpuTimes)
            return;
        if (slot.Stamped == 0)
        {
            if (slot.Times == 0)
            {
                var info = stackalloc byte[32];
                new Span<byte>(info, 32).Clear();
                *(uint*)info = 11; // VK_STRUCTURE_TYPE_QUERY_POOL_CREATE_INFO
                *(uint*)(info + 20) = 2; // VK_QUERY_TYPE_TIMESTAMP
                *(uint*)(info + 24) = TimeStamps;
                ulong pool;
                Check(vkCreateQueryPool(_device, info, IntPtr.Zero, &pool), "query pool");
                slot.Times = pool;
            }
            vkCmdResetQueryPool(cb, slot.Times, 0, TimeStamps);
            vkCmdWriteTimestamp(cb, 0x1, slot.Times, 0); // top of pipe
            slot.Stamped = 1;
            return;
        }
        if (slot.Stamped < TimeStamps)
            vkCmdWriteTimestamp(cb, 0x2000, slot.Times, (uint)slot.Stamped++); // bottom of pipe
    }

    void ReadTimes(Submission slot)
    {
        var stamps = stackalloc ulong[TimeStamps];
        if (vkGetQueryPoolResults(_device, slot.Times, 0, (uint)slot.Stamped, (nuint)(slot.Stamped * 8), stamps, 8, 1) == 0)
        {
            for (var k = 1; k < slot.Stamped; k++)
                _timeSums[k] += (stamps[k] - stamps[k - 1]) * Tick;
            _timeSums[0] += (stamps[slot.Stamped - 1] - stamps[0]) * Tick;
            if (++_timeFrames == 60)
            {
                if (Add3dSettings.LogEnabled)
                    DrawnUi.Draw.Super.Log($"[Add3d gputimes] {(_tickNs > 0 ? "ms" : "k ticks")}: total {_timeSums[0] / 60:0.00} | shadows {_timeSums[1] / 60:0.00} | scene {_timeSums[2] / 60:0.00} | after {_timeSums[3] / 60:0.00}");

                Array.Clear(_timeSums);
                _timeFrames = 0;
            }
        }
        slot.Stamped = 0;
    }

    void Submit(Submission slot)
    {
        var cb = slot.Commands;
        var submit = new SubmitInfo { sType = STRUCTURE_TYPE_SUBMIT_INFO, commandBufferCount = 1, pCommandBuffers = &cb };
        Check(vkQueueSubmit(_queue, 1, &submit, slot.Fence), "submit");
    }

    /// <summary>A slot's uniform buffer holds at least <paramref name="size"/> bytes (grows, rarely, between submissions).</summary>
    void EnsureUniforms(Submission slot, ulong size)
    {
        if (slot.Size >= size)
            return;
        if (slot.Buffer != 0)
        {
            vkDestroyBuffer(_device, slot.Buffer, IntPtr.Zero);
            vkFreeMemory(_device, slot.Memory, IntPtr.Zero);
        }
        var grown = Math.Max(Math.Max(size, slot.Size * 2), 64 * 1024);
        slot.Buffer = HostBuffer(grown, BUFFER_USAGE_UNIFORM_BUFFER_BIT | BUFFER_USAGE_VERTEX_BUFFER_BIT, out var uniformMemory, out var uniformMapped);
        slot.Memory = uniformMemory;
        slot.Mapped = uniformMapped;
        slot.Size = grown;
        if (slot.Set == 0)
        {
            var layout = _uniformsLayout;
            var alloc = new DescriptorSetAllocateInfo { sType = STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO, descriptorPool = _descriptorPool, descriptorSetCount = 1, pSetLayouts = &layout };
            ulong set;
            Check(vkAllocateDescriptorSets(_device, &alloc, &set), "uniforms set");
            slot.Set = set;
        }
        var infos = stackalloc DescriptorBufferInfo[4];
        infos[Glsl3D.VsBlock] = new DescriptorBufferInfo { buffer = slot.Buffer, range = BlockRange };
        infos[Glsl3D.FsBlock] = new DescriptorBufferInfo { buffer = slot.Buffer, range = BlockRange };
        infos[Glsl3D.Joints] = new DescriptorBufferInfo { buffer = slot.Buffer, range = JointBytes };
        infos[Glsl3D.Draw] = new DescriptorBufferInfo { buffer = slot.Buffer, range = BlockRange };
        var writes = stackalloc WriteDescriptorSet[4];
        for (uint i = 0; i < 4; i++)
            writes[i] = new WriteDescriptorSet
            {
                sType = STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, dstSet = slot.Set, dstBinding = i, descriptorCount = 1,
                descriptorType = DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC, pBufferInfo = &infos[i],
            };
        vkUpdateDescriptorSets(_device, 4, writes, 0, IntPtr.Zero);
    }

    /// <summary>A texture set of <paramref name="layout"/> for the slot, from its pools (a new pool when they are full).</summary>
    ulong TextureSet(Submission slot, ulong layout)
    {
        var info = new DescriptorSetAllocateInfo { sType = STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO, descriptorSetCount = 1, pSetLayouts = &layout };
        ulong set;
        if (slot.Pools.Count > 0)
        {
            info.descriptorPool = slot.Pools[^1];
            if (vkAllocateDescriptorSets(_device, &info, &set) == SUCCESS)
                return set;
        }
        var sizes = stackalloc DescriptorPoolSize[2];
        sizes[0] = new DescriptorPoolSize { type = DESCRIPTOR_TYPE_SAMPLED_IMAGE, descriptorCount = 2048 };
        sizes[1] = new DescriptorPoolSize { type = DESCRIPTOR_TYPE_SAMPLER, descriptorCount = 2048 };
        var pInfo = new DescriptorPoolCreateInfo { sType = STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO, maxSets = 256, poolSizeCount = 2, pPoolSizes = sizes };
        ulong pool;
        Check(vkCreateDescriptorPool(_device, &pInfo, IntPtr.Zero, &pool), "texture pool");
        slot.Pools.Add(pool);
        info.descriptorPool = pool;
        Check(vkAllocateDescriptorSets(_device, &info, &set), "texture set");
        return set;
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

    void AddTexture(ulong view, uint layout, ulong sampler)
    {
        if (_textureCount + 2 > _textures.Length)
            Array.Resize(ref _textures, _textures.Length * 2);
        _textures[_textureCount++] = new DescriptorImageInfo { imageView = view, imageLayout = layout };
        _textures[_textureCount++] = new DescriptorImageInfo { sampler = sampler };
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

    void Render(VkTarget t, RenderTarget target, RenderItem[] items, int count, in RenderStyle style, Slots slots, int casting, int grid, in Matrix4x4 viewProj, int w, int h)
    {
        var shaders = style.Shaders;
        var shadows = style.Shadows;
        var casters = shadows?.Casters ?? Array.Empty<Caster>();
        _lastSlots = null;
        _env = EnvTextures(style.Env);
        var envBack = style.Env != null && style.Environment is { Background: true } ? EnvBackground() : null;
        var post = t.Hdr ? PostPrograms(style.Bloom != null, style.MotionBlur != null) : null;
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

        // A pick drawn earlier: answered once its submission finished, never waited for.
        var picks = Renderer3D.Picks;
        if (t.Pending is { } pending && (pending.Slot.Serial != pending.Serial || vkGetFenceStatus(_device, pending.Slot.Fence) == SUCCESS))
        {
            t.Pending = null;
            new ReadOnlySpan<float>(t.PickMapped, 8).CopyTo(_pickRead);
            picks.Answered.Add((pending.Request, false, Picked.From(pending.Surfaces, _pickRead)));
        }
        // A pick asked now: drawn after the frame into one float pixel. Busy with an earlier one: the control asks again
        // next frame; no float pixel here: the CPU ray answers it.
        PickRequest? pick = null;
        if (style.Pick is { } request)
        {
            if (t.Pending != null)
                picks.Taken = false;
            else if (!PickTarget(t))
            {
                picks.Taken = true;
                picks.Answered.Add((request, true, null));
            }
            else
                pick = request;
        }
        _pickSurfaces = pick != null ? new List<(int, int, int)>() : null;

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
        if (pick is { } asked)
        {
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
                AddTexture(_env.Levels.View, IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL, _envSampler);
            envAt = _draws.Count;
            _draws.Add(new DrawCall
            {
                Program = b, Map = -1, Kind = 2, Blend = true, Cull = CULL_MODE_NONE, VsOffset = vsAt, FsOffset = fsAt, JointsOffset = noJoints,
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
            for (var o = 0; o < count; o++)
                // Snow and rain are never picked: a tap goes through them.
            {
                if (v == opaqueView && o == 0)
                    firstOpaque = _draws.Count;
                if ((list[v].Pick is not (1 or 2) || items[o].Key != Particles3D.Key) && !(list[v].Pick == 3 && items[o].Blob))
                    Surfaces(t, items[o], list[v], v, style, slots, imageSize, casting, w, h);
            }
            // The view's instanced draws read their objects' rows.
            foreach (var (d, rows) in _groups.Values)
            {
                var call = _draws[d];
                call.Instances = Push(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(rows)));
                call.Copies = (uint)(rows.Count / (InstanceStride / 4));
                _draws[d] = call;
                rows.Clear();
                _rowLists.Push(rows);
            }
            _groups.Clear();
            _lastRows = null;
            // The depth pre-pass: the view's opaque surfaces again, before them, depth only (the same uniforms and rows).
            if (Prepass && v == opaqueView && firstOpaque >= 0)
            {
                var end = _draws.Count;
                _depthDraws.Clear();
                for (var k = firstOpaque; k < end; k++)
                    if (_draws[k] is { Kind: 0, Cut: false } d)
                        _depthDraws.Add(d with { Kind = 7, Twin = k + 1 });
                for (var j = 0; j < _depthDraws.Count; j++)
                    _depthDraws[j] = _depthDraws[j] with { Twin = _depthDraws[j].Twin + _depthDraws.Count };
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
            var vp = viewProj;
            Put(vs, fs, g.ViewProj, vp);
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
                AddTexture(k < casting ? t.ShadowMaps[k].Map.View : _blankDepth.View, IMAGE_LAYOUT_DEPTH_STENCIL_READ_ONLY_OPTIMAL, _shadowSampler);
            }
            _draws.Add(new DrawCall
            {
                Program = g, Map = -1, Kind = 2, Blend = true, Cull = CULL_MODE_NONE, VsOffset = vsAt, FsOffset = fsAt, JointsOffset = noJoints,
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
                Program = g, Map = -1, Kind = 2, Blend = true, Cull = CULL_MODE_NONE, VsOffset = vsAt, FsOffset = fsAt, JointsOffset = noJoints,
                TexStart = _textureCount, TexCount = 0, Corners = corners, Count = (uint)blobs.Corners,
            });
        }

        _postDraws.Clear();
        if (post != null)
            PostPasses(t, post, style, viewProj, w, h);
        Record(t, casting, drawMaps, w, h, pick != null);
        if (pick is { } taken)
        {
            t.Pending = new Picking(taken, _pickSurfaces, _slots[(_nextSlot + SubmissionCount - 1) % SubmissionCount], _slots[(_nextSlot + SubmissionCount - 1) % SubmissionCount].Serial);
            picks.Taken = true;
        }
    }

    /// <summary>A pass after the scene: its uniforms written by <paramref name="values"/>, its textures by name (none matching: blank).</summary>
    void Post(Program p, bool level, ulong frame, int w, int h, Action<Program, Span<byte>, Span<byte>> values,
        string n0, ulong v0, string n1 = null, ulong v1 = 0, string n2 = null, ulong v2 = 0, string n3 = null, ulong v3 = 0, string n4 = null, ulong v4 = 0,
        string n5 = null, ulong v5 = 0, ulong depth = 0, ulong previous = 0, ulong input = 0, ulong focused = 0)
    {
        var vsSize = (int)p.T.Blocks[Glsl3D.VsBlock].Size;
        var fsSize = (int)p.T.Blocks[Glsl3D.FsBlock].Size;
        var vsAt = Push(vsSize);
        var fsAt = Push(fsSize);
        values?.Invoke(p, _staging.AsSpan((int)vsAt, vsSize), _staging.AsSpan((int)fsAt, fsSize));
        var start = _textureCount;
        foreach (var x in p.T.Textures)
        {
            var view = x.Name == n0 ? v0 : x.Name == n1 ? v1 : x.Name == n2 ? v2 : x.Name == n3 ? v3 : x.Name == n4 ? v4 : x.Name == n5 ? v5 :
                x.Name switch
                {
                    "u_dof_depth" => depth,
                    "u_previous" => previous,
                    "u_input" => input,
                    "u_dofed" => focused,
                    _ => 0ul,
                };
            AddTexture(view != 0 ? view : _white.View, IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL, _childSampler);
        }
        _postDraws.Add(new PostDraw { Program = p, Level = level, Frame = frame, W = w, H = h, VsOffset = vsAt, FsOffset = fsAt, TexStart = start, TexCount = _textureCount - start });
    }

    static void Put(Program p, Span<byte> vs, Span<byte> fs, string name, float x, float y = float.NaN)
    {
        Span<float> v = stackalloc float[] { x, y };
        Put(p, vs, fs, name, float.IsNaN(y) ? v[..1] : v);
    }

    /// <summary>The app's passes built on this device, the ones used last at the end. One that failed stays, so it is not built again every frame.</summary>
    readonly List<(string Source, bool Intermediate, Program Program)> _postStages = new();

    /// <summary>Depth of field: its gathering pass, and the last pass that mixes it in without an app's pass.</summary>
    Program _gather, _focused;

    /// <summary>The program of an app's pass, started on its thread the first time; null when its text did not translate.</summary>
    Program PostStage(string source, bool intermediate)
    {
        for (var i = 0; i < _postStages.Count; i++)
        {
            var entry = _postStages[i];
            if (entry.Source != source || entry.Intermediate != intermediate)
                continue;
            _postStages.RemoveAt(i);
            _postStages.Add(entry);
            return entry.Program;
        }
        Program program = null;
        try
        {
            program = Build(Programs3D.PostVs, Programs3D.PostFragment(source, intermediate, new List<Decl>()), false, intermediate ? 2 : 3);
        }
        catch (Exception error)
        {
            Super.Log($"[SkiaModel3D] Vulkan post shader: {error.Message}");
        }
        // More than a chain's 16 passes, so the frame being drawn never loses one of its own.
        if (_postStages.Count >= 32)
        {
            if (_postStages[0].Program is { } old)
            {
                Ready(old);
                vkQueueWaitIdle(_queue);
                Destroy(old);
            }
            _postStages.RemoveAt(0);
        }
        _postStages.Add((source, intermediate, program));
        return program;
    }

    void Destroy(Program p)
    {
        foreach (var pipeline in p.Pipelines.Values)
            vkDestroyPipeline(_device, pipeline, IntPtr.Zero);
        p.Pipelines.Clear();
        vkDestroyPipelineLayout(_device, p.Layout, IntPtr.Zero);
        vkDestroyDescriptorSetLayout(_device, p.SetLayout, IntPtr.Zero);
        vkDestroyShaderModule(_device, p.Vs, IntPtr.Zero);
        vkDestroyShaderModule(_device, p.Fs, IntPtr.Zero);
    }

    /// <summary>What an app's pass and depth of field read: the standard uniforms, the app's own, the camera and the lens.</summary>
    static void PostInputs(Program p, Span<byte> vs, Span<byte> fs, ShaderInputs shaders, int width, int height, Matrix4x4 inverse, bool motion, DepthOfField? lens)
    {
        Put(p, vs, fs, "iResolution", width, height);
        Put(p, vs, fs, "iImageResolution", width, height);
        if (shaders != null)
        {
            Put(p, vs, fs, "iTime", shaders.Time);
            foreach (var (name, values) in shaders.Uniforms)
                if (Array.IndexOf(Standard, name) < 0)
                    Put(p, vs, fs, name, values);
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

    /// <summary>
    /// Depth of field's gathering and the app's passes before the last one (as GL's RunPost); returns the program of the
    /// last pass, null for the usual one. A pass that did not build ends the chain there.
    /// </summary>
    Program RunPost(VkTarget t, PostChain3D chain, ref DepthOfField? lens, ShaderInputs shaders, Matrix4x4 inverse, out ulong previous, out ulong input)
    {
        previous = input = t.Scene;
        // Every pass starts building before the first one is waited for.
        var stages = chain?.Passes.Select((pass, i) => PostStage(pass.Shader, i < chain.Slots.Length)).ToArray();
        if (lens.HasValue)
        {
            if (Ready(Gather()).Error != null)
                lens = null;
            else
            {
                var level = t.Gather;
                var focus = lens;
                Post(_gather, true, level.Frame, level.W, level.H, (p, vs, fs) => PostInputs(p, vs, fs, shaders, level.W, level.H, inverse, t.Motion, focus),
                    "u_scene", t.Scene, depth: t.Second);
            }
        }
        for (var i = 0; i < (stages?.Length ?? 0); i++)
        {
            var stage = stages[i];
            if (stage == null || Ready(stage).Error != null)
                break;
            input = chain.Inputs[i] < 0 ? t.Scene : t.Extra[chain.Inputs[i]].View;
            if (i == chain.Slots.Length)
                return stage;
            var level = t.Extra[chain.Slots[i]];
            var focus = lens;
            Post(stage, true, level.Frame, level.W, level.H, (p, vs, fs) => PostInputs(p, vs, fs, shaders, level.W, level.H, inverse, t.Motion, focus),
                "u_scene", t.Scene, depth: t.Second, previous: previous, input: input);
            previous = level.View;
        }
        if (!lens.HasValue)
            return null;
        return Ready(Focused()).Error == null ? _focused : null;
    }

    /// <summary>
    /// After the scene (as GL's PostPasses): motion blur along the velocity image, the glow's chain down and back up,
    /// then the scene plus its glow, tone mapped, into the control's image.
    /// </summary>
    void PostPasses(VkTarget t, Program[] programs, in RenderStyle style, in Matrix4x4 viewProj, int w, int h)
    {
        var (down, up, last, tiles, near, gather) = (programs[0], programs[1], programs[2], programs[3], programs[4], programs[5]);
        var blurred = style.MotionBlur != null && t.Motion;
        if (blurred)
        {
            var mb = style.MotionBlur.Value;
            var shutter = Math.Clamp(mb.Shutter, 0, 2);
            const int tile = Renderer3D.BlurTile, block = Renderer3D.BlurBlock;
            // The largest move in each block, then in each tile, then in each tile's neighbourhood.
            Post(tiles, true, t.Blocks.Frame, t.Blocks.W, t.Blocks.H, (p, vs, fs) =>
            {
                Put(p, vs, fs, "u_scale", w * shutter, h * shutter);
                Put(p, vs, fs, "u_size", w, h);
                Put(p, vs, fs, "u_tile", block);
                Put(p, vs, fs, "u_step", 2);
                Put(p, vs, fs, "u_max", tile);
            }, "u_velocity", t.Second);
            var blocks = t.Blocks;
            Post(tiles, true, t.Tiles.Frame, t.Tiles.W, t.Tiles.H, (p, vs, fs) =>
            {
                Put(p, vs, fs, "u_scale", 1, 1);
                Put(p, vs, fs, "u_size", blocks.W, blocks.H);
                Put(p, vs, fs, "u_tile", tile / block);
                Put(p, vs, fs, "u_step", 1);
                Put(p, vs, fs, "u_max", tile);
            }, "u_velocity", t.Blocks.View);
            Post(near, true, t.Near.Frame, t.Near.W, t.Near.H, null, "u_tiles", t.Tiles.View);
            Post(gather, true, t.Blurred.Frame, t.Blurred.W, t.Blurred.H, (p, vs, fs) =>
            {
                Put(p, vs, fs, "u_shutter", shutter);
                Put(p, vs, fs, "u_samples", Math.Clamp(mb.Samples, 2, 32));
                Put(p, vs, fs, "u_size", w, h);
            }, "u_scene", t.Scene, "u_velocity", t.Second, "u_near", t.Near.View);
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
            Post(_ao[0], true, t.AoRaw.Frame, t.AoRaw.W, t.AoRaw.H, (p, vs, fs) =>
            {
                Put(p, vs, fs, "u_inverse", MemoryMarshal.CreateReadOnlySpan(ref inverse.M11, 16));
                Put(p, vs, fs, "u_radius", reach);
                Put(p, vs, fs, "u_intensity", intensity);
                Put(p, vs, fs, "u_ba", ba);
            }, "u_depth", t.Second);
            Post(_ao[1], true, t.AoBlurred.Frame, t.AoBlurred.W, t.AoBlurred.H, (p, vs, fs) =>
            {
                Put(p, vs, fs, "u_apart", reach * 0.5f);
                Put(p, vs, fs, "u_dir", 1, 0);
            }, "u_ao", t.AoRaw.View);
            Post(_ao[1], true, t.AoRaw.Frame, t.AoRaw.W, t.AoRaw.H, (p, vs, fs) =>
            {
                Put(p, vs, fs, "u_apart", reach * 0.5f);
                Put(p, vs, fs, "u_dir", 0, 1);
            }, "u_ao", t.AoBlurred.View);
        }
        // Light shafts: the sun's light along each ray toward it at a quarter of the size, then smoothed along the ray.
        var rays = style.LightShafts is { } ls && t.Shafts && _shafts != null ? Shafts.Of(ls, style.Shaders.Lights, style.LightsToWorld, viewProj) : default;
        if (rays.Seen)
        {
            var (ba, aspect) = (t.Motion ? 1 : 0, w / (float)Math.Max(h, 1));
            foreach (var (into, from, index) in new[] { (t.ShaftsRaw, t.Second, 0), (t.ShaftsSmooth, t.ShaftsRaw.View, 1) })
                Post(_shafts, true, into.Frame, into.W, into.H, (p, vs, fs) =>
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
                var (from, fw, fh) = i == 0 ? (t.Scene, w, h) : (t.Down[i - 1].View, t.Down[i - 1].W, t.Down[i - 1].H);
                var threshold = i == 0 ? MathF.Max(bloom.Threshold, 0) : -1;
                Post(down, true, t.Down[i].Frame, t.Down[i].W, t.Down[i].H, (p, vs, fs) =>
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
                Post(up, true, t.Up[i].Frame, t.Up[i].W, t.Up[i].H, (p, vs, fs) =>
                {
                    Put(p, vs, fs, "u_texel", 1f / from.W, 1f / from.H);
                    Put(p, vs, fs, "u_small_gain", gain);
                    Put(p, vs, fs, "u_level_gain", levelGain);
                }, "u_small", from.View, "u_level", t.Down[i].View);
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
        ulong previous = 0, input = 0;
        Program final = null;
        if ((lens.HasValue || style.PostChain != null) && Matrix4x4.Invert(viewProj, out worldFromClip))
            final = RunPost(t, style.PostChain, ref lens, shaders, worldFromClip, out previous, out input);
        Post(final ?? last, false, t.Output, w, h, (p, vs, fs) =>
        {
            if (final != null)
                PostInputs(p, vs, fs, shaders, w, h, worldFromClip, t.Motion, lens);
            Put(p, vs, fs, "u_strength", strength);
            Put(p, vs, fs, "u_tone", tone);
            Put(p, vs, fs, "u_exposure", exposure);
            Put(p, vs, fs, "u_blur", blurred ? 1 : 0);
            Put(p, vs, fs, "u_aa", aa);
            Put(p, vs, fs, "u_ao_on", !ao ? 0 : Renderer3D.AoShowFlag ? 2 : 1);
            Put(p, vs, fs, "u_shafts_on", !rays.Seen ? 0 : Renderer3D.ShaftsShowFlag ? 2 : 1);
            var color = rays.Color;
            Put(p, vs, fs, "u_shafts_color", MemoryMarshal.Cast<Vector3, float>(MemoryMarshal.CreateReadOnlySpan(ref color, 1)));
        }, "u_scene", t.Scene, "u_bloom", glow ? t.Up[0].View : t.Scene, "u_blurred", blurred ? t.Blurred.View : t.Scene, "u_near", blurred ? t.Near.View : t.Scene,
            "u_ao", ao ? t.AoRaw.View : t.Scene, "u_shafts", rays.Seen ? t.ShaftsSmooth.View : t.Scene,
            depth: t.Second, previous: previous, input: input, focused: t.Gather.View);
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

    /// <summary>The camera's eye of the frame being drawn (<see cref="Renderer3D.Eye"/>).</summary>
    Vector4 _eye;

    /// <summary>The last surface's program: a crowd asks for the same one surface after surface.</summary>
    Slots _lastSlots;
    Program _lastProgram;

    /// <summary>The surfaces of one object in one view: their uniforms, textures and draws.</summary>
    void Surfaces(VkTarget t, in RenderItem item, in View view, int index, in RenderStyle style, Slots slots, Vector2 imageSize, int casting, int w, int h)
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
        var frustum = _frustum;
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
                // As GL: unskinned opaque surfaces sharing all but place and color, in the frame or a shadow map.
                var instanced = !NoInstancing && !style.DisableAutoInstance && !(view.Outline && style.OutlineTarget != null) && !skinned && p.TargetCount == 0 && !blend && view.Pick is 0 or 3 && program.T.Instances;
                List<float> rows = null;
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
                    var f = item.Field;
                    var key = new InstanceKey(program, gpu, node.Mesh, k, level, cut, changed.HasRoughness ? changed.Roughness : float.NaN, finish, changed.Image,
                        program.ReadsMaterialImage ? color : default, item.Mouse,
                        new Matrix4x4(f.M11, f.M12, f.M13, f.M14, f.M21, f.M22, f.M23, f.M24, f.M31, f.M32, f.M33, f.M34, 0, 0, 0, 0));
                    // Copies of one model come in a row: the group of the surface before, without a lookup.
                    if (_lastRows != null && key.Equals(_lastKey))
                    {
                        Row(_lastRows, model, color, f, BeforeOf(style, view, item, i, model, false));
                        continue;
                    }
                    if (_groups.TryGetValue(key, out var group))
                    {
                        (_lastKey, _lastRows) = (key, group.Rows);
                        Row(group.Rows, model, color, f, BeforeOf(style, view, item, i, model, false));
                        continue;
                    }
                    rows = _rowLists.Count > 0 ? _rowLists.Pop() : new List<float>();
                    Row(rows, model, color, f, BeforeOf(style, view, item, i, model, false));
                    _groups[key] = (_draws.Count, rows);
                    (_lastKey, _lastRows) = (key, rows);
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
                GpuTexture MapOf(int imageIndex) => material != null && imageIndex >= 0 && imageIndex < gpu.Textures.Length ? gpu.Textures[imageIndex] : null;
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
                var blank = _white.View;
                const uint read = IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL, depthRead = IMAGE_LAYOUT_DEPTH_STENCIL_READ_ONLY_OPTIMAL;
                foreach (var x in program.T.Textures)
                    switch (x.Name)
                    {
                        case "u_texture": AddTexture(texture?.View ?? blank, read, _sampler); break;
                        case "u_normal_map": AddTexture(normalMap?.View ?? blank, read, _sampler); break;
                        case "u_mr_map": AddTexture(mrMap?.View ?? blank, read, _sampler); break;
                        case "u_emissive_map": AddTexture(emissiveMap?.View ?? blank, read, _sampler); break;
                        case "u_occlusion_map": AddTexture(occlusionMap?.View ?? blank, read, _sampler); break;
                        case "u_env": AddTexture(_env.Levels?.View ?? blank, read, _envSampler); break;
                        case "u_env_rough": AddTexture(_env.Rough?.View ?? blank, read, _envSampler); break;
                        case "u_shadow0": AddTexture(view.Map < 0 && view.Pick == 0 && casting > 0 ? t.ShadowMaps[0].Map.View : _blankDepth.View, depthRead, _shadowSampler); break;
                        case "u_shadow1": AddTexture(view.Map < 0 && view.Pick == 0 && casting > 1 ? t.ShadowMaps[1].Map.View : _blankDepth.View, depthRead, _shadowSampler); break;
                        case "u_transmit_map": AddTexture(glass ? t.BehindView : blank, read, glass ? _behindSampler : _sampler); break;
                        case "u_morph_data": AddTexture(gpu.Morph != null && gpu.Morph.TryGetValue(p, out var deltas) ? deltas.View : blank, read, _sampler); break;
                        case "iMaterialImage":
                            AddTexture((texture ?? (_colorTextures.TryGetValue(Srgb8(color), out var own) ? own : null))?.View ?? blank, read, _childSampler);
                            break;
                        default:
                            GpuTexture child = null;
                            if (shaders != null)
                                foreach (var (name, img) in shaders.Images)
                                    if (name == x.Name)
                                        child = ImageTexture(img.Pixels);
                            AddTexture(child?.View ?? blank, read, _childSampler);
                            break;
                    }
                if (view.Pick == 1)
                {
                    _pickSurfaces.Add((item.Key, i, k));
                    Put(vs, fs, dr, program.PickId, (float)_pickSurfaces.Count);
                }
                var picking = view.Pick is 1 or 2;
                var cull = !view.Outline && (material?.DoubleSided ?? false) ? CULL_MODE_NONE : view.Outline ? CULL_MODE_FRONT_BIT : CULL_MODE_BACK_BIT;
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
        return skinned ? camera : item.Before != null && node < item.Before.Length ? item.Before[node] * camera : model * view.ViewProj;
    }

    /// <summary>An object's row of an instanced draw (<see cref="InstanceStride"/>): GL reads matrices by columns, so its rows are System.Numerics' columns.</summary>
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
    /// Records the frame into the next slot and submits it: the shadow maps to draw, the control's frame, then with
    /// <paramref name="picking"/> a pick's two passes, each copied to the target's buffer.
    /// </summary>
    void Record(VkTarget t, int casting, bool drawMaps, int w, int h, bool picking)
    {
        var slot = NextSlot();
        // Room for the last block's whole bound range.
        EnsureUniforms(slot, (ulong)(_used + Math.Max(BlockRange, JointBytes)));
        fixed (byte* src = _staging)
            Buffer.MemoryCopy(src, slot.Mapped, (long)slot.Size, _used);
        var cb = slot.Commands;

        // Each draw's textures (set 1); a draw with the same program and textures as the one before keeps its set.
        var count = _draws.Count;
        var sets = count <= 512 ? stackalloc ulong[count] : new ulong[count];
        var writes = stackalloc WriteDescriptorSet[64];
        for (var k = 0; k < count; k++)
        {
            var d = _draws[k];
            if (d.TexCount == 0 || d.Twin > 0)
                continue;
            if (k > 0 && _draws[k - 1].Twin == 0 && _draws[k - 1].Program == d.Program && SameTextures(_draws[k - 1], d))
            {
                sets[k] = sets[k - 1];
                continue;
            }
            sets[k] = WriteSet(slot, d.Program, d.TexStart, writes);
        }
        for (var k = 0; k < count; k++)
            if (_draws[k].Twin > 0)
                sets[k] = sets[_draws[k].Twin - 1];

        var clears = stackalloc ClearValue[5];
        clears[0] = clears[2] = clears[3] = clears[4] = default;
        clears[1] = new ClearValue { r = 1 };
        Stamp(cb, slot);
        if (drawMaps)
            for (var k = 0; k < casting; k++)
            {
                var size = (uint)t.ShadowSize;
                Begin(cb, _shadowPass, t.ShadowMaps[k].Frame, size, size, 1, clears + 1);
                DrawAll(cb, slot, sets, k, 0, 1);
                vkCmdEndRenderPass(cb);
            }
        Stamp(cb, slot);
        var msaa = t.Samples > 1;
        var target = t.Kind;
        var clearCount = (msaa ? 3u : 2u) + (target >= 2 ? msaa ? 2u : 1u : 0u);
        if (_glassDrawn)
        {
            Begin(cb, GlassPass((uint)t.Samples, target, 1), t.Framebuffer, (uint)w, (uint)h, clearCount, clears);
            DrawAll(cb, slot, sets, -1, 0, (uint)t.Samples, target, 0, _blendedFrom);
            vkCmdEndRenderPass(cb);
            CopyBehind(cb, t, w, h);
            Begin(cb, GlassPass((uint)t.Samples, target, 2), t.Framebuffer, (uint)w, (uint)h, 0, null);
            DrawAll(cb, slot, sets, -1, 0, (uint)t.Samples, target, _blendedFrom);
        }
        else
        {
            Begin(cb, ScenePass((uint)t.Samples, target), t.Framebuffer, (uint)w, (uint)h, clearCount, clears);
            DrawAll(cb, slot, sets, -1, 0, (uint)t.Samples, target);
        }

        vkCmdEndRenderPass(cb);
        Stamp(cb, slot);
        // The passes after the scene: each a triangle over its whole level, the last into the control's image.
        var dynamicOffsets = stackalloc uint[4];
        var uniforms = slot.Set;
        foreach (var d in _postDraws)
        {
            var pipeline = Pipeline(d.Program, d.Level ? 4 : 5, 1, false, CULL_MODE_NONE);
            Begin(cb, d.Level ? _postLevelPass : _postOutputPass, d.Frame, (uint)d.W, (uint)d.H, 0, null);
            if (pipeline != 0)
            {
                vkCmdBindPipeline(cb, PIPELINE_BIND_POINT_GRAPHICS, pipeline);
                dynamicOffsets[Glsl3D.VsBlock] = d.VsOffset;
                dynamicOffsets[Glsl3D.FsBlock] = d.FsOffset;
                dynamicOffsets[Glsl3D.Joints] = 0;
                dynamicOffsets[Glsl3D.Draw] = 0;
                vkCmdBindDescriptorSets(cb, PIPELINE_BIND_POINT_GRAPHICS, d.Program.Layout, 0, 1, &uniforms, 4, dynamicOffsets);
                if (d.TexCount > 0)
                {
                    var set = WriteSet(slot, d.Program, d.TexStart, writes);
                    vkCmdBindDescriptorSets(cb, PIPELINE_BIND_POINT_GRAPHICS, d.Program.Layout, 1, 1, &set, 0, null);
                }
                vkCmdDraw(cb, 3, 1, 0, 0);
            }
            vkCmdEndRenderPass(cb);
        }
        if (picking)
        {
            for (var mode = 1; mode <= 2; mode++)
            {
                Begin(cb, _pickPass, t.PickFrame, 1, 1, 2, clears);
                DrawAll(cb, slot, sets, -1, mode, 1);
                vkCmdEndRenderPass(cb);
                var region = new BufferImageCopy
                {
                    bufferOffset = (ulong)(mode - 1) * 16, imageSubresource = new ImageSubresourceLayers { aspectMask = IMAGE_ASPECT_COLOR_BIT, layerCount = 1 },
                    imageExtent = new Extent3D { width = 1, height = 1, depth = 1 },
                };
                vkCmdCopyImageToBuffer(cb, t.PickColor, IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, t.PickBuffer, 1, &region);
            }
            // The CPU reads the two pixels once the submission finished.
            var toHost = new BufferMemoryBarrier
            {
                sType = STRUCTURE_TYPE_BUFFER_MEMORY_BARRIER, srcAccessMask = ACCESS_TRANSFER_WRITE_BIT, dstAccessMask = ACCESS_HOST_READ_BIT,
                srcQueueFamilyIndex = QUEUE_FAMILY_IGNORED, dstQueueFamilyIndex = QUEUE_FAMILY_IGNORED, buffer = t.PickBuffer, size = ~0ul,
            };
            vkCmdPipelineBarrier(cb, PIPELINE_STAGE_TRANSFER_BIT, PIPELINE_STAGE_HOST_BIT, 0, 0, IntPtr.Zero, 1, (IntPtr)(&toHost), 0, null);
        }
        Stamp(cb, slot);
        Check(vkEndCommandBuffer(cb), "end");
        Submit(slot);
    }

    /// <summary>Copies the scene drawn so far into <see cref="VkTarget.Behind"/> with its mipmaps, between the two parts of the scene's pass (GL's CopyBehind).</summary>
    static void CopyBehind(IntPtr cb, VkTarget t, int w, int h)
    {
        const uint draw = PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT | PIPELINE_STAGE_EARLY_FRAGMENT_TESTS_BIT | PIPELINE_STAGE_LATE_FRAGMENT_TESTS_BIT;
        // What the first part drew, before the copy reads it and the second part goes on over it.
        var drawn = new MemoryBarrier
        {
            sType = STRUCTURE_TYPE_MEMORY_BARRIER, srcAccessMask = ACCESS_COLOR_ATTACHMENT_WRITE_BIT | ACCESS_DEPTH_STENCIL_ATTACHMENT_WRITE_BIT,
            dstAccessMask = ACCESS_TRANSFER_READ_BIT | ACCESS_COLOR_ATTACHMENT_READ_BIT | ACCESS_COLOR_ATTACHMENT_WRITE_BIT
                | ACCESS_DEPTH_STENCIL_ATTACHMENT_READ_BIT | ACCESS_DEPTH_STENCIL_ATTACHMENT_WRITE_BIT,
        };
        vkCmdPipelineBarrier(cb, PIPELINE_STAGE_FRAGMENT_SHADER_BIT | draw, PIPELINE_STAGE_TRANSFER_BIT | draw, 0, 1, (IntPtr)(&drawn), 0, IntPtr.Zero, 0, null);
        // The frame before may still read the old copy.
        Barrier(cb, t.Behind, 0, t.BehindLevels, IMAGE_LAYOUT_UNDEFINED, IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 0, ACCESS_TRANSFER_WRITE_BIT,
            PIPELINE_STAGE_FRAGMENT_SHADER_BIT, PIPELINE_STAGE_TRANSFER_BIT);
        var layers = new ImageSubresourceLayers { aspectMask = IMAGE_ASPECT_COLOR_BIT, layerCount = 1 };
        var end = new Offset3D { x = w, y = h, z = 1 };
        var whole = new ImageBlit { srcSubresource = layers, src1 = end, dstSubresource = layers, dst1 = end };
        vkCmdBlitImage(cb, t.SceneImage, IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, t.Behind, IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 1, &whole, FILTER_NEAREST);
        Mipmaps(cb, t.Behind, w, h, t.BehindLevels);
        // One sample: the second part draws on into this image; multisampled: it resolves into it again.
        if (t.Samples == 1)
            Barrier(cb, t.SceneImage, 0, 1, IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL, 0,
                ACCESS_COLOR_ATTACHMENT_READ_BIT | ACCESS_COLOR_ATTACHMENT_WRITE_BIT, PIPELINE_STAGE_TRANSFER_BIT, PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT);
        else
            Barrier(cb, t.SceneImage, 0, 1, IMAGE_LAYOUT_UNDEFINED, IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL, 0,
                ACCESS_COLOR_ATTACHMENT_WRITE_BIT, PIPELINE_STAGE_TRANSFER_BIT, PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT);
    }

    /// <summary>A texture set of the program for the slot, written from the frame's descriptors at <paramref name="texStart"/>.</summary>
    ulong WriteSet(Submission slot, Program program, int texStart, WriteDescriptorSet* writes)
    {
        var set = TextureSet(slot, program.SetLayout);
        var textures = program.T.Textures;
        fixed (DescriptorImageInfo* infos = _textures)
        {
            var n = 0;
            for (var i = 0; i < textures.Length && n + 2 <= 64; i++)
            {
                writes[n++] = new WriteDescriptorSet
                {
                    sType = STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, dstSet = set, dstBinding = textures[i].Binding, descriptorCount = 1,
                    descriptorType = DESCRIPTOR_TYPE_SAMPLED_IMAGE, pImageInfo = infos + texStart + 2 * i,
                };
                writes[n++] = new WriteDescriptorSet
                {
                    sType = STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, dstSet = set, dstBinding = textures[i].Binding + 1, descriptorCount = 1,
                    descriptorType = DESCRIPTOR_TYPE_SAMPLER, pImageInfo = infos + texStart + 2 * i + 1,
                };
            }
            vkUpdateDescriptorSets(_device, (uint)n, writes, 0, IntPtr.Zero);
        }
        return set;
    }

    bool SameTextures(in DrawCall a, in DrawCall b)
    {
        if (a.TexCount != b.TexCount)
            return false;
        for (var i = 0; i < a.TexCount; i++)
        {
            ref var x = ref _textures[a.TexStart + i];
            ref var y = ref _textures[b.TexStart + i];
            if (x.imageView != y.imageView || x.sampler != y.sampler || x.imageLayout != y.imageLayout)
                return false;
        }
        return true;
    }

    static void Begin(IntPtr cb, ulong pass, ulong frame, uint w, uint h, uint clearCount, ClearValue* clears)
    {
        var begin = new RenderPassBeginInfo
        {
            sType = STRUCTURE_TYPE_RENDER_PASS_BEGIN_INFO, renderPass = pass, framebuffer = frame, width = w, height = h, clearValueCount = clearCount, pClearValues = clears,
        };
        vkCmdBeginRenderPass(cb, &begin, SUBPASS_CONTENTS_INLINE);
        var vp = new Viewport { width = w, height = h, maxDepth = 1 };
        vkCmdSetViewport(cb, 0, 1, &vp);
        var scissor = new Rect2D { width = w, height = h };
        vkCmdSetScissor(cb, 0, 1, &scissor);
    }

    void DrawAll(IntPtr cb, Submission slot, Span<ulong> sets, int map, int pick, uint samples, int target = 0, int from = 0, int to = int.MaxValue)
    {
        ulong bound = 0;
        var buffers = stackalloc ulong[Streams + OwnStreams];
        var offsets = stackalloc ulong[Streams + OwnStreams];
        var dynamicOffsets = stackalloc uint[4];
        var uniforms = slot.Set;
        to = Math.Min(to, _draws.Count);
        for (var k = from; k < to; k++)
        {
            var d = _draws[k];
            if (d.Map != map || d.Pick != pick)
                continue;
            var frame = d.Kind is not (1 or 3);
            var pipeline = Pipeline(d.Program, d.Kind, frame ? samples : 1, d.Blend, d.Cull, frame ? target : 0, d.Mirrored);
            if (pipeline == 0)
                continue;
            if (pipeline != bound)
            {
                vkCmdBindPipeline(cb, PIPELINE_BIND_POINT_GRAPHICS, pipeline);
                bound = pipeline;
            }
            dynamicOffsets[Glsl3D.VsBlock] = d.VsOffset;
            dynamicOffsets[Glsl3D.FsBlock] = d.FsOffset;
            dynamicOffsets[Glsl3D.Joints] = d.JointsOffset;
            dynamicOffsets[Glsl3D.Draw] = d.DrawOffset;
            vkCmdBindDescriptorSets(cb, PIPELINE_BIND_POINT_GRAPHICS, d.Program.Layout, 0, 1, &uniforms, 4, dynamicOffsets);
            if (sets[k] != 0)
            {
                var set = sets[k];
                vkCmdBindDescriptorSets(cb, PIPELINE_BIND_POINT_GRAPHICS, d.Program.Layout, 1, 1, &set, 0, null);
            }
            if (d.Model == null)
            {
                var buffer = slot.Buffer;
                ulong at = d.Corners;
                vkCmdBindVertexBuffers(cb, 0, 1, &buffer, &at);
                vkCmdDraw(cb, d.Count == 0 ? 4 : d.Count, 1, 0, 0);
                continue;
            }
            var lod = d.Level > 0 ? d.Model.Lods[d.Mesh][d.Primitive] : null;
            var streams = lod?.Offsets[d.Level - 1] ?? d.Model.Offsets[d.Mesh][d.Primitive];
            var vertices = lod?.Buffer ?? d.Model.Buffer;
            for (var a = 0; a < Streams; a++)
            {
                buffers[a] = vertices;
                offsets[a] = streams[a];
            }
            var bindings = Streams + 1u;
            if (d.Program.OwnStreams)
            {
                // After the indices' offset.
                bindings = Streams + OwnStreams;
                for (var a = Streams; a < Streams + OwnStreams; a++)
                {
                    buffers[a] = vertices;
                    offsets[a] = streams[a + 1];
                }
            }
            else
            {
                buffers[Streams] = d.Stream == null ? slot.Buffer : InstanceBuffer(d.Stream, slot);
                offsets[Streams] = d.Instances;
            }

            vkCmdBindVertexBuffers(cb, 0, bindings, buffers, offsets);
            vkCmdBindIndexBuffer(cb, vertices, streams[Streams], INDEX_TYPE_UINT32);
            vkCmdDrawIndexed(cb, (uint)(lod?.Counts[d.Level - 1] ?? d.Model.Counts[d.Mesh][d.Primitive]), d.Copies, 0, 0, 0);
        }
    }

    #endregion
}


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
    const int MaxJoints = 64, JointBytes = MaxJoints * 64, SubmissionCount = 32;
    /// <summary>The range each stage's uniform block is bound with (Vulkan guarantees 16 KB).</summary>
    const int BlockRange = 16 * 1024;
    /// <summary>Where a uniform block may start in the buffer: the largest offset alignment Vulkan allows.</summary>
    // ponytail: 256 for every device; read minUniformBufferOffsetAlignment if the padding ever shows in measurements.
    const int Align = 256;
    /// <summary>The vertex streams: positions, normals, texture coordinates, joints, weights, outline normals, tangents.</summary>
    const int Streams = 7;
    static readonly uint[] Strides = { 12, 12, 8, 16, 16, 12, 16 };
    static readonly uint[] Formats = { FORMAT_R32G32B32_SFLOAT, FORMAT_R32G32B32_SFLOAT, FORMAT_R32G32_SFLOAT, FORMAT_R32G32B32A32_SFLOAT, FORMAT_R32G32B32A32_SFLOAT, FORMAT_R32G32B32_SFLOAT, FORMAT_R32G32B32A32_SFLOAT };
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
    }

    /// <summary>A pick on its way back: what it asked, the surfaces its first pass numbered, and the submission that draws it.</summary>
    sealed record Picking(PickRequest Request, List<(int Item, int Node, int Primitive)> Surfaces, Submission Slot, ulong Serial);

    sealed class GpuTexture
    {
        public ulong Image, Memory, View;
    }

    /// <summary>One model on the GPU: its vertex data in one buffer, per mesh, per primitive the offsets of each stream.</summary>
    sealed class GpuModel
    {
        public ulong Buffer, Memory;
        public ulong[][][] Offsets; // [mesh][primitive][0..6 streams, 7 indices]
        public int[][] Counts;
        public GpuTexture[] Textures;
    }

    /// <summary>One submission: its command buffer, its fence, the uniforms its draws read and the pools of their texture sets.</summary>
    sealed class Submission
    {
        public IntPtr Commands;
        public ulong Fence, Buffer, Memory, Set;
        public byte* Mapped;
        public ulong Size;
        public readonly List<ulong> Pools = new();
        /// <summary>Counts the slot's submissions: a pick knows its own is finished once the slot moved on.</summary>
        public ulong Serial;
    }

    /// <summary>Where a uniform is in each stage's block (a uniform both stages read is written in both).</summary>
    struct At
    {
        public bool InVs, InFs;
        public Glsl3D.Member Vs, Fs;
    }

    /// <summary>A program on the device: its two shaders, its blocks and textures, the layout of its textures (set 1) and its pipelines.</summary>
    sealed class Program
    {
        public Task Built;
        /// <summary>Why it did not build; null = it did (or is not finished).</summary>
        public string Error;
        public Glsl3D.Program T;
        public ulong Vs, Fs, SetLayout, Layout;
        /// <summary>An alpha slot: drawn with the blended surfaces.</summary>
        public bool Blend;
        public readonly Dictionary<int, ulong> Pipelines = new();
        public At Model, ViewProj, Pick, PickId, OutlinePass, Outline, Color, Rough, Cut, Maps, NormalScale, Metal, Emissive, Occlusion, Textured,
            Mouse, Field, MaterialIndex, MaterialImageResolution;
        /// <summary>What it reads for one pass (GL's glUseProgram): its blocks' bytes, made once per pass.</summary>
        public byte[] TemplateVs, TemplateFs;
        public int TemplateRun = -1;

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
            return at;
        }
    }

    /// <summary>One surface drawn: its program, its pipeline, its uniform offsets, its textures and what it draws.</summary>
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
        public uint VsOffset, FsOffset, JointsOffset;
        public int TexStart, TexCount;
        public GpuModel Model;
        public int Mesh, Primitive;
        /// <summary>The floor's corners: their offset in the slot's buffer.</summary>
        public uint Corners;
    }

    IntPtr _device, _physical, _queue;
    uint _family;
    uint _depthFormat, _shadowFormat;
    ulong _renderPass, _shadowPass, _pickPass, _uniformsLayout, _pool, _descriptorPool, _sampler, _childSampler, _shadowSampler, _cache;
    /// <summary>Smooth edges: the sample counts (2, 4 as bits) the device offers for our color and depth.</summary>
    uint _msaaCounts;
    /// <summary>The multisampled render passes, 2 then 4 samples, each made the first time something asks for that count.</summary>
    readonly ulong[] _renderPassMsaa = new ulong[2];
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
    readonly List<GpuTexture> _uploadedTextures = new();
    readonly List<RenderTarget> _released = new();
    /// <summary>Programs by their slots; <see cref="Slots.Empty"/> = the plain one.</summary>
    readonly Dictionary<Slots, Program> _programs = new();
    Program _ground;
    readonly Matrix4x4[] _joints = new Matrix4x4[MaxJoints];
    // A frame's draws, uniforms and texture descriptors before they go to its slot (kept: no allocation per frame).
    readonly List<DrawCall> _draws = new();
    byte[] _staging = new byte[64 * 1024];
    int _used;
    DescriptorImageInfo[] _textures = new DescriptorImageInfo[256];
    int _textureCount;
    int _run;
    bool _failed;
    static readonly float[] Identity = IdentityJoints();

    /// <summary>
    /// One renderer per Vulkan device. A device belongs to one canvas at a time, and a closed window's device is kept for
    /// the next window, so the renderer and its objects (pipelines, models, textures, the images of controls freed after
    /// the window closed) go on with the device: made, used and freed only on the render thread of the canvas that
    /// draws with it now.
    /// </summary>
    static readonly Dictionary<IntPtr, VulkanRenderer3D> Renderers = new();

    /// <summary>The renderer each Skia context draws through, for the calls that only know the context (programs asked ahead).</summary>
    static readonly ConditionalWeakTable<GRContext, VulkanRenderer3D> ByContext = new();

    static float[] IdentityJoints()
    {
        var m = new float[MaxJoints * 16];
        for (var j = 0; j < MaxJoints; j++)
            m[j * 16] = m[j * 16 + 5] = m[j * 16 + 10] = m[j * 16 + 15] = 1;
        return m;
    }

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
        foreach (var texture in _uploadedTextures)
            FreeTexture(texture);
        foreach (var model in _uploadedModels)
        {
            vkDestroyBuffer(_device, model.Buffer, IntPtr.Zero);
            vkFreeMemory(_device, model.Memory, IntPtr.Zero);
        }
        _uploadedTextures.Clear();
        _uploadedModels.Clear();
        _colorTextures.Clear();
        _models = new ConditionalWeakTable<Scene3D, GpuModel>();
        _images = new ConditionalWeakTable<Image3D, GpuTexture>();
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
        if ((canvas?.CanvasView as Microsoft.Maui.Controls.View)?.Handler?.PlatformView is not SkiaVulkanTextureView view)
            return null;
        var device = view.VkDevice;
        if (device == IntPtr.Zero)
            return null;
        VulkanRenderer3D renderer;
        lock (Renderers)
            if (!Renderers.TryGetValue(device, out renderer))
                Renderers[device] = renderer = new VulkanRenderer3D();
        ByContext.AddOrUpdate(gr, renderer);
        lock (renderer._gate)
            return renderer.DrawOn(view, gr, target, items, count, style, viewProj, w, h);
    }

    /// <summary>Starts building the program of these slots on its own thread; true when it started just now.</summary>
    public static bool PrepareSlots(GRContext gr, Slots slots)
    {
        if (gr == null || !ByContext.TryGetValue(gr, out var r))
            return false;
        lock (r._gate)
        {
            if (r._device == IntPtr.Zero || r._failed || r._programs.ContainsKey(slots))
                return false;
            r.Start(slots);
            return true;
        }
    }

    /// <summary>Builds the program of these slots now (waits for its thread); why it failed, null when it built.</summary>
    public static string BuildSlots(GRContext gr, Slots slots)
    {
        if (gr == null || !ByContext.TryGetValue(gr, out var r))
            return null;
        lock (r._gate)
            return r._device == IntPtr.Zero || r._failed ? null : r.Get(slots).Error;
    }

    /// <summary>Why the program of these slots did not build; null when it did or is not finished.</summary>
    public static string SlotsError(GRContext gr, Slots slots)
    {
        if (gr == null || !ByContext.TryGetValue(gr, out var r))
            return null;
        lock (r._gate)
            return r._programs.TryGetValue(slots, out var p) && p.Built.IsCompleted ? p.Error : null;
    }

    SKImage DrawOn(SkiaVulkanTextureView view, GRContext gr, RenderTarget target, RenderItem[] items, int count, in RenderStyle style, in Matrix4x4 viewProj, int w, int h)
    {
        if (_failed)
            return null;
        var device = view.VkDevice;
        if (device == IntPtr.Zero)
            return null;
        try
        {
            if (device != _device)
                Init(view);
            if (_released.Count > 0)
                DeleteReleased();
            if (Get(Slots.Empty).Error != null || Ready(_ground).Error != null)
            {
                _failed = true;
                return null;
            }
            var t = EnsureTarget(gr, target, w, h, style.Samples);
            Render(t, target, items, count, style, viewProj, w, h);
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
        _uploadedModels.Clear();
        _uploadedTextures.Clear();
        _colorTextures.Clear();
        _programs.Clear();
        lock (_released)
            _released.Clear();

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

        _msaaCounts = MsaaCounts();
        _renderPass = MakeRenderPass(1);
        Array.Clear(_renderPassMsaa);
        _shadowPass = MakeShadowPass();
        // A pick reads the point and the normal as they are: into a float pixel, where the device can draw one.
        _pickPass = (Features(FORMAT_R32G32B32A32_SFLOAT) & FORMAT_FEATURE_COLOR_ATTACHMENT_BIT) != 0 ? MakePickPass() : 0;

        var uniforms = stackalloc DescriptorSetLayoutBinding[3];
        for (uint b = 0; b < 3; b++)
            uniforms[b] = new DescriptorSetLayoutBinding { binding = b, descriptorType = DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC, descriptorCount = 1, stageFlags = SHADER_STAGE_VERTEX_BIT | SHADER_STAGE_FRAGMENT_BIT };
        var lInfo = new DescriptorSetLayoutCreateInfo { sType = STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO, bindingCount = 3, pBindings = uniforms };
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

        var size = new DescriptorPoolSize { type = DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC, descriptorCount = SubmissionCount * 3 };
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

        _slots = new Submission[SubmissionCount];
        _nextSlot = 0;
        // The plain program and the shadow floor's, built on their own threads while the rest is made.
        Start(Slots.Empty);
        _ground = Build(Programs3D.GroundVs, Programs3D.GroundFs, false, true);
        _white = UploadTexture(new Image3D { Width = 1, Height = 1, Rgba = new byte[] { 255, 255, 255, 255 } });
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

    /// <summary>The sample counts (2, 4 as bits) both our color and our depth format can be drawn with.</summary>
    uint MsaaCounts()
    {
        ImageFormatProperties color, depth;
        var usage = IMAGE_USAGE_TRANSIENT_ATTACHMENT_BIT;
        if (vkGetPhysicalDeviceImageFormatProperties(_physical, FORMAT_R8G8B8A8_UNORM, IMAGE_TYPE_2D, IMAGE_TILING_OPTIMAL, IMAGE_USAGE_COLOR_ATTACHMENT_BIT | usage, 0, &color) != SUCCESS
            || vkGetPhysicalDeviceImageFormatProperties(_physical, _depthFormat, IMAGE_TYPE_2D, IMAGE_TILING_OPTIMAL, IMAGE_USAGE_DEPTH_STENCIL_ATTACHMENT_BIT | usage, 0, &depth) != SUCCESS)
            return 0;
        return color.sampleCounts & depth.sampleCounts & 6;
    }

    /// <summary>The sample count the device offers for <paramref name="wanted"/> (0, 2, 4): itself, else the other
    /// multisampled one, else 1.</summary>
    uint SampleCount(int wanted)
    {
        if (wanted < 2)
            return 1;
        var (asked, other) = wanted == 2 ? (2u, 4u) : (4u, 2u);
        return (_msaaCounts & asked) != 0 ? asked : (_msaaCounts & other) != 0 ? other : 1;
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
    /// at the end (attachments: multisampled color, depth, then the resolved color).
    /// </summary>
    ulong MakeRenderPass(uint samples)
    {
        var msaa = samples > 1;
        var attachments = stackalloc AttachmentDescription[3];
        attachments[0] = new AttachmentDescription
        {
            format = FORMAT_R8G8B8A8_UNORM, samples = samples, loadOp = ATTACHMENT_LOAD_OP_CLEAR,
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
            format = FORMAT_R8G8B8A8_UNORM, samples = 1, loadOp = ATTACHMENT_LOAD_OP_DONT_CARE, storeOp = ATTACHMENT_STORE_OP_STORE,
            stencilLoadOp = ATTACHMENT_LOAD_OP_DONT_CARE, stencilStoreOp = ATTACHMENT_STORE_OP_DONT_CARE,
            initialLayout = IMAGE_LAYOUT_UNDEFINED, finalLayout = IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
        };
        var color = new AttachmentReference { attachment = 0, layout = IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL };
        var depth = new AttachmentReference { attachment = 1, layout = IMAGE_LAYOUT_DEPTH_STENCIL_ATTACHMENT_OPTIMAL };
        var resolve = new AttachmentReference { attachment = 2, layout = IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL };
        var subpass = new SubpassDescription
        {
            pipelineBindPoint = PIPELINE_BIND_POINT_GRAPHICS, colorAttachmentCount = 1, pColorAttachments = &color, pDepthStencilAttachment = &depth,
            pResolveAttachments = msaa ? &resolve : null,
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
            sType = STRUCTURE_TYPE_RENDER_PASS_CREATE_INFO, attachmentCount = msaa ? 3u : 2u, pAttachments = attachments, subpassCount = 1, pSubpasses = &subpass,
            dependencyCount = 2, pDependencies = deps,
        };
        ulong pass;
        Check(vkCreateRenderPass(_device, &info, IntPtr.Zero, &pass), "render pass");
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
            var dir = Path.Combine(Microsoft.Maui.Storage.FileSystem.Current.CacheDirectory, "drawnui-3d");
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

    /// <summary>Writes the pipeline cache to its file (after each build, so the next launch starts warm).</summary>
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
                Super.Log($"[SkiaModel3D] pipeline cache: {e.Message}");
            }
        }
    }

    /// <summary>Starts building the program of these slots on a thread of its own.</summary>
    Program Start(Slots slots)
    {
        if (_programs.TryGetValue(slots, out var program))
            return program;
        var (vs, fs, _) = Programs3D.SlotTexts(slots);
        program = Build(vs, fs, slots[Slot.Alpha] != null, false);
        _programs[slots] = program;
        return program;
    }

    /// <summary>The program of these slots, built (waits for its thread the first time).</summary>
    Program Get(Slots slots) => Ready(Start(slots ?? Slots.Empty));

    static Program Ready(Program p)
    {
        if (!p.Built.IsCompleted)
            p.Built.Wait();
        return p;
    }

    /// <summary>The program of these texts, translated and built with its pipelines for the frame's passes on a thread of its own.</summary>
    Program Build(string vs, string fs, bool blend, bool ground)
    {
        var program = new Program { Blend = blend };
        var device = _device;
        var cache = _cache;
        var samples = SampleCount(Add3dSettings.Samples(null));
        program.Built = Task.Run(() =>
        {
            try
            {
                var t = Glsl3D.Translate(vs, fs, CacheDir.Value);
                if (t.Blocks[Glsl3D.VsBlock].Size > BlockRange || t.Blocks[Glsl3D.FsBlock].Size > BlockRange)
                    throw new InvalidOperationException($"the uniforms take more than {BlockRange / 1024} KB");
                program.T = t;
                program.Vs = Module(device, t.Vs);
                program.Fs = Module(device, t.Fs);
                MakeLayouts(device, program);
                Find(program);
                // The pipelines a draw asks for at the app's antialias level, made now.
                var counts = samples > 1 ? new[] { 1u, samples } : new[] { 1u };
                foreach (var s in counts)
                {
                    if (ground)
                    {
                        Pipeline(program, 2, s, true, CULL_MODE_NONE);
                        continue;
                    }
                    foreach (var b in new[] { false, true })
                        foreach (var cull in new[] { CULL_MODE_BACK_BIT, CULL_MODE_FRONT_BIT, CULL_MODE_NONE })
                            Pipeline(program, 0, s, b, cull);
                }
                if (!ground)
                    foreach (var cull in new[] { CULL_MODE_BACK_BIT, CULL_MODE_NONE })
                        Pipeline(program, 1, 1, false, cull);
                SavePipelines(device, cache);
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
        p.Emissive = p.Find("u_emissive");
        p.Occlusion = p.Find("u_occlusion_strength");
        p.Textured = p.Find("u_textured");
        p.Mouse = p.Find("iMouse");
        p.Field = p.Find("u_field");
        p.MaterialIndex = p.Find("iMaterialIndex");
        p.MaterialImageResolution = p.Find("iMaterialImageResolution");
    }

    static int PipelineKey(int kind, uint samples, bool blend, uint cull) => kind | (int)samples << 2 | (blend ? 1 << 10 : 0) | (int)cull << 11;

    /// <summary>
    /// The pipeline of a program for a pass (0 the frame, 1 a shadow map, 2 the shadow floor, 3 a pick) at a sample count, blended or
    /// not, with a cull mode: made the first time it is asked for.
    /// </summary>
    ulong Pipeline(Program program, int kind, uint samples, bool blend, uint cull)
    {
        var key = PipelineKey(kind, samples, blend, cull);
        lock (program.Pipelines)
            if (program.Pipelines.TryGetValue(key, out var made))
                return made;
        var renderPass = kind == 1 ? _shadowPass : kind == 3 ? _pickPass : samples > 1 ? RenderPassMsaa(samples) : _renderPass;
        if (renderPass == 0)
            return 0;
        var main = stackalloc byte[] { (byte)'m', (byte)'a', (byte)'i', (byte)'n', 0 };
        var stages = stackalloc PipelineShaderStageCreateInfo[2];
        stages[0] = new PipelineShaderStageCreateInfo { sType = STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO, stage = SHADER_STAGE_VERTEX_BIT, module = program.Vs, pName = main };
        stages[1] = new PipelineShaderStageCreateInfo { sType = STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO, stage = SHADER_STAGE_FRAGMENT_BIT, module = program.Fs, pName = main };
        var ground = kind == 2;
        var streams = ground ? 1u : Streams;
        var bindings = stackalloc VertexInputBindingDescription[Streams];
        var attributes = stackalloc VertexInputAttributeDescription[Streams];
        for (uint i = 0; i < streams; i++)
        {
            bindings[i] = new VertexInputBindingDescription { binding = i, stride = Strides[i] };
            attributes[i] = new VertexInputAttributeDescription { location = i, binding = i, format = Formats[i] };
        }
        var vertexInput = new PipelineVertexInputStateCreateInfo
        {
            sType = STRUCTURE_TYPE_PIPELINE_VERTEX_INPUT_STATE_CREATE_INFO, vertexBindingDescriptionCount = streams, pVertexBindingDescriptions = bindings,
            vertexAttributeDescriptionCount = streams, pVertexAttributeDescriptions = attributes,
        };
        var assembly = new PipelineInputAssemblyStateCreateInfo
        {
            sType = STRUCTURE_TYPE_PIPELINE_INPUT_ASSEMBLY_STATE_CREATE_INFO, topology = ground ? PRIMITIVE_TOPOLOGY_TRIANGLE_STRIP : PRIMITIVE_TOPOLOGY_TRIANGLE_LIST,
        };
        var viewport = new PipelineViewportStateCreateInfo { sType = STRUCTURE_TYPE_PIPELINE_VIEWPORT_STATE_CREATE_INFO, viewportCount = 1, scissorCount = 1 };
        var shadow = kind == 1;
        // The image keeps GL's row order (shown bottom-left first), so GL's counter-clockwise front faces are clockwise
        // in Vulkan's framebuffer space. A shadow map keeps the surfaces' depth a little behind (GL's glPolygonOffset(1.5, 4)).
        var raster = new PipelineRasterizationStateCreateInfo
        {
            sType = STRUCTURE_TYPE_PIPELINE_RASTERIZATION_STATE_CREATE_INFO, cullMode = cull, frontFace = FRONT_FACE_CLOCKWISE, lineWidth = 1,
            depthBiasEnable = shadow ? 1u : 0u, depthBiasConstantFactor = 4, depthBiasSlopeFactor = 1.5f,
        };
        var multisample = new PipelineMultisampleStateCreateInfo { sType = STRUCTURE_TYPE_PIPELINE_MULTISAMPLE_STATE_CREATE_INFO, rasterizationSamples = shadow ? 1 : samples };
        var depth = new PipelineDepthStencilStateCreateInfo
        {
            sType = STRUCTURE_TYPE_PIPELINE_DEPTH_STENCIL_STATE_CREATE_INFO, depthTestEnable = 1, depthWriteEnable = blend ? 0u : 1u, depthCompareOp = COMPARE_OP_LESS,
            maxDepthBounds = 1,
        };
        var attachment = new PipelineColorBlendAttachmentState
        {
            blendEnable = blend ? 1u : 0u, srcColorBlendFactor = BLEND_FACTOR_ONE, dstColorBlendFactor = BLEND_FACTOR_ONE_MINUS_SRC_ALPHA, colorBlendOp = BLEND_OP_ADD,
            srcAlphaBlendFactor = BLEND_FACTOR_ONE, dstAlphaBlendFactor = BLEND_FACTOR_ONE_MINUS_SRC_ALPHA, alphaBlendOp = BLEND_OP_ADD, colorWriteMask = COLOR_COMPONENT_ALL,
        };
        var colorBlend = new PipelineColorBlendStateCreateInfo
        {
            sType = STRUCTURE_TYPE_PIPELINE_COLOR_BLEND_STATE_CREATE_INFO, attachmentCount = shadow ? 0u : 1u, pAttachments = &attachment,
        };
        var dynamic = stackalloc uint[] { DYNAMIC_STATE_VIEWPORT, DYNAMIC_STATE_SCISSOR };
        var dynamicState = new PipelineDynamicStateCreateInfo { sType = STRUCTURE_TYPE_PIPELINE_DYNAMIC_STATE_CREATE_INFO, dynamicStateCount = 2, pDynamicStates = dynamic };
        var info = new GraphicsPipelineCreateInfo
        {
            sType = STRUCTURE_TYPE_GRAPHICS_PIPELINE_CREATE_INFO, stageCount = 2, pStages = stages, pVertexInputState = &vertexInput,
            pInputAssemblyState = &assembly, pViewportState = &viewport, pRasterizationState = &raster, pMultisampleState = &multisample,
            pDepthStencilState = &depth, pColorBlendState = &colorBlend, pDynamicState = &dynamicState, layout = program.Layout,
            renderPass = renderPass, basePipelineIndex = -1,
        };
        ulong pipeline;
        var result = vkCreateGraphicsPipelines(_device, _cache, 1, &info, IntPtr.Zero, &pipeline);
        if (result != SUCCESS)
        {
            Super.Log($"[SkiaModel3D] pipeline failed ({result})");
            pipeline = 0;
        }
        lock (program.Pipelines)
            program.Pipelines[key] = pipeline;
        return pipeline;
    }

    #endregion

    #region Uploads

    /// <summary>Records, submits and waits for one command buffer: uploads only, never per frame.</summary>
    void OneShot(Action<IntPtr> record)
    {
        var slot = NextSlot();
        record(slot.Commands);
        Check(vkEndCommandBuffer(slot.Commands), "end");
        Submit(slot);
        var fence = slot.Fence;
        vkWaitForFences(_device, 1, &fence, 1, ulong.MaxValue);
    }

    GpuTexture UploadTexture(Image3D source)
    {
        var w = (uint)source.Width;
        var h = (uint)source.Height;
        var levels = (uint)Math.Floor(Math.Log2(Math.Max(w, h))) + 1;
        var (image, memory, view) = Image(w, h, levels, FORMAT_R8G8B8A8_UNORM,
            IMAGE_USAGE_SAMPLED_BIT | IMAGE_USAGE_TRANSFER_DST_BIT | IMAGE_USAGE_TRANSFER_SRC_BIT, IMAGE_ASPECT_COLOR_BIT);
        var staging = HostBuffer((ulong)source.Rgba.Length, BUFFER_USAGE_TRANSFER_SRC_BIT, out var stagingMemory, out var mapped);
        fixed (byte* p = source.Rgba)
            Buffer.MemoryCopy(p, mapped, source.Rgba.Length, source.Rgba.Length);

        OneShot(cb =>
        {
            Barrier(cb, image, 0, levels, IMAGE_LAYOUT_UNDEFINED, IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 0, ACCESS_TRANSFER_WRITE_BIT,
                PIPELINE_STAGE_TOP_OF_PIPE_BIT, PIPELINE_STAGE_TRANSFER_BIT);
            var copy = new BufferImageCopy
            {
                imageSubresource = new ImageSubresourceLayers { aspectMask = IMAGE_ASPECT_COLOR_BIT, layerCount = 1 },
                imageExtent = new Extent3D { width = w, height = h, depth = 1 },
            };
            vkCmdCopyBufferToImage(cb, staging, image, IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 1, &copy);
            // Mipmaps, each level blitted from the one above, as glGenerateMipmap.
            int mw = (int)w, mh = (int)h;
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
        });
        vkDestroyBuffer(_device, staging, IntPtr.Zero);
        vkFreeMemory(_device, stagingMemory, IntPtr.Zero);
        return new GpuTexture { Image = image, Memory = memory, View = view };
    }

    /// <summary>A square shadow map, cleared to far and ready to be read (what a map not drawn shows).</summary>
    GpuTexture DepthMap(int size)
    {
        var (image, memory, view) = Image((uint)size, (uint)size, 1, _shadowFormat,
            IMAGE_USAGE_DEPTH_STENCIL_ATTACHMENT_BIT | IMAGE_USAGE_SAMPLED_BIT | IMAGE_USAGE_TRANSFER_DST_BIT, IMAGE_ASPECT_DEPTH_BIT);
        OneShot(cb =>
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

    GpuModel Upload(Scene3D scene)
    {
        var model = new GpuModel
        {
            Textures = new GpuTexture[scene.Images.Length],
            Offsets = new ulong[scene.Meshes.Length][][],
            Counts = new int[scene.Meshes.Length][],
        };
        for (var i = 0; i < scene.Images.Length; i++)
            model.Textures[i] = UploadTexture(scene.Images[i]);

        // All vertex and index data of the model in one buffer; streams a primitive lacks get the values GL's generic
        // attributes give (uv, joints and tangents 0, weight 1 on the first joint).
        static ulong Align16(ulong v) => (v + 15) & ~15ul;
        ulong total = 0;
        foreach (var primitives in scene.Meshes)
        foreach (var p in primitives)
        {
            var n = (ulong)p.Positions.Length;
            total += Align16(n * 12) * 3 + Align16(n * 8) + Align16(n * 16) * 3 + Align16((ulong)p.Indices.Length * 4);
        }
        var buffer = HostBuffer(Math.Max(16, total), BUFFER_USAGE_VERTEX_BUFFER_BIT | BUFFER_USAGE_INDEX_BUFFER_BIT, out var memory, out var mapped);
        ulong at = 0;
        ulong Put<T>(T[] data, int count, T fill) where T : unmanaged
        {
            var start = at;
            var dst = (T*)(mapped + at);
            if (data != null && data.Length == count)
                fixed (T* src = data)
                    Buffer.MemoryCopy(src, dst, (long)count * sizeof(T), (long)count * sizeof(T));
            else
                for (var i = 0; i < count; i++)
                    dst[i] = fill;
            at = Align16(at + (ulong)(count * sizeof(T)));
            return start;
        }
        for (var m = 0; m < scene.Meshes.Length; m++)
        {
            var primitives = scene.Meshes[m];
            model.Offsets[m] = new ulong[primitives.Length][];
            model.Counts[m] = new int[primitives.Length];
            for (var k = 0; k < primitives.Length; k++)
            {
                var p = primitives[k];
                var n = p.Positions.Length;
                model.Offsets[m][k] = new[]
                {
                    Put(p.Positions, n, Vector3.Zero),
                    Put(p.Normals, n, Vector3.Zero),
                    Put(p.Uvs, n, Vector2.Zero),
                    Put(p.Joints, n, Vector4.Zero),
                    Put(p.Weights, n, new Vector4(1, 0, 0, 0)),
                    Put(p.OutlineDirections(), n, Vector3.Zero),
                    Put(p.Tangents, n, Vector4.Zero),
                    Put(p.Indices, p.Indices.Length, 0u),
                };
                model.Counts[m][k] = p.Indices.Length;
            }
        }
        model.Buffer = buffer;
        model.Memory = memory;
        return model;
    }

    /// <summary>The texture of an image put on a material or given to a slot, uploaded the first time it is drawn.</summary>
    GpuTexture ImageTexture(Image3D image)
    {
        if (!_images.TryGetValue(image, out var texture))
        {
            texture = UploadTexture(image);
            _uploadedTextures.Add(texture);
            _images.AddOrUpdate(image, texture);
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
            t = UploadTexture(new Image3D { Rgba = BitConverter.GetBytes(key), Width = 1, Height = 1 });
            _uploadedTextures.Add(t);
            _colorTextures[key] = t;
        }
        return t;
    }

    GpuModel Model(Scene3D scene)
    {
        if (!_models.TryGetValue(scene, out var model))
        {
            model = Upload(scene);
            _uploadedModels.Add(model);
            _uploadedTextures.AddRange(model.Textures);
            _models.AddOrUpdate(scene, model);
        }
        return model;
    }

    #endregion

    #region Frames

    VkTarget EnsureTarget(GRContext gr, RenderTarget target, int w, int h, int samplesWanted)
    {
        var samples = (int)SampleCount(samplesWanted);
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
            && target.Context == gr)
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
            IMAGE_USAGE_DEPTH_STENCIL_ATTACHMENT_BIT | (msaa ? IMAGE_USAGE_TRANSIENT_ATTACHMENT_BIT : 0), IMAGE_ASPECT_DEPTH_BIT, (uint)samples);
        if (msaa)
            (t.MsaaColor, t.MsaaColorMemory, t.MsaaColorView) = Image((uint)w, (uint)h, 1, FORMAT_R8G8B8A8_UNORM,
                IMAGE_USAGE_COLOR_ATTACHMENT_BIT | IMAGE_USAGE_TRANSIENT_ATTACHMENT_BIT, IMAGE_ASPECT_COLOR_BIT, (uint)samples);
        var views = stackalloc ulong[3];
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
        var info = new FramebufferCreateInfo
        {
            sType = STRUCTURE_TYPE_FRAMEBUFFER_CREATE_INFO, renderPass = msaa ? RenderPassMsaa((uint)samples) : _renderPass, attachmentCount = msaa ? 3u : 2u,
            pAttachments = views, width = (uint)w, height = (uint)h, layers = 1,
        };
        ulong framebuffer;
        Check(vkCreateFramebuffer(_device, &info, IntPtr.Zero, &framebuffer), "framebuffer");
        t.Framebuffer = framebuffer;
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
        vkWaitForFences(_device, 1, &fence, 1, ulong.MaxValue);
        vkResetFences(_device, 1, &fence);
        slot.Serial++;
        foreach (var pool in slot.Pools)
            vkResetDescriptorPool(_device, pool, 0);
        vkResetCommandBuffer(slot.Commands, 0);
        var begin = new CommandBufferBeginInfo { sType = STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO, flags = COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT };
        Check(vkBeginCommandBuffer(slot.Commands, &begin), "begin");
        return slot;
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
        var infos = stackalloc DescriptorBufferInfo[3];
        infos[Glsl3D.VsBlock] = new DescriptorBufferInfo { buffer = slot.Buffer, range = BlockRange };
        infos[Glsl3D.FsBlock] = new DescriptorBufferInfo { buffer = slot.Buffer, range = BlockRange };
        infos[Glsl3D.Joints] = new DescriptorBufferInfo { buffer = slot.Buffer, range = JointBytes };
        var writes = stackalloc WriteDescriptorSet[3];
        for (uint i = 0; i < 3; i++)
            writes[i] = new WriteDescriptorSet
            {
                sType = STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, dstSet = slot.Set, dstBinding = i, descriptorCount = 1,
                descriptorType = DESCRIPTOR_TYPE_UNIFORM_BUFFER_DYNAMIC, pBufferInfo = &infos[i],
            };
        vkUpdateDescriptorSets(_device, 3, writes, 0, IntPtr.Zero);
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
        var at = (_used + Align - 1) & ~(Align - 1);
        if (at + count > _staging.Length)
            Array.Resize(ref _staging, Math.Max(_staging.Length * 2, at + count));
        _staging.AsSpan(_used, at + count - _used).Clear();
        _used = at + count;
        return (uint)at;
    }

    uint Push(ReadOnlySpan<byte> data)
    {
        var at = Push(data.Length);
        data.CopyTo(_staging.AsSpan((int)at));
        return at;
    }

    static void Put(Span<byte> vs, Span<byte> fs, in At at, ReadOnlySpan<float> values)
    {
        if (at.InVs)
            Glsl3D.Write(vs, at.Vs, values);
        if (at.InFs)
            Glsl3D.Write(fs, at.Fs, values);
    }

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
    }

    void Render(VkTarget t, RenderTarget target, RenderItem[] items, int count, in RenderStyle style, in Matrix4x4 viewProj, int w, int h)
    {
        var shaders = style.Shaders;
        var shadows = style.Shadows;
        var casters = shadows?.Casters ?? Array.Empty<Caster>();
        var casting = Math.Min(casters.Length, Shadows3D.MaxCasters);
        // The shadow maps surfaces read: their programs' variant (shaders/shadow.glsl); skinned meshes their own.
        var skins = false;
        for (var o = 0; o < count && !skins; o++)
            skins = items[o].Scene.Skins.Length > 0;
        var slots = (shaders?.Slots ?? Slots.Empty).Variant(false, casting);
        // Every program this draw uses, built now (the first time a set of slots is drawn on this device).
        var plain = Get(Slots.Empty.Variant(false, casting));
        var baseProgram = Get(slots);
        if (skins)
            Get(slots.Variant(true, casting));
        if (baseProgram.Error != null)
            baseProgram = plain;
        // Models and images first: an upload submits and waits on its own command buffer.
        if (shaders != null)
            foreach (var (_, image) in shaders.Images)
                ImageTexture(image.Pixels);
        var readsImage = Reads(slots);
        for (var o = 0; o < count; o++)
        {
            var scene = items[o].Scene;
            Model(scene);
            if (items[o].Materials != null)
                foreach (var m in items[o].Materials)
                {
                    if (m.Image != null)
                        ImageTexture(m.Image.Pixels);
                    if (m.Shaders != null && !m.Shaders.IsEmpty)
                    {
                        Get(slots.With(m.Shaders));
                        if (skins)
                            Get(slots.With(m.Shaders).Variant(true, casting));
                        readsImage |= Reads(m.Shaders);
                    }
                }
        }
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
        Span<View> list = stackalloc View[Shadows3D.MaxCasters + 7];
        if (drawMaps)
            for (var k = 0; k < casting; k++)
                list[views++] = new View { ViewProj = casters[k].ViewProj, Pick = 3, Map = k };
        if (style.Outline > 0)
            list[views++] = new View { ViewProj = viewProj, Outline = true, Map = -1 };
        list[views++] = new View { ViewProj = viewProj, Map = -1 };
        list[views++] = new View { ViewProj = viewProj, Blend = true, Map = -1 };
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

        for (var v = 0; v < views; v++)
            for (var o = 0; o < count; o++)
                // Snow and rain are never picked: a tap goes through them.
                if (list[v].Pick is not (1 or 2) || items[o].Key != Particles3D.Key)
                    Surfaces(t, items[o], list[v], v, style, slots, baseProgram, plain, imageSize, casting, w, h);

        // The floor showing the shadows, over what is drawn, under nothing that stands on it.
        if (casting > 0 && shadows.Ground > 0)
        {
            var g = _ground;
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

        Record(t, casting, drawMaps, w, h, pick != null);
        if (pick is { } taken)
        {
            t.Pending = new Picking(taken, _pickSurfaces, _slots[(_nextSlot + SubmissionCount - 1) % SubmissionCount], _slots[(_nextSlot + SubmissionCount - 1) % SubmissionCount].Serial);
            picks.Taken = true;
        }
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
        Span<byte> vs = p.TemplateVs, fs = p.TemplateFs;
        vs.Clear();
        fs.Clear();
        Put(vs, fs, p.Pick, view.Pick);
        Put(vs, fs, p.OutlinePass, view.Outline ? 1 : 0);
        Put(vs, fs, p.Outline, view.Outline ? style.Outline : 0);
        Put(vs, fs, p.ViewProj, view.ViewProj);
        void Set(string name, ReadOnlySpan<float> values) => Put(p, p.TemplateVs, p.TemplateFs, name, values);
        var light = Shadows3D.OwnLight;
        Set("u_light", MemoryMarshal.Cast<Vector3, float>(MemoryMarshal.CreateReadOnlySpan(ref light, 1)));
        // The camera's eye in every view, shadow maps included (as on GL).
        var eye = _eye;
        Set("u_eye", MemoryMarshal.Cast<Vector4, float>(MemoryMarshal.CreateReadOnlySpan(ref eye, 1)));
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
            foreach (var (name, values) in shaders.Uniforms)
                if (Array.IndexOf(Standard, name) < 0)
                    Set(name, values);
        }
        ShadowValues(p, vs, fs, style.Shadows, view.Pick == 0 ? casting : 0);
    }

    /// <summary>The camera's eye of the frame being drawn (<see cref="Renderer3D.Eye"/>).</summary>
    Vector4 _eye;

    /// <summary>The surfaces of one object in one view: their uniforms, textures and draws.</summary>
    void Surfaces(VkTarget t, in RenderItem item, in View view, int index, in RenderStyle style, Slots slots, Program baseProgram, Program plain, Vector2 imageSize, int casting, int w, int h)
    {
        var scene = item.Scene;
        var gpu = Model(scene);
        var nodes = scene.Nodes;
        var shaders = style.Shaders;
        for (var i = 0; i < nodes.Length; i++)
        {
            var node = nodes[i];
            if (node.Mesh < 0 || node.Mesh >= gpu.Offsets.Length || item.Hidden[i])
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
                var program = baseProgram;
                var keyed = changed.Shaders != null && !changed.Shaders.IsEmpty ? slots.With(changed.Shaders) : slots;
                var cut = Shaders3D.CutOf(material, changed, scene, keyed);
                if (cut > 0)
                    keyed = keyed.WithCut(true);
                var skinVariant = skinned && p.Joints.Length > 0;
                keyed = keyed.Variant(skinVariant, slots.Shadows);
                if (keyed != slots)
                {
                    program = Get(keyed);
                    if (program.Error != null)
                        program = skinVariant ? Get(Slots.Empty.Variant(true, slots.Shadows)) : plain;
                }
                var blend = (material?.Blend ?? false) || program.Blend;
                if (changed.Hidden || blend != view.Blend)
                    continue;
                if (joints == uint.MaxValue)
                {
                    joints = 0;
                    if (skinned)
                    {
                        var n = scene.JointMatrices(node.Skin, item.Pose, _joints);
                        for (var j = n; j < MaxJoints; j++)
                            _joints[j] = Matrix4x4.Identity;
                        joints = Push(MemoryMarshal.AsBytes(_joints.AsSpan()));
                    }
                }
                Template(program, view, index, style, imageSize, w, h, casting);
                var vsAt = Push(program.TemplateVs);
                var fsAt = Push(program.TemplateFs);
                var vs = _staging.AsSpan((int)vsAt, program.TemplateVs.Length);
                var fs = _staging.AsSpan((int)fsAt, program.TemplateFs.Length);

                var color = changed.HasColor ? changed.Color : material?.Color ?? new Vector4(0.8f, 0.8f, 0.8f, 1);
                // An image put on the material from code, else the file's own.
                var image = changed.Image?.Pixels ?? (material != null && material.Texture >= 0 && material.Texture < scene.Images.Length ? scene.Images[material.Texture] : null);
                var texture = changed.Image != null ? ImageTexture(changed.Image.Pixels)
                    : material != null && material.Texture >= 0 && material.Texture < gpu.Textures.Length ? gpu.Textures[material.Texture] : null;
                GpuTexture MapOf(int imageIndex) => material != null && imageIndex >= 0 && imageIndex < gpu.Textures.Length ? gpu.Textures[imageIndex] : null;
                var normalMap = MapOf(material?.NormalMap ?? -1);
                var mrMap = MapOf(material?.MetalRoughMap ?? -1);
                var emissiveMap = MapOf(material?.EmissiveMap ?? -1);
                var occlusionMap = MapOf(material?.OcclusionMap ?? -1);
                var maps = view.Pick == 0 ? (normalMap != null ? 1 : 0) | (mrMap != null ? 2 : 0) | (emissiveMap != null ? 4 : 0) | (occlusionMap != null ? 8 : 0) : 0;
                Put(vs, fs, program.Model, model);
                Put(vs, fs, program.Color, color);
                Put(vs, fs, program.Rough, changed.HasRoughness ? changed.Roughness : material?.Roughness ?? 1);
                Put(vs, fs, program.Cut, cut);
                Put(vs, fs, program.Maps, maps);
                Put(vs, fs, program.NormalScale, material?.NormalScale ?? 1);
                Put(vs, fs, program.Metal, material?.Metallic ?? 0);
                Put(vs, fs, program.Emissive, material?.Emissive ?? Vector3.Zero);
                Put(vs, fs, program.Occlusion, material?.OcclusionStrength ?? 1);
                Put(vs, fs, program.Textured, texture != null ? 1 : 0);
                Put(vs, fs, program.Mouse, item.Mouse);
                Put(vs, fs, program.Field, item.Field);
                Put(vs, fs, program.MaterialIndex, materialIndex);
                Put(vs, fs, program.MaterialImageResolution, new Vector4(image?.Width ?? 1, image?.Height ?? 1, 0, 0));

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
                        case "u_shadow0": AddTexture(view.Map < 0 && view.Pick == 0 && casting > 0 ? t.ShadowMaps[0].Map.View : _blankDepth.View, depthRead, _shadowSampler); break;
                        case "u_shadow1": AddTexture(view.Map < 0 && view.Pick == 0 && casting > 1 ? t.ShadowMaps[1].Map.View : _blankDepth.View, depthRead, _shadowSampler); break;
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
                    Put(vs, fs, program.PickId, (float)_pickSurfaces.Count);
                }
                var picking = view.Pick is 1 or 2;
                var cull = view.Outline ? CULL_MODE_FRONT_BIT : (material?.DoubleSided ?? false) ? CULL_MODE_NONE : CULL_MODE_BACK_BIT;
                _draws.Add(new DrawCall
                {
                    Program = program, Map = view.Map, Kind = view.Map >= 0 ? 1 : picking ? 3 : 0, Pick = picking ? view.Pick : 0, Blend = blend && !picking, Cull = cull, VsOffset = vsAt, FsOffset = fsAt,
                    JointsOffset = skinned ? joints : 0, TexStart = start, TexCount = _textureCount - start, Model = gpu, Mesh = node.Mesh, Primitive = k,
                });
            }
        }
    }

    /// <summary>
    /// Records the frame into the next slot and submits it: the shadow maps to draw, the control's frame, then with
    /// <paramref name="picking"/> a pick's two passes, each copied to the target's buffer.
    /// </summary>
    void Record(VkTarget t, int casting, bool drawMaps, int w, int h, bool picking)
    {
        var slot = NextSlot();
        // Room for the last block's whole bound range.
        EnsureUniforms(slot, (ulong)(_used + BlockRange));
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
            if (d.TexCount == 0)
                continue;
            if (k > 0 && _draws[k - 1].Program == d.Program && SameTextures(_draws[k - 1], d))
            {
                sets[k] = sets[k - 1];
                continue;
            }
            var set = TextureSet(slot, d.Program.SetLayout);
            var textures = d.Program.T.Textures;
            fixed (DescriptorImageInfo* infos = _textures)
            {
                var n = 0;
                for (var i = 0; i < textures.Length && n + 2 <= 64; i++)
                {
                    writes[n++] = new WriteDescriptorSet
                    {
                        sType = STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, dstSet = set, dstBinding = textures[i].Binding, descriptorCount = 1,
                        descriptorType = DESCRIPTOR_TYPE_SAMPLED_IMAGE, pImageInfo = infos + d.TexStart + 2 * i,
                    };
                    writes[n++] = new WriteDescriptorSet
                    {
                        sType = STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, dstSet = set, dstBinding = textures[i].Binding + 1, descriptorCount = 1,
                        descriptorType = DESCRIPTOR_TYPE_SAMPLER, pImageInfo = infos + d.TexStart + 2 * i + 1,
                    };
                }
                vkUpdateDescriptorSets(_device, (uint)n, writes, 0, IntPtr.Zero);
            }
            sets[k] = set;
        }

        var clears = stackalloc ClearValue[3];
        clears[0] = default;
        clears[1] = new ClearValue { r = 1 };
        clears[2] = default;
        if (drawMaps)
            for (var k = 0; k < casting; k++)
            {
                var size = (uint)t.ShadowSize;
                Begin(cb, _shadowPass, t.ShadowMaps[k].Frame, size, size, 1, clears + 1);
                DrawAll(cb, slot, sets, k, 0, 1);
                vkCmdEndRenderPass(cb);
            }
        var msaa = t.Samples > 1;
        Begin(cb, msaa ? RenderPassMsaa((uint)t.Samples) : _renderPass, t.Framebuffer, (uint)w, (uint)h, msaa ? 3u : 2u, clears);
        DrawAll(cb, slot, sets, -1, 0, (uint)t.Samples);
        vkCmdEndRenderPass(cb);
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
        Check(vkEndCommandBuffer(cb), "end");
        Submit(slot);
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

    void DrawAll(IntPtr cb, Submission slot, Span<ulong> sets, int map, int pick, uint samples)
    {
        ulong bound = 0;
        var buffers = stackalloc ulong[Streams];
        var offsets = stackalloc ulong[Streams];
        var dynamicOffsets = stackalloc uint[3];
        var uniforms = slot.Set;
        for (var k = 0; k < _draws.Count; k++)
        {
            var d = _draws[k];
            if (d.Map != map || d.Pick != pick)
                continue;
            var pipeline = Pipeline(d.Program, d.Kind, d.Kind is 1 or 3 ? 1 : samples, d.Blend, d.Cull);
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
            vkCmdBindDescriptorSets(cb, PIPELINE_BIND_POINT_GRAPHICS, d.Program.Layout, 0, 1, &uniforms, 3, dynamicOffsets);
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
                vkCmdDraw(cb, 4, 1, 0, 0);
                continue;
            }
            var streams = d.Model.Offsets[d.Mesh][d.Primitive];
            for (var a = 0; a < Streams; a++)
            {
                buffers[a] = d.Model.Buffer;
                offsets[a] = streams[a];
            }
            vkCmdBindVertexBuffers(cb, 0, Streams, buffers, offsets);
            vkCmdBindIndexBuffer(cb, d.Model.Buffer, streams[Streams], INDEX_TYPE_UINT32);
            vkCmdDrawIndexed(cb, (uint)d.Model.Counts[d.Mesh][d.Primitive], 1, 0, 0, 0);
        }
    }

    #endregion
}

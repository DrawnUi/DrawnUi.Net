#nullable disable
using System.Numerics;
using DrawnUi.Draw;
using static DrawnUi.Add3d.Programs3D;

namespace DrawnUi.Add3d;

/// <summary>The passes after the scene: their sizes and weights, the same on every backend (GL, Vulkan, Metal).</summary>
internal sealed partial class Renderer3D
{
    /// <summary>Motion blur: tile side in pixels (the longest smear it draws), and the first step's block side.</summary>
    internal const int BlurTile = 32, BlurBlock = 8;

    /// <summary>Levels of the glow's chain, and how much each adds (radius 0 keeps these, 1 widens them).</summary>
    internal const int BloomLevels = 4;
    internal static readonly float[] BloomFactors = { 1.0f, 0.8f, 0.6f, 0.4f };
}

#if !(IOS || MACCATALYST || MACOS)
/// <summary>
/// GL: the passes after the scene, as DrawnUI for Rust's render.rs. With bloom the scene is drawn into a half-float
/// frame (light brighter than white kept), its bright parts blurred over a chain of smaller frames and added back, then
/// the last pass tone maps the sum into the control's texture.
/// </summary>
internal sealed unsafe partial class Renderer3D
{
    const uint RGBA16F = 0x881A, HALF_FLOAT = 0x140B, RG16F = 0x822F, RG = 0x8227, COLOR_ATTACHMENT1 = 0x8CE1;

    struct Level
    {
        public uint Frame, Texture;
        public int W, H;
    }

    /// <summary>A control's frames after the scene: the half-float scene frame with its depth, the chain down and up.</summary>
    sealed class Post3D
    {
        public int W, H;
        public uint Frame, Color, Depth;
        public Level[] Down, Up;
        public bool ReadDepth;
        public Level[] Extra = Array.Empty<Level>();
        public PostChain3D Route;
        public Level Gather;
        /// <summary>
        /// The scene frame's second target (0 = none): how far each pixel's surface moved since the frame before (motion
        /// blur) and its depth (ambient occlusion); two half floats for either, four for both.
        /// </summary>
        public uint Second;
        /// <summary>The scene's depth buffer copied into a texture, from which <see cref="Second"/> is filled in its own frame; with motion blur the depth it is drawn with there (0 = the surfaces write it with their color).</summary>
        public uint DepthFrame, DepthTexture, SecondFrame;
        /// <summary>Motion blur's images: the blurred scene (half size), the largest move per block, per tile and per tile's neighbourhood.</summary>
        public Level Blurred, Blocks, Tiles, Near;
        public bool Motion;
        /// <summary>Ambient occlusion's images (half size): the light reaching each pixel, then blurred (rows into AoBlurred, columns back).</summary>
        public Level AoRaw, AoBlurred;
        public bool Ao;
        /// <summary>Light shafts' images (a quarter of the size): the sun's light along each ray, then smoothed along it.</summary>
        public Level ShaftsRaw, ShaftsSmooth;
        public bool Shafts;
    }

    /// <summary>The second target's format: two half floats for the velocity or the depth, four for both, 0 = none.</summary>
    static uint SecondFormat(bool motion, bool ao) => motion && ao ? RGBA16F : motion || ao ? RG16F : 0;

    /// <summary>The GL cannot draw into half floats (WebGL2 without EXT_color_buffer_float): bloom stays off, said once.</summary>
    static bool _noHalfFloat;

    /// <summary>The panorama filter did not build here: the CPU filters from then on.</summary>
    bool _noPrefilter;

    uint _postVao, _postDown, _postUp, _postLast, _postTiles, _postNear, _postBlur, _postAo, _postAoBlur, _postShafts, _envBack, _envPrefilter;
    int _preSrc, _preRough, _preSamples, _preTexel, _preLast, _preSize, _preY0;
    int _envBackEnv, _envBackLook, _envBackInverse, _envBackHdr, _envBackTone, _envBackExposure;

    /// <summary>The panoramas on this context by their id: their levels as mipmaps, and their rough bands.</summary>
    // ponytail: kept for the context's life; free them when an app swaps many panoramas.
    readonly Dictionary<long, (uint Levels, uint Rough)> _envs = new();

    /// <summary>A panorama's textures (half floats, around in x, clamped in y), made the first time; none = (0, 0).</summary>
    (uint Levels, uint Rough) EnvTextures(EnvData data)
    {
        if (data == null)
            return default;
        if (_envs.TryGetValue(data.Id, out var have))
            return have;
        if (!data.Filtered)
            return _envs[data.Id] = Prefilter(data) ?? Uploaded(EnvReader.Filtered(data));
        return _envs[data.Id] = Uploaded(data);
    }

    static (uint Levels, uint Rough) Uploaded(EnvData data) => (EnvTexture(data.Levels, _ => true), EnvTexture([data.Rough], _ => true));

    /// <summary>A panorama texture with these levels (half floats, around in x, clamped in y): the levels <paramref name="filled"/> takes from
    /// their pixels, the others left for a draw.</summary>
    static uint EnvTexture((int W, int H, ushort[] Px)[] levels, Func<int, bool> filled)
    {
        uint texture;
        Gl.glGenTextures(1, &texture);
        Gl.glBindTexture(TEXTURE_2D, texture);
        for (var k = 0; k < levels.Length; k++)
            fixed (ushort* px = filled(k) ? levels[k].Px : null)
                Gl.glTexImage2D(TEXTURE_2D, k, (int)RGBA16F, levels[k].W, levels[k].H, 0, RGBA, HALF_FLOAT, px);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MIN_FILTER, (int)(levels.Length > 1 ? LINEAR_MIPMAP_LINEAR : LINEAR));
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MAG_FILTER, (int)LINEAR);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_WRAP_S, 0x2901); // REPEAT: the seam
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_WRAP_T, (int)CLAMP_TO_EDGE);
        Gl.glTexParameteri(TEXTURE_2D, 0x813D, levels.Length - 1); // MAX_LEVEL
        Gl.glBindTexture(TEXTURE_2D, 0);
        return texture;
    }

    /// <summary>
    /// The blurred levels and rough bands of a panorama read without them, drawn here (env_prefilter_fs: the CPU filter's sums, one pixel per
    /// fragment), as three.js' PMREMGenerator makes them; null where the GL cannot draw into half floats (the CPU then filters).
    /// Leaves the frame, viewport and program to the caller, which sets its own.
    /// </summary>
    internal (uint Levels, uint Rough)? Prefilter(EnvData raw)
    {
        if (_noHalfFloat || _noPrefilter)
            return null;
        if (_envPrefilter == 0)
        {
            _envPrefilter = PassProgram(PostVs, EnvPrefilterFs, out var v, out var f);
            if (!Linked(_envPrefilter))
            {
                Super.Log($"[SkiaModel3D] environment prefilter shader: {Failed(v) ?? Failed(f) ?? "did not link"}");
                _noPrefilter = true;
                return null;
            }
            (_preSrc, _preRough, _preSamples, _preTexel) = (Location(_envPrefilter, "u_src"), Location(_envPrefilter, "u_rough"), Location(_envPrefilter, "u_samples"), Location(_envPrefilter, "u_texel"));
            (_preLast, _preSize, _preY0) = (Location(_envPrefilter, "u_last"), Location(_envPrefilter, "u_size"), Location(_envPrefilter, "u_y0"));
            if (_postVao == 0)
            {
                uint vao;
                Gl.glGenVertexArrays(1, &vao);
                _postVao = vao;
            }
        }
        var levels = raw.Levels;
        var src = EnvTexture(levels, _ => true);
        var mirror = EnvTexture(levels, k => k == 0 || k > raw.RoughMip);
        var rough = EnvTexture([(EnvReader.BandW, EnvReader.BandH * EnvReader.RoughBands, null)], _ => false);
        uint frame;
        Gl.glGenFramebuffers(1, &frame);
        Gl.glBindFramebuffer(FRAMEBUFFER, frame);
        Gl.glDisable(DEPTH_TEST);
        Gl.glDisable(SCISSOR_TEST);
        Gl.glDisable(STENCIL_TEST);
        Gl.glDisable(BLEND);
        Gl.glDisable(CULL_FACE);
        Gl.glColorMask(1, 1, 1, 1);
        Gl.glUseProgram(_envPrefilter);
        Gl.glBindVertexArray(_postVao);
        Gl.glActiveTexture(TEXTURE0);
        Gl.glBindSampler(0, 0);
        Gl.glBindTexture(TEXTURE_2D, src);
        Gl.glUniform1i(_preSrc, 0);
        Gl.glUniform1f(_preTexel, 4 * MathF.PI / (levels[0].W * levels[0].H));
        Gl.glUniform1f(_preLast, levels.Length - 1);
        var complete = true;
        void Draw(uint texture, int level, int x, int y, int w, int h, float rough, int samples)
        {
            Gl.glFramebufferTexture2D(FRAMEBUFFER, COLOR_ATTACHMENT0, TEXTURE_2D, texture, level);
            if (Gl.glCheckFramebufferStatus(FRAMEBUFFER) != FRAMEBUFFER_COMPLETE)
            {
                complete = false;
                return;
            }
            Gl.glViewport(x, y, w, h);
            Gl.glUniform1f(_preRough, rough);
            Gl.glUniform1i(_preSamples, samples);
            Gl.glUniform2f(_preSize, w, h);
            Gl.glUniform1f(_preY0, y);
            Gl.glDrawArrays(TRIANGLES, 0, 3);
        }
        for (var k = 1; k <= raw.RoughMip && complete; k++)
            Draw(mirror, k, 0, 0, levels[k].W, levels[k].H, EnvReader.LevelRough(levels[k].W), EnvReader.LevelSamples(levels[k].W));
        for (var b = 0; b < EnvReader.RoughBands && complete; b++)
            Draw(rough, 0, 0, b * EnvReader.BandH, EnvReader.BandW, EnvReader.BandH, EnvReader.BandRough(b), EnvReader.BandSamples);
        Gl.glBindVertexArray(0);
        Gl.glBindTexture(TEXTURE_2D, 0);
        Gl.glBindFramebuffer(FRAMEBUFFER, 0);
        Gl.glDeleteFramebuffers(1, &frame);
        Gl.glDeleteTextures(1, &src);
        Gl.glEnable(DEPTH_TEST);
        if (complete)
            return (mirror, rough);
        if (Add3dSettings.LogEnabled)
            Super.Log("[SkiaModel3D] this GPU cannot draw into half-float targets; the environment is filtered on the CPU");

        _noHalfFloat = true;
        Gl.glDeleteTextures(1, &mirror);
        Gl.glDeleteTextures(1, &rough);
        return null;
    }

    /// <summary>The panorama behind the scene: a full-screen pass at far depth, writing no depth and no move.</summary>
    void EnvBackground(Vector4 look, in Matrix4x4 viewProj, in RenderStyle style)
    {
        if (_envBack == 0)
        {
            _envBack = PassProgram(PostVs, EnvBackgroundFs, out var v, out var f);
            if (!Linked(_envBack))
                Super.Log($"[SkiaModel3D] environment shader: {Failed(v) ?? Failed(f) ?? "did not link"}");
            (_envBackEnv, _envBackLook, _envBackInverse) = (Location(_envBack, "u_env"), Location(_envBack, "u_env_look"), Location(_envBack, "u_inverse"));
            (_envBackHdr, _envBackTone, _envBackExposure) = (Location(_envBack, "u_hdr"), Location(_envBack, "u_tone"), Location(_envBack, "u_exposure"));
            uint vao;
            if (_postVao == 0)
            {
                Gl.glGenVertexArrays(1, &vao);
                _postVao = vao;
            }
        }
        Matrix4x4.Invert(viewProj, out var inverse);
        Gl.glUseProgram(_envBack);
        Gl.glBindVertexArray(_postVao);
        Gl.glDisable(DEPTH_TEST);
        Gl.glDepthMask(0);
        Gl.glUniform1i(_envBackEnv, (int)EnvUnit);
        Gl.glUniform4fv(_envBackLook, 1, (float*)&look);
        Gl.glUniformMatrix4fv(_envBackInverse, 1, 0, (float*)&inverse);
        Gl.glUniform1i(_envBackHdr, style.Hdr ? 1 : 0);
        Gl.glUniform1i(_envBackTone, style.Tone == ToneMapping.AcesFilmic ? 1 : 0);
        Gl.glUniform1f(_envBackExposure, style.Exposure);
        Gl.glDrawArrays(TRIANGLES, 0, 3);
        Gl.glBindVertexArray(0);
        Gl.glEnable(DEPTH_TEST);
        Gl.glDepthMask(1);
    }
    int _tilesVelocity, _tilesScale, _tilesSize, _tilesTile, _tilesStep, _tilesMax, _nearTiles;
    int _blurScene, _blurVelocity, _blurNear, _blurShutter, _blurSamples, _blurSize;
    int _downSrc, _downTexel, _downThreshold;
    int _upSmall, _upTexel, _upSmallGain, _upLevel, _upLevelGain;
    int _lastScene, _lastBloom, _lastStrength, _lastTone, _lastExposure, _lastBlur, _lastBlurred, _lastNear, _lastAa, _lastAoOn, _lastAo;
    int _aoDepth, _aoInverse, _aoRadius, _aoIntensity, _aoBa, _aoBlurSrc, _aoBlurApart, _aoBlurDir;
    int _shaftsDepth, _shaftsBa, _shaftsSun, _shaftsDisc, _shaftsAspect, _shaftsLength, _shaftsPass, _shaftsSrc, _lastShaftsOn, _lastShafts, _lastShaftsColor;
    /// <summary>DRAWNUI_3D_DEBUG=shaftsshow: the light shafts alone, gray (as DrawnUI for Rust's flag).</summary>
    internal static readonly bool ShaftsShowFlag = System.Environment.GetEnvironmentVariable("DRAWNUI_3D_DEBUG")?.Contains("shaftsshow") == true;
    /// <summary>DRAWNUI_3D_DEBUG=aoshow: the ambient occlusion alone, gray (as DrawnUI for Rust's flag).</summary>
    internal static readonly bool AoShowFlag = System.Environment.GetEnvironmentVariable("DRAWNUI_3D_DEBUG")?.Contains("aoshow") == true;

    static Level HalfFloatLevel(int w, int h) => FloatLevel(w, h, RGBA16F, RGBA);

    static Level FloatLevel(int w, int h, uint internalFormat, uint format)
    {
        uint texture, frame;
        Gl.glGenTextures(1, &texture);
        Gl.glBindTexture(TEXTURE_2D, texture);
        Gl.glTexImage2D(TEXTURE_2D, 0, (int)internalFormat, w, h, 0, format, internalFormat == RGBA8 ? UNSIGNED_BYTE : HALF_FLOAT, null);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MIN_FILTER, (int)LINEAR);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MAG_FILTER, (int)LINEAR);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_WRAP_S, (int)CLAMP_TO_EDGE);
        Gl.glTexParameteri(TEXTURE_2D, TEXTURE_WRAP_T, (int)CLAMP_TO_EDGE);
        Gl.glGenFramebuffers(1, &frame);
        Gl.glBindFramebuffer(FRAMEBUFFER, frame);
        Gl.glFramebufferTexture2D(FRAMEBUFFER, COLOR_ATTACHMENT0, TEXTURE_2D, texture, 0);
        return new Level { Frame = frame, Texture = texture, W = w, H = h };
    }

    static void FreeLevel(in Level l)
    {
        uint id = l.Frame;
        Gl.glDeleteFramebuffers(1, &id);
        id = l.Texture;
        Gl.glDeleteTextures(1, &id);
    }

    static void FreePost(RenderTarget t)
    {
        if (t.Post is not Post3D p)
            return;
        foreach (var l in p.Extra) FreeLevel(l);
        if (p.Gather.Frame != 0) FreeLevel(p.Gather);
        foreach (var l in p.Down)
            FreeLevel(l);
        foreach (var l in p.Up)
            FreeLevel(l);
        if (p.Motion)
        {
            FreeLevel(p.Blurred);
            FreeLevel(p.Blocks);
            FreeLevel(p.Tiles);
            FreeLevel(p.Near);
        }
        if (p.Ao)
        {
            FreeLevel(p.AoRaw);
            FreeLevel(p.AoBlurred);
        }
        if (p.Shafts)
        {
            FreeLevel(p.ShaftsRaw);
            FreeLevel(p.ShaftsSmooth);
        }
        if (p.Second != 0)
        {
            uint v = p.Second;
            Gl.glDeleteTextures(1, &v);
            if (p.DepthFrame != 0)
            {
                v = p.DepthTexture;
                Gl.glDeleteTextures(1, &v);
                v = p.DepthFrame;
                Gl.glDeleteFramebuffers(1, &v);
                v = p.SecondFrame;
                Gl.glDeleteFramebuffers(1, &v);
            }
        }
        uint id = p.Frame;
        Gl.glDeleteFramebuffers(1, &id);
        id = p.Color;
        Gl.glDeleteTextures(1, &id);
        id = p.Depth;
        Gl.glDeleteRenderbuffers(1, &id);
        t.Post = null;
    }

#if BROWSER
    static readonly List<(uint Second, int Samples, int W, int H)> _drawable = [];
#endif

    /// <summary>
    /// Whether the bound half-float frame can be drawn into. Browsers finish all earlier GPU work before they answer,
    /// so there an answer also holds for later frames of its kind up to that size.
    /// </summary>
    static bool Drawable(uint second, int samples, int w, int h)
    {
#if BROWSER
        foreach (var known in _drawable)
            if (known.Second == second && known.Samples == samples && w <= known.W && h <= known.H)
                return true;
#endif

        var yes = Gl.glCheckFramebufferStatus(FRAMEBUFFER) == FRAMEBUFFER_COMPLETE;

#if BROWSER
        if (yes)
            _drawable.Add((second, samples, w, h));
#endif

        return yes;
    }

    /// <summary>The bloom frames of this size (made or re-made here), null without bloom or where the GL cannot draw half floats.</summary>
    static Post3D EnsurePost(RenderTarget t, bool on, bool motion, bool ao, bool shafts, int w, int h, bool readDepth = false, bool fromBuffer = false)
    {
        if (!on || _noHalfFloat || t.Post is Post3D old && (old.W != w || old.H != h || old.Motion != motion || old.Ao != ao || old.Shafts != shafts || old.ReadDepth != readDepth))
        {
            FreePost(t);
            if (!on || _noHalfFloat)
                return null;
        }
        if (t.Post is Post3D made)
            return made;
        var scene = HalfFloatLevel(w, h);
        uint depth;
        Gl.glGenRenderbuffers(1, &depth);
        Gl.glBindRenderbuffer(RENDERBUFFER, depth);
        Gl.glRenderbufferStorage(RENDERBUFFER, DEPTH_COMPONENT24, w, h);
        Gl.glFramebufferRenderbuffer(FRAMEBUFFER, DEPTH_ATTACHMENT, RENDERBUFFER, depth);
        var complete = Drawable(0, 1, w, h);
        var down = new List<Level>();
        // The chain starts at a quarter of the size: the bright pass's 4 reads cover 4 x 4.
        int sw = w / 2, sh = h / 2;
        while (down.Count < BloomLevels && sw >= 4 && sh >= 4)
        {
            sw /= 2;
            sh /= 2;
            down.Add(HalfFloatLevel(sw, sh));
        }
        var up = down.Take(Math.Max(0, down.Count - 1)).Select(l => HalfFloatLevel(l.W, l.H)).ToArray();
        var post = new Post3D { ReadDepth = readDepth, W = w, H = h, Frame = scene.Frame, Color = scene.Texture, Depth = depth, Down = down.ToArray(), Up = up, Motion = motion, Ao = ao, Shafts = shafts };
        var format = SecondFormat(motion, ao || shafts || readDepth);
        if (format != 0 && fromBuffer)
        {
            var level = format == RGBA16F ? FloatLevel(w, h, RGBA16F, RGBA) : FloatLevel(w, h, RG16F, RG);
            (post.SecondFrame, post.Second) = (level.Frame, level.Texture);
            (post.DepthFrame, post.DepthTexture) = ShadowMap(w);
            Gl.glBindTexture(TEXTURE_2D, post.DepthTexture);
            Gl.glTexImage2D(TEXTURE_2D, 0, (int)DEPTH_COMPONENT24, w, h, 0, DEPTH_COMPONENT, UNSIGNED_INT, null);
            Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MIN_FILTER, (int)NEAREST);
            Gl.glTexParameteri(TEXTURE_2D, TEXTURE_MAG_FILTER, (int)NEAREST);
            Gl.glTexParameteri(TEXTURE_2D, TEXTURE_COMPARE_MODE, 0);
            Gl.glBindTexture(TEXTURE_2D, 0);
            if (motion)
            {
                // Drawn by the surfaces themselves, with this depth.
                Gl.glBindFramebuffer(FRAMEBUFFER, post.SecondFrame);
                Gl.glFramebufferTexture2D(FRAMEBUFFER, DEPTH_ATTACHMENT, TEXTURE_2D, post.DepthTexture, 0);
            }
        }
        else if (format != 0)
        {
            // The velocity / depth texture goes on the scene frame as its second target; its own frame is not needed.
            var second = format == RGBA16F ? FloatLevel(w, h, RGBA16F, RGBA) : FloatLevel(w, h, RG16F, RG);
            uint sf = second.Frame;
            Gl.glDeleteFramebuffers(1, &sf);
            post.Second = second.Texture;
            Gl.glBindFramebuffer(FRAMEBUFFER, scene.Frame);
            Gl.glFramebufferTexture2D(FRAMEBUFFER, COLOR_ATTACHMENT1, TEXTURE_2D, second.Texture, 0);
            var both = stackalloc uint[] { COLOR_ATTACHMENT0, COLOR_ATTACHMENT1 };
            Gl.glDrawBuffers(2, both);
        }
        if (ao)
        {
            post.AoRaw = HalfFloatLevel(Math.Max(1, w / 2), Math.Max(1, h / 2));
            post.AoBlurred = HalfFloatLevel(Math.Max(1, w / 2), Math.Max(1, h / 2));
        }
        if (shafts)
        {
            var (qw, qh) = Add3d.Shafts.Size(w, h);
            post.ShaftsRaw = HalfFloatLevel(qw, qh);
            post.ShaftsSmooth = HalfFloatLevel(qw, qh);
        }
        if (motion)
        {
            post.Blurred = HalfFloatLevel(Math.Max(1, w / 2), Math.Max(1, h / 2));
            int tw = (w + BlurTile - 1) / BlurTile, th = (h + BlurTile - 1) / BlurTile;
            post.Blocks = HalfFloatLevel((w + BlurBlock - 1) / BlurBlock, (h + BlurBlock - 1) / BlurBlock);
            post.Tiles = HalfFloatLevel(tw, th);
            post.Near = HalfFloatLevel(tw, th);
        }
        t.Post = post;
        if (!complete)
        {
            if (Add3dSettings.LogEnabled)
                Super.Log("[SkiaModel3D] this GPU cannot draw into half-float targets; bloom is off");

            _noHalfFloat = true;
            FreePost(t);
            return null;
        }
        return (Post3D)t.Post;
    }

    void SelectPost(uint program)
    {
        if (_lastLocations == program) return;
        _lastLocations = program;
        (_lastScene, _lastBloom, _lastStrength, _lastTone, _lastExposure) = (Location(program, "u_scene"), Location(program, "u_bloom"),
            Location(program, "u_strength"), Location(program, "u_tone"), Location(program, "u_exposure"));
        (_lastBlur, _lastBlurred, _lastNear, _lastAa) = (Location(program, "u_blur"), Location(program, "u_blurred"),
            Location(program, "u_near"), Location(program, "u_aa"));
        (_lastAoOn, _lastAo) = (Location(program, "u_ao_on"), Location(program, "u_ao"));
        (_lastShaftsOn, _lastShafts, _lastShaftsColor) = (Location(program, "u_shafts_on"), Location(program, "u_shafts"), Location(program, "u_shafts_color"));
    }

    /// <summary>The programs of these passes are there, or can be built at once; starts those that are missing.</summary>
    bool PostSoon(bool bloom, bool motion, bool occlusion, bool shafts)
    {
        var all = _postLast != 0 || PassSoon(PostVs, PostLastFs);
        if (bloom && _postDown == 0)
            all &= PassSoon(PostVs, PostDownFs) & PassSoon(PostVs, PostUpFs);
        if (motion && _postTiles == 0)
            all &= PassSoon(PostVs, PostTilesFs) & PassSoon(PostVs, PostNearFs) & PassSoon(PostVs, PostBlurFs);
        if (occlusion && _postAo == 0)
            all &= PassSoon(PostVs, PostAoFs) & PassSoon(PostVs, PostAoBlurFs);
        if (shafts && _postShafts == 0)
            all &= PassSoon(PostVs, PostShaftsFs);
        return all;
    }

    uint _postDepth;
    int _depthSrc;

    /// <summary>The depth buffer written as the surfaces write it (<see cref="RenderStyle.DepthOut"/>, shaders/mesh.frag).</summary>
    const string PostDepthFs = "#version 300 es\n" + """
        precision highp float;
        uniform highp sampler2D u_depth;
        out vec4 o_color;
        void main() {
            float far = 1.0 - texelFetch(u_depth, ivec2(gl_FragCoord.xy), 0).r;
            float far_hi = unpackHalf2x16(packHalf2x16(vec2(far, 0.0)) & 0xFFFCu).x;
            o_color = vec4(far_hi, far_hi > 0.0 ? (far - far_hi) / far_hi * 256.0 : 0.0, 0.0, 1.0);
        }
        """;

    bool PostSoon(in RenderStyle style)
    {
        var depth = _postDepth != 0 || !AngleD3d || style.MotionBlur != null || !style.WantsDepth && style.PostChain == null && !style.DepthOfField.HasValue
            || PassSoon(PostVs, PostDepthFs);
        var all = PostSoon(style.Bloom != null, style.MotionBlur != null, style.AmbientOcclusion != null, style.LightShafts != null);
        if (style.DepthOfField.HasValue)
        {
            if (_gather == null)
                all &= PassSoon(PostVs, PostDofFs);
            if (_focused == null && style.PostChain == null)
                all &= PassSoon(PostVs, PostChainFs);
        }

        if (style.PostChain is { } chain)
            for (var i = 0; i < chain.Passes.Length; i++)
            {
                var (source, intermediate) = (chain.Passes[i].Shader, i < chain.Slots.Length);
                var built = false;
                foreach (var stage in _postStages)
                    built |= stage.Intermediate == intermediate && stage.Source == source;
                if (!built)
                    all &= PassSoon(PostVs, PostFragment(source, intermediate, new List<Decl>()));
            }

        return all && depth;
    }

    /// <summary>The programs of these passes, each made the first time a frame has it.</summary>
    void PostPrograms(bool bloom, bool motion, bool occlusion, bool shafts, bool depth)
    {
        uint Make(string fs)
        {
            var id = PassProgram(PostVs, fs, out var v, out var f);
            if (!Linked(id))
                Super.Log($"[SkiaModel3D] post shader: {Failed(v) ?? Failed(f) ?? "did not link"}");
            return id;
        }

        if (_postLast == 0)
        {
            _postLast = Make(PostLastFs);
            SelectPost(_postLast);
        }

        if (depth && _postDepth == 0)
        {
            _postDepth = Make(PostDepthFs);
            _depthSrc = Location(_postDepth, "u_depth");
        }

        if (bloom && _postDown == 0)
        {
            _postDown = Make(PostDownFs);
            _postUp = Make(PostUpFs);
            (_downSrc, _downTexel, _downThreshold) = (Location(_postDown, "u_src"), Location(_postDown, "u_texel"), Location(_postDown, "u_threshold"));
            (_upSmall, _upTexel, _upSmallGain, _upLevel, _upLevelGain) = (Location(_postUp, "u_small"), Location(_postUp, "u_texel"),
                Location(_postUp, "u_small_gain"), Location(_postUp, "u_level"), Location(_postUp, "u_level_gain"));
        }

        if (motion && _postTiles == 0)
        {
            _postTiles = Make(PostTilesFs);
            _postNear = Make(PostNearFs);
            _postBlur = Make(PostBlurFs);
            (_tilesVelocity, _tilesScale, _tilesSize, _tilesTile, _tilesStep, _tilesMax) = (Location(_postTiles, "u_velocity"), Location(_postTiles, "u_scale"),
                Location(_postTiles, "u_size"), Location(_postTiles, "u_tile"), Location(_postTiles, "u_step"), Location(_postTiles, "u_max"));
            _nearTiles = Location(_postNear, "u_tiles");
            (_blurScene, _blurVelocity, _blurNear, _blurShutter, _blurSamples, _blurSize) = (Location(_postBlur, "u_scene"), Location(_postBlur, "u_velocity"),
                Location(_postBlur, "u_near"), Location(_postBlur, "u_shutter"), Location(_postBlur, "u_samples"), Location(_postBlur, "u_size"));
        }

        if (occlusion && _postAo == 0)
        {
            _postAo = Make(PostAoFs);
            _postAoBlur = Make(PostAoBlurFs);
            (_aoDepth, _aoInverse, _aoRadius, _aoIntensity, _aoBa) = (Location(_postAo, "u_depth"), Location(_postAo, "u_inverse"),
                Location(_postAo, "u_radius"), Location(_postAo, "u_intensity"), Location(_postAo, "u_ba"));
            (_aoBlurSrc, _aoBlurApart, _aoBlurDir) = (Location(_postAoBlur, "u_ao"), Location(_postAoBlur, "u_apart"), Location(_postAoBlur, "u_dir"));
        }

        if (shafts && _postShafts == 0)
        {
            _postShafts = Make(PostShaftsFs);
            (_shaftsDepth, _shaftsBa, _shaftsSun, _shaftsDisc, _shaftsAspect, _shaftsLength, _shaftsPass, _shaftsSrc) = (Location(_postShafts, "u_depth"),
                Location(_postShafts, "u_ba"), Location(_postShafts, "u_sun"), Location(_postShafts, "u_disc"), Location(_postShafts, "u_aspect"),
                Location(_postShafts, "u_length"), Location(_postShafts, "u_pass"), Location(_postShafts, "u_src"));
        }

        uint vao;
        if (_postVao == 0)
        {
            Gl.glGenVertexArrays(1, &vao);
            _postVao = vao;
        }
    }

    /// <summary>
    /// After the scene is drawn into <paramref name="p"/>'s frame (resolved): motion blur along the velocity image, the glow's chain down and back up, then the
    /// scene plus its glow, tone mapped, into <paramref name="output"/>. <paramref name="aa"/>: smooth the edges in the last
    /// pass (the scene drawn without multisampling). <paramref name="ao"/>: ambient occlusion, <paramref name="aoRadius"/> its
    /// radius in world units, <paramref name="inverse"/> clip space to world. <paramref name="shafts"/>: light shafts this frame.
    /// </summary>
    void PostPasses(Post3D p, PostChain3D chain, DepthOfField? lens, ShaderInputs shaders, Bloom? glowAsked, MotionBlur? blur, AmbientOcclusion? ao, float aoRadius, in Matrix4x4 inverse, Shafts? shafts, ToneMapping tone, float exposure, uint output, bool aa)
    {
        PostPrograms(glowAsked != null, blur != null, ao != null, shafts != null, p.DepthFrame != 0 && !p.Motion);
        var bloom = glowAsked ?? default;
        var n = glowAsked != null ? p.Down.Length : 0;
        var radius = Math.Clamp(bloom.Radius, 0, 1);
        float Factor(int i) => BloomFactors[i] + (1.2f - 2 * BloomFactors[i]) * radius;
        Gl.glDisable(DEPTH_TEST);
        Gl.glDisable(CULL_FACE);
        Gl.glDisable(BLEND);
        Gl.glBindVertexArray(_postVao);
        var units = chain != null || lens.HasValue ? 10u : 6u;
        for (var unit = 0u; unit < units; unit++)
            Gl.glBindSampler(unit, 0);
        void DrawInto(in Level l)
        {
            Gl.glBindFramebuffer(FRAMEBUFFER, l.Frame);
            Gl.glViewport(0, 0, l.W, l.H);
        }
        static void Bind(uint unit, uint texture)
        {
            Gl.glActiveTexture(TEXTURE0 + unit);
            Gl.glBindTexture(TEXTURE_2D, texture);
        }
        if (p.DepthFrame != 0 && !p.Motion)
        {
            Gl.glUseProgram(_postDepth);
            Gl.glBindFramebuffer(FRAMEBUFFER, p.SecondFrame);
            Gl.glViewport(0, 0, p.W, p.H);
            Bind(0, p.DepthTexture);
            Gl.glUniform1i(_depthSrc, 0);
            Gl.glDrawArrays(TRIANGLES, 0, 3);
        }

        // Motion blur: the blurred scene (half size) and the tiles' moves the last pass picks by.
        var mb = blur ?? default;
        var blurred = blur != null && p.Motion;
        if (blurred)
        {
            var shutter = Math.Clamp(mb.Shutter, 0, 2);
            // The largest move in each tile, then in each tile's neighbourhood.
            Gl.glUseProgram(_postTiles);
            Gl.glUniform1i(_tilesVelocity, 0);
            Gl.glUniform1f(_tilesMax, BlurTile);
            DrawInto(p.Blocks);
            Bind(0, p.Second);
            Gl.glUniform2f(_tilesScale, p.W * shutter, p.H * shutter);
            Gl.glUniform2f(_tilesSize, p.W, p.H);
            Gl.glUniform1i(_tilesTile, BlurBlock);
            Gl.glUniform1i(_tilesStep, 2);
            Gl.glDrawArrays(TRIANGLES, 0, 3);
            DrawInto(p.Tiles);
            Bind(0, p.Blocks.Texture);
            Gl.glUniform2f(_tilesScale, 1, 1);
            Gl.glUniform2f(_tilesSize, p.Blocks.W, p.Blocks.H);
            Gl.glUniform1i(_tilesTile, BlurTile / BlurBlock);
            Gl.glUniform1i(_tilesStep, 1);
            Gl.glDrawArrays(TRIANGLES, 0, 3);
            Gl.glUseProgram(_postNear);
            DrawInto(p.Near);
            Bind(0, p.Tiles.Texture);
            Gl.glUniform1i(_nearTiles, 0);
            Gl.glDrawArrays(TRIANGLES, 0, 3);
            Gl.glUseProgram(_postBlur);
            DrawInto(p.Blurred);
            Bind(0, p.Color);
            Bind(1, p.Second);
            Bind(2, p.Near.Texture);
            Gl.glUniform1i(_blurScene, 0);
            Gl.glUniform1i(_blurVelocity, 1);
            Gl.glUniform1i(_blurNear, 2);
            Gl.glUniform1f(_blurShutter, shutter);
            Gl.glUniform1i(_blurSamples, Math.Clamp(mb.Samples, 2, 32));
            Gl.glUniform2f(_blurSize, p.W, p.H);
            Gl.glDrawArrays(TRIANGLES, 0, 3);
            Bind(2, 0);
        }
        // Ambient occlusion: the light reaching each pixel at half size, then blurred.
        var occluded = ao != null && p.Ao && p.Second != 0;
        if (occluded)
        {
            var reach = MathF.Max(aoRadius, 1e-6f);
            Gl.glUseProgram(_postAo);
            DrawInto(p.AoRaw);
            Bind(0, p.Second);
            Gl.glUniform1i(_aoBa, p.Motion ? 1 : 0);
            Gl.glUniform1i(_aoDepth, 0);
            var m = inverse;
            Gl.glUniformMatrix4fv(_aoInverse, 1, 0, (float*)&m);
            Gl.glUniform1f(_aoRadius, reach);
            Gl.glUniform1f(_aoIntensity, MathF.Max(ao.Value.Intensity, 0));
            Gl.glDrawArrays(TRIANGLES, 0, 3);
            // Along the rows into AoBlurred, then along its columns back into AoRaw.
            Gl.glUseProgram(_postAoBlur);
            Gl.glUniform1i(_aoBlurSrc, 0);
            Gl.glUniform1f(_aoBlurApart, reach * 0.5f);
            DrawInto(p.AoBlurred);
            Bind(0, p.AoRaw.Texture);
            Gl.glUniform2f(_aoBlurDir, 1, 0);
            Gl.glDrawArrays(TRIANGLES, 0, 3);
            DrawInto(p.AoRaw);
            Bind(0, p.AoBlurred.Texture);
            Gl.glUniform2f(_aoBlurDir, 0, 1);
            Gl.glDrawArrays(TRIANGLES, 0, 3);
        }
        // Light shafts: the sun's light along each ray toward it at a quarter of the size, then smoothed along the ray.
        var rays = shafts is { Seen: true } && p.Shafts && p.Second != 0 ? shafts : null;
        if (rays is { } s)
        {
            Gl.glUseProgram(_postShafts);
            Gl.glUniform1i(_shaftsDepth, 0);
            Gl.glUniform1i(_shaftsSrc, 1);
            Gl.glUniform1i(_shaftsBa, p.Motion ? 1 : 0);
            Gl.glUniform2f(_shaftsSun, s.Sun.X, s.Sun.Y);
            Gl.glUniform1f(_shaftsDisc, s.Disc);
            Gl.glUniform1f(_shaftsAspect, p.W / (float)Math.Max(p.H, 1));
            Gl.glUniform1f(_shaftsLength, s.Length);
            DrawInto(p.ShaftsRaw);
            Bind(0, p.Second);
            Gl.glUniform1i(_shaftsPass, 0);
            Gl.glDrawArrays(TRIANGLES, 0, 3);
            DrawInto(p.ShaftsSmooth);
            Bind(1, p.ShaftsRaw.Texture);
            Gl.glUniform1i(_shaftsPass, 1);
            Gl.glDrawArrays(TRIANGLES, 0, 3);
            Bind(1, 0);
        }
        // The glow reads the scene as drawn.
        if (n >= 2)
        {
            Gl.glUseProgram(_postDown);
            Gl.glUniform1i(_downSrc, 0);
            for (var i = 0; i < n; i++)
            {
                var (from, fw, fh) = i == 0 ? (p.Color, p.W, p.H) : (p.Down[i - 1].Texture, p.Down[i - 1].W, p.Down[i - 1].H);
                DrawInto(p.Down[i]);
                Bind(0, from);
                Gl.glUniform2f(_downTexel, 1f / fw, 1f / fh);
                Gl.glUniform1f(_downThreshold, i == 0 ? MathF.Max(bloom.Threshold, 0) : -1);
                Gl.glDrawArrays(TRIANGLES, 0, 3);
            }
            Gl.glUseProgram(_postUp);
            Gl.glUniform1i(_upSmall, 0);
            Gl.glUniform1i(_upLevel, 1);
            for (var i = n - 2; i >= 0; i--)
            {
                // The smallest level's own bright parts, or the glow gathered below this level.
                var (from, gain) = i == n - 2 ? (p.Down[n - 1], Factor(n - 1)) : (p.Up[i + 1], 1f);
                DrawInto(p.Up[i]);
                Bind(0, from.Texture);
                Bind(1, p.Down[i].Texture);
                Gl.glUniform2f(_upTexel, 1f / from.W, 1f / from.H);
                Gl.glUniform1f(_upSmallGain, gain);
                Gl.glUniform1f(_upLevelGain, Factor(i));
                Gl.glDrawArrays(TRIANGLES, 0, 3);
            }
        }
        var last = RunPost(p,chain,lens,shaders,inverse)?.Program.Id ?? _postLast;
        SelectPost(last);
        Gl.glUseProgram(last);
        Gl.glBindFramebuffer(FRAMEBUFFER, output);
        Gl.glViewport(0, 0, p.W, p.H);
        Bind(0, p.Color);
        // A control too small for the chain shows the scene alone.
        var glow = n >= 2 && p.Up.Length > 0;
        Bind(1, glow ? p.Up[0].Texture : p.Color);
        Gl.glUniform1i(_lastScene, 0);
        Gl.glUniform1i(_lastBloom, 1);
        Gl.glUniform1f(_lastStrength, glow ? MathF.Max(bloom.Strength, 0) : 0);
        Gl.glUniform1i(_lastTone, tone == ToneMapping.AcesFilmic ? 1 : 0);
        Gl.glUniform1f(_lastExposure, exposure);
        Gl.glUniform1i(_lastBlur, blurred ? 1 : 0);
        Bind(2, blurred ? p.Blurred.Texture : 0);
        Bind(3, blurred ? p.Near.Texture : 0);
        Gl.glUniform1i(_lastBlurred, 2);
        Gl.glUniform1i(_lastNear, 3);
        Gl.glUniform1i(_lastAa, aa ? 1 : 0);
        Bind(4, occluded ? p.AoRaw.Texture : 0);
        Gl.glUniform1i(_lastAo, 4);
        Gl.glUniform1i(_lastAoOn, !occluded ? 0 : AoShowFlag ? 2 : 1);
        Bind(5, rays != null ? p.ShaftsSmooth.Texture : 0);
        Gl.glUniform1i(_lastShafts, 5);
        Gl.glUniform1i(_lastShaftsOn, rays == null ? 0 : ShaftsShowFlag ? 2 : 1);
        var color = rays?.Color ?? Vector3.Zero;
        Gl.glUniform3fv(_lastShaftsColor, 1, (float*)&color);
        Gl.glDrawArrays(TRIANGLES, 0, 3);
        for (var unit = 0u; unit < units; unit++)
            Bind(unit, 0);
        Gl.glBindVertexArray(0);
        Gl.glUseProgram(0);
    }
}
#endif

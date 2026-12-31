using System.Diagnostics;
using System.Numerics;
using System.Text;
using DrawnUi.Draw;

namespace DrawnUi.Add3d;

/// <summary>
/// What lights a 3D control from all around, and what its polished parts mirror (three.js <c>scene.environment</c> /
/// <c>scene.background</c>): an HDR panorama, its <paramref name="Intensity"/> (1 = as the picture holds it), turned by
/// <paramref name="Rotation"/> degrees around the up axis, drawn behind the scene with <paramref name="Background"/>.
/// </summary>
public readonly record struct Environment3D(EnvironmentImage Image, float Intensity = 1, float Rotation = 0, bool Background = false);

/// <summary>
/// A rectangular studio light (a soft box, a light strip) painted into an HDR panorama while it is read
/// (<see cref="EnvironmentImage.FromHdr(byte[], int, IReadOnlyList{StudioPanel})"/>): polished parts mirror it and it lights the rest.
/// </summary>
/// <param name="Longitude">Its center around the up axis, degrees: 0 on +X, 90 on +Z.</param>
/// <param name="Elevation">Its center above the horizon, degrees: 90 straight up.</param>
/// <param name="Width">Its width as seen from the middle, degrees, before <paramref name="Roll"/>.</param>
/// <param name="Height">Its height as seen from the middle, degrees, before <paramref name="Roll"/>.</param>
/// <param name="Radiance">Its light, linear RGB, added to the panorama's; 1 = white, more = brighter than white.</param>
/// <param name="Roll">Its turn in its own plane, degrees.</param>
/// <param name="Feather">How wide its edge fades, degrees.</param>
public readonly record struct StudioPanel(float Longitude, float Elevation, float Width, float Height, Vector3 Radiance, float Roll = 0, float Feather = 1)
{
    /// <summary>Adds the panel to one row of the panorama, <paramref name="elevation"/> degrees above the horizon.</summary>
    internal void Paint(Span<float> row, float elevation)
    {
        var dy = elevation - Elevation;
        float w = Width * 0.5f, h = Height * 0.5f;
        if (!(w > 0 && h > 0) || MathF.Abs(dy) > MathF.Sqrt(w * w + h * h))
            return;
        var (sn, cs) = MathF.SinCos(Math3D.Radians(Roll));
        var softness = Math.Clamp(Feather, 0.001f, MathF.Max(MathF.Min(w, h), 0.001f));
        var step = 1080f / row.Length;
        for (var i = 0; i < row.Length; i += 3)
        {
            var around = ((i / 3 + 0.5f) * step - Longitude) % 360;
            var dx = (around < 0 ? around + 360 : around) - 180;
            var edge = MathF.Min(w - MathF.Abs(cs * dx + sn * dy), h - MathF.Abs(cs * dy - sn * dx));
            if (edge <= 0)
                continue;
            var a = MathF.Min(edge / softness, 1);
            a *= a * (3 - 2 * a);
            for (var c = 0; c < 3; c++)
                row[i + c] = MathF.Min(row[i + c] + MathF.Max(Radiance[c], 0) * a, 65504);
        }
    }
}

/// <summary>
/// An equirectangular HDR panorama (a Radiance <c>.hdr</c>, as Poly Haven publishes them), read once off the frame and shared by
/// every control that shows it. Until it is ready the controls draw with their lights' sky.
/// </summary>
public sealed class EnvironmentImage
{
    static long _next;
    readonly object _lock = new();
    readonly List<WeakReference<SkiaControl>> _watchers = new();
    EnvData _data;
    bool _failed;

    /// <summary>A Radiance <c>.hdr</c> panorama (2:1), shrunk to at most <paramref name="maxWidth"/> pixels wide (1024 is plenty on a phone, 2048 on a desktop). Reading starts at once, off the frame.</summary>
    public static EnvironmentImage FromHdr(byte[] bytes, int maxWidth = 1024) => FromHdr(bytes, maxWidth, null);

    /// <summary>
    /// The same with studio lights of your own added while it is read: long white strips give metal and glass the look of a
    /// product photo. They cost nothing while drawing. Turn them with <see cref="Environment3D.Rotation"/>.
    /// </summary>
    public static EnvironmentImage FromHdr(byte[] bytes, int maxWidth, IReadOnlyList<StudioPanel> panels)
    {
        var image = new EnvironmentImage();
        var id = Interlocked.Increment(ref _next);
        // ponytail: single-threaded Wasm runs this on the UI thread in one go; read it in frame steps as Rust does if that shows.
        Task.Run(() =>
        {
            var clock = Stopwatch.StartNew();
            EnvData data = null;
            try
            {
                data = EnvReader.Read(bytes, Math.Max(16, maxWidth), id, !EnvReader.OnGpu, panels);
                if (Add3dSettings.LogEnabled)
                    Super.Log($"[SkiaModel3D] environment {data.Levels[0].W}x{data.Levels[0].H} ready in {clock.ElapsedMilliseconds} ms");
            }
            catch (Exception e)
            {
                Super.Log($"[SkiaModel3D] the environment could not be read: {e.Message}");
            }
            image.Finish(data);
        });
        return image;
    }

    /// <summary>The panorama ready for the GPU, null while it is being read or when it could not be; <paramref name="control"/> is redrawn once it is ready.</summary>
    internal EnvData Data(SkiaControl control)
    {
        lock (_lock)
        {
            if (_data != null || _failed)
                return _data;
            if (control != null && !_watchers.Any(w => w.TryGetTarget(out var c) && c == control))
                _watchers.Add(new WeakReference<SkiaControl>(control));
            return null;
        }
    }

    void Finish(EnvData data)
    {
        SkiaControl[] wake;
        lock (_lock)
        {
            _data = data;
            _failed = data == null;
            wake = _watchers.Select(w => w.TryGetTarget(out var c) ? c : null).Where(c => c != null).ToArray();
            _watchers.Clear();
        }
        foreach (var control in wake)
            control.Update();
    }
}

/// <summary>
/// The panorama ready for the GPU, in half floats (RGBA): its levels, each half the one before, level 0 as read and levels
/// 1..<see cref="RoughMip"/> blurred as a surface of their roughness mirrors it (GGX, three.js' roughness for that size);
/// <see cref="Rough"/>, 64 x 32 bands for the rougher surfaces; <see cref="Sh"/>, 9 spherical harmonics x vec4 of the light a
/// white surface facing each way shows.
/// </summary>
internal sealed class EnvData
{
    public long Id;
    /// <summary>False: <see cref="Levels"/> are the panorama halved and nothing else, <see cref="Rough"/> is empty; the GL renderer
    /// draws the blurred levels and the bands from them (env_prefilter_fs), as three.js' PMREMGenerator does.</summary>
    public bool Filtered = true;
    public (int W, int H, ushort[] Px)[] Levels;
    public int RoughMip;
    public (int W, int H, ushort[] Px) Rough;
    public float[] Sh;

    /// <summary>The shaders' <c>u_env_look</c> for an environment: intensity, the turn's cosine and sine, the level 64 wide.</summary>
    public Vector4 Look(in Environment3D e)
    {
        var a = -Math3D.Radians(e.Rotation);
        return new Vector4(MathF.Max(0, e.Intensity), MathF.Cos(a), MathF.Sin(a), RoughMip);
    }
}

/// <summary>Reading a panorama: its pixels, its levels, the blurred levels and bands, its light (as DrawnUI for Rust's env.rs).</summary>
internal static class EnvReader
{
    /// <summary>The roughness three.js mirrors from a level 64 pixels wide, and the bands from it to 1.</summary>
    public const float Rough64 = 0.25f / 1.16f;
    public const int RoughBands = 7;
    internal const int BandW = 64, BandH = 32, BandSamples = 128;

    /// <summary>The heads that draw with GL or WebGL2 only: the blurred levels and bands are drawn on the GPU (a few ms) instead of
    /// filtered here (about 0.2 s on a desktop, more than a minute in the browser's interpreter). Metal and Vulkan take them from here.</summary>
#if OPENTK || BROWSER || WPF || WINUI
    internal const bool OnGpu = true;
#else
    internal const bool OnGpu = false;
#endif

    /// <summary>Samples per pixel of a blurred level <paramref name="w"/> wide: fewer where the lobe is narrow and the level large.</summary>
    internal static int LevelSamples(int w) => w > 256 ? 32 : w > 128 ? 64 : 128;

    /// <summary>The roughness three.js mirrors from a level <paramref name="w"/> wide.</summary>
    internal static float LevelRough(int w) => MathF.Sqrt(4f / w) / 1.16f;

    /// <summary>The roughness of rough band <paramref name="b"/>, from <see cref="Rough64"/> to 1.</summary>
    internal static float BandRough(int b) => Rough64 + (1 - Rough64) * b / (RoughBands - 1);

    /// <summary>The panorama read, halved down to 1 x 1, its light; blurred here too with <paramref name="filter"/>, else left to the GPU.</summary>
    public static EnvData Read(byte[] bytes, int maxWidth, long id, bool filter = true, IReadOnlyList<StudioPanel> panels = null)
    {
        var (at, w, h) = Header(bytes);
        var rgb = new float[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            at = Scanline(bytes, at, w, rgb, y * w * 3);
            for (var i = 0; i < (panels?.Count ?? 0); i++)
                panels[i].Paint(rgb.AsSpan(y * w * 3, w * 3), 90 - (y + 0.5f) * 180 / h);
        }
        while (w > maxWidth)
            (rgb, w, h) = Halve(rgb, w, h);
        var src = new List<(float[] Rgb, int W, int H)> { (rgb, w, h) };
        while (src[^1].W > 1 || src[^1].H > 1)
            src.Add(Halve(src[^1].Rgb, src[^1].W, src[^1].H));
        var shLevel = src.First(l => l.W <= 64);
        var sh = DiffuseSh(shLevel.Rgb, shLevel.W, shLevel.H);
        var roughMip = Math.Max(0, src.FindIndex(l => l.W <= 64));
        if (!filter)
            return new EnvData { Id = id, Filtered = false, Levels = src.Select(l => (l.W, l.H, Half(l.Rgb))).ToArray(), RoughMip = roughMip, Sh = sh };
        return Filtered(id, src, roughMip, sh);
    }

    /// <summary>A panorama left to the GPU (<see cref="EnvData.Filtered"/> false) blurred here instead: where the GPU cannot draw half floats,
    /// and the reference the GPU's levels are checked against.</summary>
    internal static EnvData Filtered(EnvData raw)
    {
        if (raw.Filtered)
            return raw;
        var src = raw.Levels.Select(l => (Float(l.Px), l.W, l.H)).ToList();
        return Filtered(raw.Id, src, raw.RoughMip, raw.Sh);
    }

    static EnvData Filtered(long id, List<(float[] Rgb, int W, int H)> src, int roughMip, float[] sh)
    {
        // The levels down to 64 wide take three.js' roughness for their size; then the bands.
        var levels = new (int, int, ushort[])[src.Count];
        levels[0] = (src[0].W, src[0].H, Half(src[0].Rgb));
        for (var k = 1; k < src.Count; k++)
        {
            var (_, lw, lh) = src[k];
            if (k > roughMip)
            {
                levels[k] = (lw, lh, Half(src[k].Rgb));
                continue;
            }
            levels[k] = (lw, lh, Half(Filter(src, lw, lh, LevelRough(lw), LevelSamples(lw))));
        }
        var bands = new float[BandW * BandH * RoughBands * 3];
        for (var b = 0; b < RoughBands; b++)
            Filter(src, BandW, BandH, BandRough(b), BandSamples).CopyTo(bands, b * BandW * BandH * 3);
        return new EnvData { Id = id, Levels = levels, RoughMip = roughMip, Rough = (BandW, BandH * RoughBands, Half(bands)), Sh = sh };
    }

    /// <summary>The header of a Radiance file: where its pixels start, its width and height (rows top down).</summary>
    internal static (int At, int W, int H) Header(byte[] bytes)
    {
        if (bytes.Length < 2 || bytes[0] != '#' || bytes[1] != '?')
            throw new FormatException("not a Radiance .hdr file");
        var at = 0;
        while (true)
        {
            var end = Array.IndexOf(bytes, (byte)'\n', at);
            if (end < 0)
                throw new FormatException("the header has no end");
            var line = Encoding.ASCII.GetString(bytes, at, end - at).Trim();
            at = end + 1;
            if (line.StartsWith("FORMAT=") && line != "FORMAT=32-bit_rle_rgbe")
                throw new FormatException($"unsupported {line}");
            if (line.StartsWith("-Y "))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 4 && parts[2] == "+X" && int.TryParse(parts[1], out var h) && int.TryParse(parts[3], out var w))
                    return (at, w, h);
                throw new FormatException("only -Y h +X w panoramas");
            }
            if (line.StartsWith('+') || line.StartsWith("-X"))
                throw new FormatException("only -Y h +X w panoramas");
        }
    }

    /// <summary>One row of RGBE pixels from <paramref name="at"/> (run-length coded or flat) into <paramref name="rgb"/> as linear RGB; where the next row starts.</summary>
    internal static int Scanline(byte[] bytes, int at, int w, float[] rgb, int to)
    {
        var rgbe = new byte[w * 4];
        if (at + 4 > bytes.Length)
            throw new FormatException("the pixels end early");
        if (w >= 8 && w < 0x8000 && bytes[at] == 2 && bytes[at + 1] == 2 && (bytes[at + 2] & 0x80) == 0)
        {
            // New run-length coding: each of the 4 bytes of the row on its own.
            at += 4;
            for (var c = 0; c < 4; c++)
                for (var x = 0; x < w;)
                {
                    int count = bytes[at++];
                    if (count > 128)
                    {
                        var v = bytes[at++];
                        for (var n = Math.Min(count - 128, w - x); n > 0; n--)
                            rgbe[x++ * 4 + c] = v;
                    }
                    else
                    {
                        if (count == 0)
                            throw new FormatException("bad run");
                        var m = Math.Min(count, w - x);
                        for (var n = 0; n < m; n++)
                            rgbe[(x + n) * 4 + c] = bytes[at + n];
                        x += m;
                        at += count;
                    }
                }
        }
        else
        {
            Array.Copy(bytes, at, rgbe, 0, w * 4);
            at += w * 4;
        }
        for (var x = 0; x < w; x++)
        {
            var e = rgbe[x * 4 + 3];
            var f = e == 0 ? 0 : MathF.ScaleB(1, e - 136);
            rgb[to++] = rgbe[x * 4] * f;
            rgb[to++] = rgbe[x * 4 + 1] * f;
            rgb[to++] = rgbe[x * 4 + 2] * f;
        }
        return at;
    }

    /// <summary>Half of a level: 2 x 2 pixels into one (wrapping around in x, the panorama's seam).</summary>
    static (float[], int, int) Halve(float[] rgb, int w, int h)
    {
        int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2);
        var o = new float[nw * nh * 3];
        for (var y = 0; y < nh; y++)
        {
            int y0 = Math.Min(y * 2, h - 1), y1 = Math.Min(y * 2 + 1, h - 1);
            for (var x = 0; x < nw; x++)
            {
                int x0 = x * 2 % w, x1 = (x * 2 + 1) % w;
                for (var c = 0; c < 3; c++)
                    o[(y * nw + x) * 3 + c] = 0.25f * (rgb[(y0 * w + x0) * 3 + c] + rgb[(y0 * w + x1) * 3 + c] + rgb[(y1 * w + x0) * 3 + c] + rgb[(y1 * w + x1) * 3 + c]);
            }
        }
        return (o, nw, nh);
    }

    /// <summary>
    /// A level of <paramref name="w"/> x <paramref name="h"/>: each pixel the panorama as a mirror of <paramref name="rough"/> shows it,
    /// GGX importance sampled (Karis 2013), each sample read from a box level as wide as its share of the lobe (Krivanek 2008).
    /// A turn around the up axis only moves along the row, so the samples are worked out once per row.
    /// </summary>
    static float[] Filter(List<(float[] Rgb, int W, int H)> src, int w, int h, float rough, int samples)
    {
        const float Pi = MathF.PI, Tau = 2 * MathF.PI;
        var o = new float[w * h * 3];
        var a2 = MathF.Max(1e-8f, rough * rough * rough * rough);
        var texel = 4 * Pi / (src[0].W * src[0].H);
        var last = src.Count - 1;
        Parallel.For(0, h, y =>
        {
            var theta = (y + 0.5f) / h * Pi;
            float st = MathF.Sin(theta), ct = MathF.Cos(theta);
            // The normal at u = 0.5 (toward +x), its tangent and bitangent.
            Vector3 n = new(st, ct, 0), t = new(-ct, st, 0), b = new(0, 0, 1);
            var rows = new (float Du, float V, int Lod, float W)[samples];
            var count = 0;
            for (var i = 0; i < samples; i++)
            {
                float x1 = (float)i / samples, x2 = ReverseBits((uint)i) / 4294967296f;
                var phi = Tau * x1;
                var ch = MathF.Sqrt((1 - x2) / (1 + (a2 - 1) * x2));
                var sh = MathF.Sqrt(MathF.Max(0, 1 - ch * ch));
                var hv = t * (sh * MathF.Cos(phi)) + b * (sh * MathF.Sin(phi)) + n * ch;
                var nl = 2 * ch * ch - 1;
                if (nl <= 0)
                    continue;
                var l = 2 * ch * hv - n;
                var d = ch * ch * (a2 - 1) + 1;
                var pdf = a2 / (Pi * d * d) / 4;
                var lod = (int)MathF.Round(Math.Clamp(0.5f * MathF.Log2(1 / (samples * pdf * texel)) + 1, 0, last));
                rows[count++] = (MathF.Atan2(l.Z, l.X) / Tau, MathF.Acos(Math.Clamp(l.Y, -1, 1)) / Pi, lod, nl);
            }
            var total = 0f;
            for (var i = 0; i < count; i++)
                total += rows[i].W;
            total = MathF.Max(total, 1e-8f);
            for (var x = 0; x < w; x++)
            {
                var u = (x + 0.5f) / w;
                float r = 0, g = 0, bl = 0;
                for (var i = 0; i < count; i++)
                {
                    var s = rows[i];
                    var c = Bilinear(src[s.Lod], u + s.Du, s.V);
                    r += c.X * s.W;
                    g += c.Y * s.W;
                    bl += c.Z * s.W;
                }
                var at = (y * w + x) * 3;
                (o[at], o[at + 1], o[at + 2]) = (r / total, g / total, bl / total);
            }
        });
        return o;
    }

    static uint ReverseBits(uint v)
    {
        v = ((v >> 1) & 0x55555555) | ((v & 0x55555555) << 1);
        v = ((v >> 2) & 0x33333333) | ((v & 0x33333333) << 2);
        v = ((v >> 4) & 0x0F0F0F0F) | ((v & 0x0F0F0F0F) << 4);
        v = ((v >> 8) & 0x00FF00FF) | ((v & 0x00FF00FF) << 8);
        return (v >> 16) | (v << 16);
    }

    /// <summary>A level read between its pixels: around in x (the seam), clamped at the poles.</summary>
    static Vector3 Bilinear((float[] Px, int W, int H) level, float u, float v)
    {
        var (px, w, h) = level;
        var x = u * w - 0.5f;
        var y = Math.Clamp(v * h - 0.5f, 0, h - 1);
        float fx0 = MathF.Floor(x), fy0 = MathF.Floor(y);
        float fx = x - fx0, fy = y - fy0;
        var x0 = (int)(((long)fx0 % w + w) % w);
        var x1 = (x0 + 1) % w;
        int y0 = (int)fy0, y1 = Math.Min(y0 + 1, h - 1);
        Vector3 At(int xx, int yy) => new(px[(yy * w + xx) * 3], px[(yy * w + xx) * 3 + 1], px[(yy * w + xx) * 3 + 2]);
        return (At(x0, y0) * (1 - fx) + At(x1, y0) * fx) * (1 - fy) + (At(x0, y1) * (1 - fx) + At(x1, y1) * fx) * fy;
    }

    /// <summary>The direction of a panorama point (u, v in 0..1, v = 0 up): y up, u = 0.5 toward +x, as three.js maps one.</summary>
    internal static Vector3 Direction(float u, float v)
    {
        var phi = (u - 0.5f) * 2 * MathF.PI;
        var theta = v * MathF.PI;
        return new Vector3(MathF.Sin(theta) * MathF.Cos(phi), MathF.Cos(theta), MathF.Sin(theta) * MathF.Sin(phi));
    }

    /// <summary>The 9 real spherical harmonics at <paramref name="d"/> (the shaders' <c>dui_env_diffuse</c> order).</summary>
    internal static float[] Basis(Vector3 d)
    {
        var (x, y, z) = (d.X, d.Y, d.Z);
        return [0.282095f, 0.488603f * y, 0.488603f * z, 0.488603f * x, 1.092548f * x * y, 1.092548f * y * z, 0.315392f * (3 * z * z - 1), 1.092548f * x * z, 0.546274f * (x * x - y * y)];
    }

    /// <summary>The light a white surface facing each way shows, as 9 harmonics x vec4 (Ramamoorthi and Hanrahan 2001: the panorama's harmonics times the cosine lobe's, over pi).</summary>
    static float[] DiffuseSh(float[] rgb, int w, int h)
    {
        var sh = new float[36];
        for (var y = 0; y < h; y++)
        {
            var v = (y + 0.5f) / h;
            var solid = 2 * MathF.PI / w * (MathF.PI / h) * MathF.Sin(v * MathF.PI);
            for (var x = 0; x < w; x++)
            {
                var b = Basis(Direction((x + 0.5f) / w, v));
                for (var k = 0; k < 9; k++)
                    for (var c = 0; c < 3; c++)
                        sh[k * 4 + c] += rgb[(y * w + x) * 3 + c] * b[k] * solid;
            }
        }
        // The cosine lobe per band (pi, 2pi/3, pi/4), over pi.
        float[] lobe = [1, 2 / 3f, 2 / 3f, 2 / 3f, 0.25f, 0.25f, 0.25f, 0.25f, 0.25f];
        for (var k = 0; k < 9; k++)
            for (var c = 0; c < 3; c++)
                sh[k * 4 + c] *= lobe[k];
        return sh;
    }

    /// <summary>RGBA half floats as linear RGB.</summary>
    internal static float[] Float(ushort[] px)
    {
        var o = new float[px.Length / 4 * 3];
        for (int i = 0, j = 0; j < px.Length; i += 3, j += 4)
        {
            o[i] = (float)BitConverter.UInt16BitsToHalf(px[j]);
            o[i + 1] = (float)BitConverter.UInt16BitsToHalf(px[j + 1]);
            o[i + 2] = (float)BitConverter.UInt16BitsToHalf(px[j + 2]);
        }
        return o;
    }

    /// <summary>Linear RGB as RGBA half floats.</summary>
    static ushort[] Half(float[] rgb)
    {
        var o = new ushort[rgb.Length / 3 * 4];
        var one = BitConverter.HalfToUInt16Bits((Half)1f);
        for (int i = 0, j = 0; i < rgb.Length; i += 3, j += 4)
        {
            o[j] = BitConverter.HalfToUInt16Bits((Half)Math.Min(rgb[i], 65504f));
            o[j + 1] = BitConverter.HalfToUInt16Bits((Half)Math.Min(rgb[i + 1], 65504f));
            o[j + 2] = BitConverter.HalfToUInt16Bits((Half)Math.Min(rgb[i + 2], 65504f));
            o[j + 3] = one;
        }
        return o;
    }
}

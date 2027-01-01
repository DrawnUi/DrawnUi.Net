#if WORLD3D_METAL
#define WORLD_METAL
#endif

#if OPENTK || BROWSER || WPF || WINUI || WINDOWS || WORLD_METAL || ANDROID
#nullable enable
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DrawnUi.Add3d;

/// <summary>A GLB with its meshes, pictures and clips already unpacked: the slow part of an import, done
/// off the render thread while the world draws on. For one ImportGlb; dispose it when it is not imported.</summary>
public sealed unsafe partial class GlbFile3D : IDisposable
{
    nint _file;

    GlbFile3D(nint file) => _file = file;

    /// <summary>Read on a pool thread; in the browser, which has none, a picture at a time between frames.</summary>
    public static Task<GlbFile3D> ReadAsync(byte[] glb)
    {
        ArgumentNullException.ThrowIfNull(glb);
#if BROWSER
        return ReadInSteps(glb);
#else
        return Task.Run(() => Read(glb));
#endif
    }

    static GlbFile3D Open(byte[] glb)
    {
        World3DGl.UsePictures();
        fixed (byte* p = glb)
            return new(World3DGl.dui_glb_open_v1(p, (uint)glb.Length));
    }

    /// <summary>This file, or the reason why it could not be read.</summary>
    GlbFile3D Checked()
    {
        if (_file == 0)
            throw new InvalidDataException("Cannot import GLB: file is empty.");

        uint length = World3DGl.dui_glb_error_v1(_file, out var text);
        if (length == 0)
            return this;

        var error = Encoding.UTF8.GetString(text, (int)length);
        Dispose();
        throw new InvalidDataException(error);
    }

    /// <summary>Read on this thread, any one.</summary>
    public static GlbFile3D Read(byte[] glb)
    {
        ArgumentNullException.ThrowIfNull(glb);
        World3DGl.UsePictures();
        fixed (byte* p = glb)
            return new GlbFile3D(World3DGl.dui_glb_read_v1(p, (uint)glb.Length)).Checked();
    }

    internal nint Take()
    {
        var file = Interlocked.Exchange(ref _file, 0);
        ObjectDisposedException.ThrowIf(file == 0, this);
        GC.SuppressFinalize(this);
        return file;
    }

    public void Dispose()
    {
        var file = Interlocked.Exchange(ref _file, 0);
        if (file != 0)
            World3DGl.dui_glb_free_v1(file);

        GC.SuppressFinalize(this);
    }

    ~GlbFile3D() => Dispose();
}

// No await in unsafe code.
partial class GlbFile3D
{
    /// <summary>Read on this thread, a few milliseconds at a time.</summary>
    internal static async Task<GlbFile3D> ReadInSteps(byte[] glb)
    {
        var file = Open(glb);
        while (World3DGl.dui_glb_step_v1(file._file, 4) == 0)
            await Task.Delay(1);

        return file.Checked();
    }
}

public sealed unsafe partial class World3DGl
{
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    internal static extern nint dui_glb_read_v1(byte* data, uint length);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    internal static extern nint dui_glb_open_v1(byte* data, uint length);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    internal static extern uint dui_glb_step_v1(nint file, float budget);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    internal static extern uint dui_glb_error_v1(nint file, out byte* text);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    internal static extern void dui_glb_free_v1(nint file);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_import_file_v1(ulong id, nint file, uint copies, out byte* result);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern uint dui_world_map_file_v1(ulong id, uint index, uint slot, byte* file, uint length, uint repeat);

#if !(IOS || MACCATALYST || MACOS || BROWSER)
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern void dui_world_transcoder_v1(nint transcode);
#endif

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern void dui_world_decoder_v1(delegate* unmanaged[Cdecl]<byte*, uint, byte*, uint, uint*, uint> decode);

    static bool _pictures3D;

    /// <summary>
    /// Before the native library reads a file or a picture: PNG, JPEG and WebP come from the app's SkiaSharp, KTX2 from
    /// the package DrawnUi.Add3d.Ktx2 where it is a library of its own.
    /// </summary>
    internal static void UsePictures()
    {
        if (_pictures3D)
            return;

#if !(IOS || MACCATALYST || MACOS || BROWSER)
        if (NativeCodecs.Transcoder is not 0 and var transcode)
            dui_world_transcoder_v1(transcode);
#endif

        dui_world_decoder_v1(&DecodePicture);
        _pictures3D = true;
    }

    /// <summary>
    /// The native library asks for a picture, from any thread: first for its size alone (<paramref name="target"/> null),
    /// then for its unpremultiplied RGBA. 1 = done, 0 = not a picture; an exception never leaves it.
    /// </summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    static uint DecodePicture(byte* file, uint length, byte* target, uint capacity, uint* size)
    {
        try
        {
            return Scene3D.DecodeImage(file, (int)length, target, capacity, size) ? 1u : 0u;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>ImportGlb of a file read ahead, which is used up.</summary>
    public ImportedModel3D ImportGlb(GlbFile3D file) => ImportGlbCopies(file, 1)[0];

    /// <summary>ImportGlbCopies of a file read ahead, which is used up.</summary>
    public ImportedModel3D[] ImportGlbCopies(GlbFile3D file, int copies)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (copies < 1 || copies > 1_000_000)
            throw new ArgumentOutOfRangeException(nameof(copies));

        CheckLive();
        uint length = dui_world_import_file_v1(_id, file.Take(), (uint)copies, out var result);
        return Imported(result, length, copies);
    }

    /// <summary>A map from an image file: PNG, JPEG, WebP, or KTX2 with the package DrawnUi.Add3d.Ktx2,
    /// which stays compressed on the GPU with the mipmaps it brings. For a material without this map yet.</summary>
    public void SetMapFile(int index, Map slot, byte[] file, bool repeat = true)
    {
        CheckLive();
        ArgumentNullException.ThrowIfNull(file);
        UsePictures();
        fixed (byte* p = file)
            if (index < 0 || dui_world_map_file_v1(_id, (uint)index, (uint)slot, p, (uint)file.Length, repeat ? 1u : 0u) == 0)
                throw new ArgumentException(IsKtx2(file) && !NativeCodecs.Ktx2
                    ? NativeCodecs.NoKtx2 : "Invalid group, slot or image file.");
    }

    static bool IsKtx2(byte[] file) => file.Length > 12 && file[0] == 0xAB && file[1] == 'K' && file[2] == 'T' && file[3] == 'X';
}
#endif

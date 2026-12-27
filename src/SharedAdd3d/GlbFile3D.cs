#if MACOS || WORLD3D_METAL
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
public sealed unsafe class GlbFile3D : IDisposable
{
    nint _file;

    GlbFile3D(nint file) => _file = file;

    /// <summary>Read on a pool thread; in the browser, which has none, on the caller's.</summary>
    public static Task<GlbFile3D> ReadAsync(byte[] glb)
    {
        ArgumentNullException.ThrowIfNull(glb);
#if BROWSER
        try
        {
            return Task.FromResult(Read(glb));
        }
        catch (Exception e)
        {
            return Task.FromException<GlbFile3D>(e);
        }
#else
        return Task.Run(() => Read(glb));
#endif
    }

    /// <summary>Read on this thread, any one.</summary>
    public static GlbFile3D Read(byte[] glb)
    {
        ArgumentNullException.ThrowIfNull(glb);
        World3DGl.UseKtx2();
        fixed (byte* p = glb)
        {
            var file = World3DGl.dui_glb_read_v1(p, (uint)glb.Length);
            if (file == 0)
                throw new InvalidDataException("Cannot import GLB: file is empty.");

            uint length = World3DGl.dui_glb_error_v1(file, out var text);
            if (length == 0)
                return new(file);

            var error = Encoding.UTF8.GetString(text, (int)length);
            World3DGl.dui_glb_free_v1(file);
            throw new InvalidDataException(error);
        }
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

public sealed unsafe partial class World3DGl
{
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    internal static extern nint dui_glb_read_v1(byte* data, uint length);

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

#if !(IOS || MACCATALYST || BROWSER)
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Dll, CallingConvention=CallingConvention.Cdecl)]
    static extern void dui_world_transcoder_v1(nint transcode);
#endif

    static bool _ktx2;

    /// <summary>KTX2 pictures through the package DrawnUi.Add3d.Ktx2, where it is a library of its own.</summary>
    internal static void UseKtx2()
    {
        if (_ktx2)
            return;

#if !(IOS || MACCATALYST || BROWSER)
        if (NativeCodecs.Transcoder is not 0 and var transcode)
            dui_world_transcoder_v1(transcode);
#endif

        _ktx2 = true;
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
        UseKtx2();
        fixed (byte* p = file)
            if (index < 0 || dui_world_map_file_v1(_id, (uint)index, (uint)slot, p, (uint)file.Length, repeat ? 1u : 0u) == 0)
                throw new ArgumentException(IsKtx2(file) && !NativeCodecs.Ktx2
                    ? NativeCodecs.NoKtx2 : "Invalid group, slot or image file.");
    }

    static bool IsKtx2(byte[] file) => file.Length > 12 && file[0] == 0xAB && file[1] == 'K' && file[2] == 'T' && file[3] == 'X';
}
#endif

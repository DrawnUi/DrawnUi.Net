using System.Runtime.InteropServices;

namespace DrawnUi.Add3d;

/// <summary>
/// The decoders for compressed glTF models. Meshopt is part of the native Add3D library; KTX2 pictures come with the
/// package DrawnUi.Add3d.Ktx2: on Android and desktop as a small library of its own (drawnui_codecs), in the browser and
/// on iPhone, where libraries are linked into the app, as a build of the Add3D library that has them.
/// Asked only when a model is compressed: a plain model needs no native library.
/// </summary>
static unsafe class NativeCodecs
{
    internal const string NoKtx2 = "This model's pictures are KTX2. Add the NuGet package DrawnUi.Add3d.Ktx2.";

#if BROWSER
    internal const string NoMeshopt = "This model is compressed with Meshopt. Add <Add3DEnableWorld>true</Add3DEnableWorld> to the app's project file: it links the native Add3D library that reads it.";
#else
    internal const string NoMeshopt = "This model is compressed with Meshopt. The native Add3D library that reads it is missing or older than this package.";
#endif

    // The export's contract, never changed under this name (a new meaning takes a new name, _v2), because an app can hold
    // libraries of different versions: kind 0 = a KTX2 picture to RGBA, 1 = Meshopt attributes, 2 = triangles, 3 = indices.
    // Returns 1 = done, 0 = broken or unsupported data, 2 = this library has no KTX2.
    const uint NoSuchDecoder = 2;

#if !(IOS || MACCATALYST || MACOS) || WORLD3D_METAL
#if IOS || MACCATALYST || MACOS
    const string Library = "__Internal";
#else
    const string Library = "drawnui_add3d";
#endif

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    static extern uint dui_decode_v1(int kind, byte* source, int length, byte* target, int capacity, int stride, int filter, int khr);
#else
    // no native Add3D library was linked into this build
    static uint dui_decode_v1(int kind, byte* source, int length, byte* target, int capacity, int stride, int filter, int khr) =>
        throw new DllNotFoundException();
#endif

#if !(IOS || MACCATALYST || MACOS || BROWSER)
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport("drawnui_codecs", EntryPoint = "dui_decode_v1", CallingConvention = CallingConvention.Cdecl)]
    static extern uint DecodeExtra(int kind, byte* source, int length, byte* target, int capacity, int stride, int filter, int khr);
#endif

    static readonly uint? Main = Ask(false);

    static readonly uint? Extra = Main is { } main && main != NoSuchDecoder ? null : Ask(true);

    internal static bool Meshopt => Main != null || Extra != null;

    internal static bool Ktx2 => Has(Main) || Has(Extra);

    /// <summary>KTX2 transcoding of the library DrawnUi.Add3d.Ktx2 brings, for World3D to call; 0 where the Add3D library
    /// has it itself, or without that package.</summary>
    internal static nint Transcoder
    {
        get
        {
#if !(IOS || MACCATALYST || MACOS || BROWSER)
            if (!Has(Main) && NativeLibrary.TryLoad("drawnui_codecs", typeof(NativeCodecs).Assembly,
                    DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories, out var library)
                && NativeLibrary.TryGetExport(library, "dui_transcode_v1", out var transcode))
                return transcode;
#endif

            return 0;
        }
    }

    static bool Has(uint? answer) => answer is { } a && a != NoSuchDecoder;

    /// <summary>What a library answers to an empty KTX2 picture; null when it is not there or has no decoders.</summary>
    static uint? Ask(bool extra)
    {
        byte source = 0, target = 0;
        try
        {
            return Call(extra, 0, &source, 1, &target, 1, 0, 0, 0);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return null;
        }
    }

    static uint Call(bool extra, int kind, byte* source, int length, byte* target, int capacity, int stride, int filter, int khr)
    {
#if !(IOS || MACCATALYST || MACOS || BROWSER)
        if (extra)
            return DecodeExtra(kind, source, length, target, capacity, stride, filter, khr);
#else
        if (extra)
            throw new DllNotFoundException();
#endif
        return dui_decode_v1(kind, source, length, target, capacity, stride, filter, khr);
    }

    /// <summary>1 = the target is filled.</summary>
    internal static uint Decode(int kind, byte* source, int length, byte* target, int capacity, int stride, int filter, bool khr) =>
        Call(kind == 0 ? !Has(Main) : Main == null, kind, source, length, target, capacity, stride, filter, khr ? 1 : 0);
}

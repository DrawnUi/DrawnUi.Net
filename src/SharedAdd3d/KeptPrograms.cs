#if !(BROWSER || IOS || MACCATALYST || MACOS)
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace DrawnUi.Add3d;

/// <summary>
/// Linked programs kept on disk on Windows: ANGLE builds every program again at each start of the app and takes a
/// finished one back in about a millisecond. One file per program in the user's local app data, named after the driver
/// and the shader texts: another driver or a changed shader never finds an old file. A file the driver refuses or that is
/// damaged is dropped and the program is built as without it. World3D does the same in Rust (kept.rs), in the same folder.
/// </summary>
internal static unsafe class KeptPrograms
{
    /// <summary>More than this in the folder: it is emptied. ponytail: no last-used order, a full app is about 2 MB.</summary>
    const long Limit = 64 << 20;

    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DrawnUI", "Add3D");

    static int _cleaned;

    /// <summary>The driver keeps no programs itself: ANGLE, the only OpenGL ES on Windows.</summary>
    static bool On => OperatingSystem.IsWindows() && !Gl.Desktop;

    static string Driver(uint name) => Marshal.PtrToStringAnsi((nint)Gl.glGetString(name)) ?? "";

    /// <summary>The linked program of an earlier start, 0 when there is none.</summary>
    public static uint Find(string vs, string fs, out string file)
    {
        file = null;
        if (!On)
            return 0;

        var key = string.Join('\0', Driver(0x1F01), Driver(0x1F02), vs, fs); // GL_RENDERER, GL_VERSION
        file = Path.Combine(Folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)), 0, 16) + ".program");
        return Load(file);
    }

    /// <summary>The program of this file, 0 when it is missing or cannot be used any more.</summary>
    internal static uint Load(string file)
    {
        if (!File.Exists(file))
            return 0;

        try
        {
            var all = File.ReadAllBytes(file);
            if (all.Length > 36 && SHA256.HashData(all.AsSpan(32)).AsSpan().SequenceEqual(all.AsSpan(0, 32)))
            {
                var program = Gl.glCreateProgram();
                fixed (byte* p = &all[36])
                    Gl.glProgramBinary(program, BitConverter.ToUInt32(all, 32), p, all.Length - 36);
                int ok;
                Gl.glGetProgramiv(program, 0x8B82, &ok); // LINK_STATUS
                if (ok != 0)
                    return program;

                Gl.glDeleteProgram(program);
                Gl.glGetError(); // a format the driver no longer takes
            }

            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // not readable: built as without it
        }

        return 0;
    }

    /// <summary>Takes the program from the driver; the file is written off the render thread.</summary>
    internal static Task Save(uint program, string file)
    {
        int size;
        Gl.glGetProgramiv(program, 0x8741, &size); // PROGRAM_BINARY_LENGTH
        if (size <= 0)
            return Task.CompletedTask;

        var all = new byte[36 + size];
        uint format;
        fixed (byte* p = &all[36])
            Gl.glGetProgramBinary(program, size, &size, &format, p);
        if (size <= 0)
            return Task.CompletedTask;

        Array.Resize(ref all, 36 + size);
        BitConverter.TryWriteBytes(all.AsSpan(32), format);
        return Write(file, all);
    }

    static Task Write(string file, byte[] all)
    {
        return Task.Run(() =>
        {
            try
            {
                SHA256.HashData(all.AsSpan(32), all);
                var folder = Path.GetDirectoryName(file);
                Directory.CreateDirectory(folder);
                if (Interlocked.Exchange(ref _cleaned, 1) == 0)
                    Clean(folder, Limit);

                // Whole or not at all; a file that cannot be written only costs the build next time.
                var temp = $"{file}.{Environment.ProcessId}.tmp";
                File.WriteAllBytes(temp, all);
                File.Move(temp, file, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        });
    }

    static void Clean(string folder, long limit)
    {
        var files = new DirectoryInfo(folder).GetFiles().Where(f => f.Extension is ".program" or ".tmp").ToList();
        if (files.Sum(f => f.Length) > limit)
            files.ForEach(f => f.Delete());
    }
}
#endif

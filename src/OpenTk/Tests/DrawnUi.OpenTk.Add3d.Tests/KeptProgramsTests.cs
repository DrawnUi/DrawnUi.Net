using System.Runtime.InteropServices;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using Xunit;

namespace DrawnUi.Add3d;

/// <summary>A linked program goes to disk and comes back; a damaged file is dropped.</summary>
[Collection("Post GL")]
public class KeptProgramsTests
{
    [Fact]
    public void A_kept_program_comes_back_and_a_damaged_file_is_dropped()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings
        {
            StartVisible = false,
            StartFocused = false,
            ClientSize = new(64, 64),
            API = ContextAPI.OpenGL,
            APIVersion = new Version(4, 1),
            Profile = ContextProfile.Core,
        });
        window.MakeCurrent();
        var file = Path.Combine(Path.GetTempPath(), $"drawnui-add3d-net-{Environment.ProcessId}", "one.program");
        var write = Write(file);
        Assert.True(write.Wait(20_000));
        Check(file);
        Directory.Delete(Path.GetDirectoryName(file)!);
    }

    static unsafe uint Shader(uint kind, string text)
    {
        var s = Gl.glCreateShader(kind);
        var p = (byte*)Marshal.StringToHGlobalAnsi(text);
        var n = text.Length;
        Gl.glShaderSource(s, 1, &p, &n);
        Gl.glCompileShader(s);
        Marshal.FreeHGlobal((nint)p);
        return s;
    }

    static unsafe Task Write(string file)
    {
        var program = Gl.glCreateProgram();
        Gl.glAttachShader(program, Shader(0x8B31, "#version 330 core\nuniform vec4 u_place; void main() { gl_Position = u_place; }"));
        Gl.glAttachShader(program, Shader(0x8B30, "#version 330 core\nuniform vec4 u_ink; out vec4 o; void main() { o = u_ink; }"));
        Gl.glLinkProgram(program);
        return KeptPrograms.Save(program, file);
    }

    static unsafe void Check(string file)
    {
        Assert.True(File.Exists(file));
        var back = KeptPrograms.Load(file);
        Assert.NotEqual(0u, back);
        fixed (byte* name = "u_ink\0"u8)
            Assert.True(Gl.glGetUniformLocation(back, name) >= 0);

        var all = File.ReadAllBytes(file);
        all[^1] ^= 1;
        File.WriteAllBytes(file, all);
        Assert.Equal(0u, KeptPrograms.Load(file));
        Assert.False(File.Exists(file));
        Assert.Equal(0u, KeptPrograms.Load(file));
        Assert.Equal(0u, Gl.glGetError());
    }
}

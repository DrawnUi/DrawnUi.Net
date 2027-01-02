using System.Runtime.InteropServices;

#if !(IOS || MACCATALYST || MACOS) // Apple heads draw with Metal only: no GL entry points, no OpenGLES framework linked

namespace DrawnUi.Add3d;

/// <summary>
/// The GL ES 3 / WebGL2 entry points the renderer (Renderer3D) calls. The web heads (Blazor and pure WebAssembly) import
/// them from the emscripten GL library libSkiaSharp is linked with, under the module name the wasm pinvoke generator
/// knows; the MAUI and WPF heads from the system GL ES library (Android) or ANGLE (Windows), both named libGLESv2; the
/// OpenTK head from the desktop OpenGL driver (3.3 core and up), through GLFW. Called only on a canvas drawing with GL,
/// with its context current.
/// </summary>
internal static unsafe class Gl
{
#if OPENTK
    /// <summary>
    /// Desktop OpenGL: the shaders are GLSL 330 core instead of GLSL ES 300. False when the window draws through ANGLE
    /// (an OpenGL ES 3 context), read from the context's version string.
    /// </summary>
    public static readonly bool Desktop;
    static delegate* unmanaged<float, void> _glClearDepthf;

    // Desktop GL exports only GL 1.1 from opengl32.dll on Windows: every entry point is looked up through GLFW, once,
    // the first time the renderer runs (on the canvas's GL thread, its context current).
    static delegate* unmanaged<uint, uint> _glCreateShader;
    static delegate* unmanaged<uint, int, byte**, int*, void> _glShaderSource;
    static delegate* unmanaged<uint, void> _glCompileShader;
    static delegate* unmanaged<uint, uint, int*, void> _glGetShaderiv;
    static delegate* unmanaged<uint, int, int*, byte*, void> _glGetShaderInfoLog;
    static delegate* unmanaged<uint> _glCreateProgram;
    static delegate* unmanaged<uint, uint, void> _glAttachShader;
    static delegate* unmanaged<uint, void> _glLinkProgram;
    static delegate* unmanaged<uint, void> _glDeleteProgram;
    static delegate* unmanaged<uint, void> _glDeleteShader;
    static delegate* unmanaged<uint, uint, int*, void> _glGetProgramiv;
    static delegate* unmanaged<uint, byte*> _glGetString;
    static delegate* unmanaged<uint, uint, byte*> _glGetStringi;
    static delegate* unmanaged<uint, byte*, int> _glGetUniformLocation;
    static delegate* unmanaged<uint, void> _glUseProgram;
    static delegate* unmanaged<int, uint*, void> _glGenBuffers;
    static delegate* unmanaged<uint, uint, void> _glBindBuffer;
    static delegate* unmanaged<uint, nint, void*, uint, void> _glBufferData;
    static delegate* unmanaged<int, uint*, void> _glGenVertexArrays;
    static delegate* unmanaged<uint, void> _glBindVertexArray;
    static delegate* unmanaged<uint, void> _glEnableVertexAttribArray;
    static delegate* unmanaged<uint, int, uint, byte, int, nint, void> _glVertexAttribPointer;
    static delegate* unmanaged<uint, float, float, float, float, void> _glVertexAttrib4f;
    static delegate* unmanaged<int, uint*, void> _glGenTextures;
    static delegate* unmanaged<int, uint*, void> _glDeleteTextures;
    static delegate* unmanaged<uint, uint, void> _glBindTexture;
    static delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void> _glTexImage2D;
    static delegate* unmanaged<uint, uint, int, void> _glTexParameteri;
    static delegate* unmanaged<uint, void> _glGenerateMipmap;
    static delegate* unmanaged<uint, void> _glActiveTexture;
    static delegate* unmanaged<uint, uint, void> _glBindSampler;
    static delegate* unmanaged<uint, int, void> _glPixelStorei;
    static delegate* unmanaged<int, uint*, void> _glGenRenderbuffers;
    static delegate* unmanaged<int, uint*, void> _glDeleteRenderbuffers;
    static delegate* unmanaged<uint, uint, void> _glBindRenderbuffer;
    static delegate* unmanaged<uint, uint, int, int, void> _glRenderbufferStorage;
    static delegate* unmanaged<uint, int, uint, int, int, void> _glRenderbufferStorageMultisample;
    static delegate* unmanaged<uint, uint, uint, int, int*, void> _glGetInternalformativ;
    static delegate* unmanaged<uint, int, uint*, void> _glInvalidateFramebuffer;
    static delegate* unmanaged<uint, uint, void> _glVertexAttribDivisor;
    static delegate* unmanaged<uint, int, uint, nint, int, void> _glDrawElementsInstanced;
    static delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void> _glTexSubImage2D;
    static delegate* unmanaged<int, int, int, int, int, int, int, int, uint, uint, void> _glBlitFramebuffer;
    static delegate* unmanaged<uint, int*, void> _glGetIntegerv;
    static delegate* unmanaged<int, uint*, void> _glGenFramebuffers;
    static delegate* unmanaged<int, uint*, void> _glDeleteFramebuffers;
    static delegate* unmanaged<uint, uint, void> _glBindFramebuffer;
    static delegate* unmanaged<uint, uint, uint, uint, int, void> _glFramebufferTexture2D;
    static delegate* unmanaged<uint, uint, uint, uint, void> _glFramebufferRenderbuffer;
    static delegate* unmanaged<int, int, int, int, void> _glViewport;
    static delegate* unmanaged<float, float, float, float, void> _glClearColor;
    static delegate* unmanaged<double, void> _glClearDepth;
    static delegate* unmanaged<uint, void> _glClear;
    static delegate* unmanaged<uint, void> _glEnable;
    static delegate* unmanaged<uint, void> _glDisable;
    static delegate* unmanaged<byte, void> _glDepthMask;
    static delegate* unmanaged<byte, byte, byte, byte, void> _glColorMask;
    static delegate* unmanaged<uint, void> _glDepthFunc;
    static delegate* unmanaged<uint, void> _glCullFace;
    static delegate* unmanaged<uint, void> _glFrontFace;
    static delegate* unmanaged<uint, uint, void> _glBlendFunc;
    static delegate* unmanaged<int, int, byte, float*, void> _glUniformMatrix4fv;
    static delegate* unmanaged<int, int, float*, void> _glUniform4fv;
    static delegate* unmanaged<int, int, float*, void> _glUniform3fv;
    static delegate* unmanaged<int, int, void> _glUniform1i;
    static delegate* unmanaged<int, float, void> _glUniform1f;
    static delegate* unmanaged<int, float, float, void> _glUniform2f;
    static delegate* unmanaged<uint, int, uint, nint, void> _glDrawElements;
    static delegate* unmanaged<int, int, int*, void> _glUniform1iv;
    static delegate* unmanaged<int, int, int*, void> _glUniform2iv;
    static delegate* unmanaged<int, int, int*, void> _glUniform3iv;
    static delegate* unmanaged<int, int, int*, void> _glUniform4iv;
    static delegate* unmanaged<int, int, float*, void> _glUniform1fv;
    static delegate* unmanaged<int, int, float*, void> _glUniform2fv;
    static delegate* unmanaged<int, int, byte, float*, void> _glUniformMatrix2fv;
    static delegate* unmanaged<int, int, byte, float*, void> _glUniformMatrix3fv;
    static delegate* unmanaged<float, float, void> _glPolygonOffset;
    static delegate* unmanaged<int, uint*, void> _glDrawBuffers;
    static delegate* unmanaged<uint, void> _glReadBuffer;
    static delegate* unmanaged<uint, int, int, void> _glDrawArrays;
    static delegate* unmanaged<int, uint*, void> _glGenSamplers;
    static delegate* unmanaged<uint, uint, int, void> _glSamplerParameteri;
    static delegate* unmanaged<uint, void> _glDisableVertexAttribArray;
    static delegate* unmanaged<int, int, int, int, uint, uint, void*, void> _glReadPixels;
    static delegate* unmanaged<uint, uint> _glCheckFramebufferStatus;
    static delegate* unmanaged<int, uint*, void> _glDeleteBuffers;
    static delegate* unmanaged<uint, uint, nint> _glFenceSync;
    static delegate* unmanaged<nint, uint, ulong, uint> _glClientWaitSync;
    static delegate* unmanaged<nint, void> _glDeleteSync;
    static delegate* unmanaged<uint, nint, nint, uint, void*> _glMapBufferRange;
    static delegate* unmanaged<uint, byte> _glUnmapBuffer;
    static delegate* unmanaged<uint> _glGetError;
    static delegate* unmanaged<uint, int, int*, uint*, void*, void> _glGetProgramBinary;
    static delegate* unmanaged<uint, uint, void*, int, void> _glProgramBinary;

    static Gl()
    {
        var getString = (delegate* unmanaged<uint, byte*>)Load("glGetString");
        var version = Marshal.PtrToStringAnsi((nint)getString(0x1F02)) ?? ""; // GL_VERSION
        Desktop = !version.StartsWith("OpenGL ES", StringComparison.Ordinal);

        _glCreateShader = (delegate* unmanaged<uint, uint>)Load("glCreateShader");
        _glGetError = (delegate* unmanaged<uint>)Load("glGetError");
        // OpenGL ES 3 and OpenGL 4.1: null on an older one, where KeptPrograms does not call them.
        _glGetProgramBinary = (delegate* unmanaged<uint, int, int*, uint*, void*, void>)OpenTK.Windowing.GraphicsLibraryFramework.GLFW.GetProcAddress("glGetProgramBinary");
        _glProgramBinary = (delegate* unmanaged<uint, uint, void*, int, void>)OpenTK.Windowing.GraphicsLibraryFramework.GLFW.GetProcAddress("glProgramBinary");
        _glShaderSource = (delegate* unmanaged<uint, int, byte**, int*, void>)Load("glShaderSource");
        _glCompileShader = (delegate* unmanaged<uint, void>)Load("glCompileShader");
        _glGetShaderiv = (delegate* unmanaged<uint, uint, int*, void>)Load("glGetShaderiv");
        _glGetShaderInfoLog = (delegate* unmanaged<uint, int, int*, byte*, void>)Load("glGetShaderInfoLog");
        _glCreateProgram = (delegate* unmanaged<uint>)Load("glCreateProgram");
        _glAttachShader = (delegate* unmanaged<uint, uint, void>)Load("glAttachShader");
        _glLinkProgram = (delegate* unmanaged<uint, void>)Load("glLinkProgram");
        _glDeleteProgram = (delegate* unmanaged<uint, void>)Load("glDeleteProgram");
        _glDeleteShader = (delegate* unmanaged<uint, void>)Load("glDeleteShader");
        _glGetProgramiv = (delegate* unmanaged<uint, uint, int*, void>)Load("glGetProgramiv");
        _glGetString = (delegate* unmanaged<uint, byte*>)Load("glGetString");
        _glGetStringi = (delegate* unmanaged<uint, uint, byte*>)Load("glGetStringi");
        _glGetUniformLocation = (delegate* unmanaged<uint, byte*, int>)Load("glGetUniformLocation");
        _glUseProgram = (delegate* unmanaged<uint, void>)Load("glUseProgram");
        _glGenBuffers = (delegate* unmanaged<int, uint*, void>)Load("glGenBuffers");
        _glBindBuffer = (delegate* unmanaged<uint, uint, void>)Load("glBindBuffer");
        _glBufferData = (delegate* unmanaged<uint, nint, void*, uint, void>)Load("glBufferData");
        _glGenVertexArrays = (delegate* unmanaged<int, uint*, void>)Load("glGenVertexArrays");
        _glBindVertexArray = (delegate* unmanaged<uint, void>)Load("glBindVertexArray");
        _glEnableVertexAttribArray = (delegate* unmanaged<uint, void>)Load("glEnableVertexAttribArray");
        _glVertexAttribPointer = (delegate* unmanaged<uint, int, uint, byte, int, nint, void>)Load("glVertexAttribPointer");
        _glVertexAttrib4f = (delegate* unmanaged<uint, float, float, float, float, void>)Load("glVertexAttrib4f");
        _glGenTextures = (delegate* unmanaged<int, uint*, void>)Load("glGenTextures");
        _glDeleteTextures = (delegate* unmanaged<int, uint*, void>)Load("glDeleteTextures");
        _glBindTexture = (delegate* unmanaged<uint, uint, void>)Load("glBindTexture");
        _glTexImage2D = (delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)Load("glTexImage2D");
        _glTexParameteri = (delegate* unmanaged<uint, uint, int, void>)Load("glTexParameteri");
        _glGenerateMipmap = (delegate* unmanaged<uint, void>)Load("glGenerateMipmap");
        _glActiveTexture = (delegate* unmanaged<uint, void>)Load("glActiveTexture");
        _glBindSampler = (delegate* unmanaged<uint, uint, void>)Load("glBindSampler");
        _glPixelStorei = (delegate* unmanaged<uint, int, void>)Load("glPixelStorei");
        _glGenRenderbuffers = (delegate* unmanaged<int, uint*, void>)Load("glGenRenderbuffers");
        _glDeleteRenderbuffers = (delegate* unmanaged<int, uint*, void>)Load("glDeleteRenderbuffers");
        _glBindRenderbuffer = (delegate* unmanaged<uint, uint, void>)Load("glBindRenderbuffer");
        _glRenderbufferStorage = (delegate* unmanaged<uint, uint, int, int, void>)Load("glRenderbufferStorage");
        _glRenderbufferStorageMultisample = (delegate* unmanaged<uint, int, uint, int, int, void>)Load("glRenderbufferStorageMultisample");
        _glVertexAttribDivisor = (delegate* unmanaged<uint, uint, void>)Load("glVertexAttribDivisor");
        _glDrawElementsInstanced = (delegate* unmanaged<uint, int, uint, nint, int, void>)Load("glDrawElementsInstanced");
        _glTexSubImage2D = (delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)Load("glTexSubImage2D");
        // OpenGL 4.2: optional, a 3.3 context reports no sample list (desktop GPUs have every count).
        _glGetInternalformativ = (delegate* unmanaged<uint, uint, uint, int, int*, void>)OpenTK.Windowing.GraphicsLibraryFramework.GLFW.GetProcAddress("glGetInternalformativ");
        // OpenGL 4.3: optional, only spares memory traffic.
        _glInvalidateFramebuffer = (delegate* unmanaged<uint, int, uint*, void>)OpenTK.Windowing.GraphicsLibraryFramework.GLFW.GetProcAddress("glInvalidateFramebuffer");
        _glBlitFramebuffer = (delegate* unmanaged<int, int, int, int, int, int, int, int, uint, uint, void>)Load("glBlitFramebuffer");
        _glGetIntegerv = (delegate* unmanaged<uint, int*, void>)Load("glGetIntegerv");
        _glGenFramebuffers = (delegate* unmanaged<int, uint*, void>)Load("glGenFramebuffers");
        _glDeleteFramebuffers = (delegate* unmanaged<int, uint*, void>)Load("glDeleteFramebuffers");
        _glBindFramebuffer = (delegate* unmanaged<uint, uint, void>)Load("glBindFramebuffer");
        _glFramebufferTexture2D = (delegate* unmanaged<uint, uint, uint, uint, int, void>)Load("glFramebufferTexture2D");
        _glFramebufferRenderbuffer = (delegate* unmanaged<uint, uint, uint, uint, void>)Load("glFramebufferRenderbuffer");
        _glViewport = (delegate* unmanaged<int, int, int, int, void>)Load("glViewport");
        _glClearColor = (delegate* unmanaged<float, float, float, float, void>)Load("glClearColor");
        if (Desktop)
            _glClearDepth = (delegate* unmanaged<double, void>)Load("glClearDepth");
        else
            _glClearDepthf = (delegate* unmanaged<float, void>)Load("glClearDepthf");
        _glClear = (delegate* unmanaged<uint, void>)Load("glClear");
        _glEnable = (delegate* unmanaged<uint, void>)Load("glEnable");
        _glDisable = (delegate* unmanaged<uint, void>)Load("glDisable");
        _glDepthMask = (delegate* unmanaged<byte, void>)Load("glDepthMask");
        _glColorMask = (delegate* unmanaged<byte, byte, byte, byte, void>)Load("glColorMask");
        _glDepthFunc = (delegate* unmanaged<uint, void>)Load("glDepthFunc");
        _glCullFace = (delegate* unmanaged<uint, void>)Load("glCullFace");
        _glFrontFace = (delegate* unmanaged<uint, void>)Load("glFrontFace");
        _glBlendFunc = (delegate* unmanaged<uint, uint, void>)Load("glBlendFunc");
        _glUniformMatrix4fv = (delegate* unmanaged<int, int, byte, float*, void>)Load("glUniformMatrix4fv");
        _glUniform4fv = (delegate* unmanaged<int, int, float*, void>)Load("glUniform4fv");
        _glUniform3fv = (delegate* unmanaged<int, int, float*, void>)Load("glUniform3fv");
        _glUniform1i = (delegate* unmanaged<int, int, void>)Load("glUniform1i");
        _glUniform1f = (delegate* unmanaged<int, float, void>)Load("glUniform1f");
        _glUniform2f = (delegate* unmanaged<int, float, float, void>)Load("glUniform2f");
        _glDrawElements = (delegate* unmanaged<uint, int, uint, nint, void>)Load("glDrawElements");
        _glUniform1iv = (delegate* unmanaged<int, int, int*, void>)Load("glUniform1iv");
        _glUniform2iv = (delegate* unmanaged<int, int, int*, void>)Load("glUniform2iv");
        _glUniform3iv = (delegate* unmanaged<int, int, int*, void>)Load("glUniform3iv");
        _glUniform4iv = (delegate* unmanaged<int, int, int*, void>)Load("glUniform4iv");
        _glUniform1fv = (delegate* unmanaged<int, int, float*, void>)Load("glUniform1fv");
        _glUniform2fv = (delegate* unmanaged<int, int, float*, void>)Load("glUniform2fv");
        _glUniformMatrix2fv = (delegate* unmanaged<int, int, byte, float*, void>)Load("glUniformMatrix2fv");
        _glUniformMatrix3fv = (delegate* unmanaged<int, int, byte, float*, void>)Load("glUniformMatrix3fv");
        _glPolygonOffset = (delegate* unmanaged<float, float, void>)Load("glPolygonOffset");
        _glDrawBuffers = (delegate* unmanaged<int, uint*, void>)Load("glDrawBuffers");
        _glReadBuffer = (delegate* unmanaged<uint, void>)Load("glReadBuffer");
        _glDrawArrays = (delegate* unmanaged<uint, int, int, void>)Load("glDrawArrays");
        _glGenSamplers = (delegate* unmanaged<int, uint*, void>)Load("glGenSamplers");
        _glSamplerParameteri = (delegate* unmanaged<uint, uint, int, void>)Load("glSamplerParameteri");
        _glDisableVertexAttribArray = (delegate* unmanaged<uint, void>)Load("glDisableVertexAttribArray");
        _glReadPixels = (delegate* unmanaged<int, int, int, int, uint, uint, void*, void>)Load("glReadPixels");
        _glCheckFramebufferStatus = (delegate* unmanaged<uint, uint>)Load("glCheckFramebufferStatus");
        _glDeleteBuffers = (delegate* unmanaged<int, uint*, void>)Load("glDeleteBuffers");
        _glFenceSync = (delegate* unmanaged<uint, uint, nint>)Load("glFenceSync");
        _glClientWaitSync = (delegate* unmanaged<nint, uint, ulong, uint>)Load("glClientWaitSync");
        _glDeleteSync = (delegate* unmanaged<nint, void>)Load("glDeleteSync");
        _glMapBufferRange = (delegate* unmanaged<uint, nint, nint, uint, void*>)Load("glMapBufferRange");
        _glUnmapBuffer = (delegate* unmanaged<uint, byte>)Load("glUnmapBuffer");
    }

    static nint Load(string name)
    {
        var proc = OpenTK.Windowing.GraphicsLibraryFramework.GLFW.GetProcAddress(name);
        if (proc == 0)
            throw new EntryPointNotFoundException($"OpenGL entry point {name} not found (OpenGL 3.3 core or OpenGL ES 3 is needed).");
        return proc;
    }

    public static uint glCreateShader(uint type) => _glCreateShader(type);
    public static void glShaderSource(uint shader, int count, byte** strings, int* lengths) => _glShaderSource(shader, count, strings, lengths);
    public static void glCompileShader(uint shader) => _glCompileShader(shader);
    public static void glGetShaderiv(uint shader, uint pname, int* value) => _glGetShaderiv(shader, pname, value);
    public static void glGetShaderInfoLog(uint shader, int size, int* length, byte* log) => _glGetShaderInfoLog(shader, size, length, log);
    public static uint glCreateProgram() => _glCreateProgram();
    public static void glAttachShader(uint program, uint shader) => _glAttachShader(program, shader);
    public static void glLinkProgram(uint program) => _glLinkProgram(program);
    public static void glDeleteProgram(uint id) => _glDeleteProgram(id);
    public static void glDeleteShader(uint id) => _glDeleteShader(id);
    public static void glGetProgramiv(uint program, uint pname, int* value) => _glGetProgramiv(program, pname, value);
    public static byte* glGetString(uint name) => _glGetString(name);

    public static byte* glGetStringi(uint name, uint index) => _glGetStringi(name, index);

    public static int glGetUniformLocation(uint program, byte* name) => _glGetUniformLocation(program, name);
    public static void glUseProgram(uint program) => _glUseProgram(program);
    public static void glGenBuffers(int n, uint* buffers) => _glGenBuffers(n, buffers);
    public static void glBindBuffer(uint target, uint buffer) => _glBindBuffer(target, buffer);
    public static void glBufferData(uint target, nint size, void* data, uint usage) => _glBufferData(target, size, data, usage);
    public static void glGenVertexArrays(int n, uint* arrays) => _glGenVertexArrays(n, arrays);
    public static void glBindVertexArray(uint array) => _glBindVertexArray(array);
    public static void glEnableVertexAttribArray(uint index) => _glEnableVertexAttribArray(index);
    public static void glVertexAttribPointer(uint index, int size, uint type, byte normalized, int stride, nint offset) => _glVertexAttribPointer(index, size, type, normalized, stride, offset);
    public static void glVertexAttrib4f(uint index, float x, float y, float z, float w) => _glVertexAttrib4f(index, x, y, z, w);
    public static void glGenTextures(int n, uint* textures) => _glGenTextures(n, textures);
    public static void glDeleteTextures(int n, uint* textures) => _glDeleteTextures(n, textures);
    public static void glBindTexture(uint target, uint texture) => _glBindTexture(target, texture);
    public static void glTexImage2D(uint target, int level, int internalformat, int width, int height, int border, uint format, uint type, void* pixels) => _glTexImage2D(target, level, internalformat, width, height, border, format, type, pixels);
    public static void glTexParameteri(uint target, uint pname, int param) => _glTexParameteri(target, pname, param);
    public static void glGenerateMipmap(uint target) => _glGenerateMipmap(target);
    public static void glActiveTexture(uint texture) => _glActiveTexture(texture);
    public static void glBindSampler(uint unit, uint sampler) => _glBindSampler(unit, sampler);
    public static void glPixelStorei(uint pname, int param) => _glPixelStorei(pname, param);
    public static void glGenRenderbuffers(int n, uint* renderbuffers) => _glGenRenderbuffers(n, renderbuffers);
    public static void glDeleteRenderbuffers(int n, uint* renderbuffers) => _glDeleteRenderbuffers(n, renderbuffers);
    public static void glBindRenderbuffer(uint target, uint renderbuffer) => _glBindRenderbuffer(target, renderbuffer);
    public static void glRenderbufferStorage(uint target, uint internalformat, int width, int height) => _glRenderbufferStorage(target, internalformat, width, height);
    public static void glRenderbufferStorageMultisample(uint target, int samples, uint internalformat, int width, int height) => _glRenderbufferStorageMultisample(target, samples, internalformat, width, height);
    public static void glVertexAttribDivisor(uint index, uint divisor) => _glVertexAttribDivisor(index, divisor);
    public static void glDrawElementsInstanced(uint mode, int count, uint type, nint offset, int instances) => _glDrawElementsInstanced(mode, count, type, offset, instances);
    public static void glTexSubImage2D(uint target, int level, int x, int y, int width, int height, uint format, uint type, void* pixels) => _glTexSubImage2D(target, level, x, y, width, height, format, type, pixels);
    public static void glGetInternalformativ(uint target, uint internalformat, uint pname, int count, int* values)
    {
        if (_glGetInternalformativ == null)
            *values = 0;
        else
            _glGetInternalformativ(target, internalformat, pname, count, values);
    }
    public static void glInvalidateFramebuffer(uint target, int count, uint* attachments)
    {
        if (_glInvalidateFramebuffer != null)
            _glInvalidateFramebuffer(target, count, attachments);
    }

    public static void glBlitFramebuffer(int srcX0, int srcY0, int srcX1, int srcY1, int dstX0, int dstY0, int dstX1, int dstY1, uint mask, uint filter) => _glBlitFramebuffer(srcX0, srcY0, srcX1, srcY1, dstX0, dstY0, dstX1, dstY1, mask, filter);
    public static void glGetIntegerv(uint pname, int* data) => _glGetIntegerv(pname, data);
    public static void glGenFramebuffers(int n, uint* framebuffers) => _glGenFramebuffers(n, framebuffers);
    public static void glDeleteFramebuffers(int n, uint* framebuffers) => _glDeleteFramebuffers(n, framebuffers);
    public static void glBindFramebuffer(uint target, uint framebuffer) => _glBindFramebuffer(target, framebuffer);
    public static void glFramebufferTexture2D(uint target, uint attachment, uint textarget, uint texture, int level) => _glFramebufferTexture2D(target, attachment, textarget, texture, level);
    public static void glFramebufferRenderbuffer(uint target, uint attachment, uint renderbuffertarget, uint renderbuffer) => _glFramebufferRenderbuffer(target, attachment, renderbuffertarget, renderbuffer);
    public static void glViewport(int x, int y, int width, int height) => _glViewport(x, y, width, height);
    public static void glClearColor(float r, float g, float b, float a) => _glClearColor(r, g, b, a);
    public static void glClearDepthf(float d)
    {
        if (Desktop)
            _glClearDepth(d);
        else
            _glClearDepthf(d);
    }
    public static void glClear(uint mask) => _glClear(mask);
    public static void glEnable(uint cap) => _glEnable(cap);
    public static void glDisable(uint cap) => _glDisable(cap);
    public static void glDepthMask(byte flag) => _glDepthMask(flag);
    public static void glColorMask(byte r, byte g, byte b, byte a) => _glColorMask(r, g, b, a);
    public static void glDepthFunc(uint func) => _glDepthFunc(func);
    public static void glCullFace(uint mode) => _glCullFace(mode);
    public static void glFrontFace(uint mode) => _glFrontFace(mode);
    public static void glBlendFunc(uint sfactor, uint dfactor) => _glBlendFunc(sfactor, dfactor);
    public static void glUniformMatrix4fv(int location, int count, byte transpose, float* value) => _glUniformMatrix4fv(location, count, transpose, value);
    public static void glUniform4fv(int location, int count, float* value) => _glUniform4fv(location, count, value);
    public static void glUniform3fv(int location, int count, float* value) => _glUniform3fv(location, count, value);
    public static void glUniform1i(int location, int value) => _glUniform1i(location, value);
    public static void glUniform1f(int location, float value) => _glUniform1f(location, value);
    public static void glUniform2f(int location, float x, float y) => _glUniform2f(location, x, y);
    public static void glDrawElements(uint mode, int count, uint type, nint offset) => _glDrawElements(mode, count, type, offset);
    public static void glUniform1iv(int location, int count, int* value) => _glUniform1iv(location, count, value);
    public static void glUniform2iv(int location, int count, int* value) => _glUniform2iv(location, count, value);
    public static void glUniform3iv(int location, int count, int* value) => _glUniform3iv(location, count, value);
    public static void glUniform4iv(int location, int count, int* value) => _glUniform4iv(location, count, value);
    public static void glUniform1fv(int location, int count, float* value) => _glUniform1fv(location, count, value);
    public static void glUniform2fv(int location, int count, float* value) => _glUniform2fv(location, count, value);
    public static void glUniformMatrix2fv(int location, int count, byte transpose, float* value) => _glUniformMatrix2fv(location, count, transpose, value);
    public static void glUniformMatrix3fv(int location, int count, byte transpose, float* value) => _glUniformMatrix3fv(location, count, transpose, value);
    public static void glPolygonOffset(float factor, float units) => _glPolygonOffset(factor, units);
    public static void glDrawBuffers(int n, uint* bufs) => _glDrawBuffers(n, bufs);
    public static void glReadBuffer(uint src) => _glReadBuffer(src);
    public static void glDrawArrays(uint mode, int first, int count) => _glDrawArrays(mode, first, count);
    public static void glGenSamplers(int n, uint* samplers) => _glGenSamplers(n, samplers);
    public static void glSamplerParameteri(uint sampler, uint pname, int param) => _glSamplerParameteri(sampler, pname, param);
    public static void glDisableVertexAttribArray(uint index) => _glDisableVertexAttribArray(index);
    public static void glReadPixels(int x, int y, int width, int height, uint format, uint type, void* pixels) => _glReadPixels(x, y, width, height, format, type, pixels);
    public static uint glCheckFramebufferStatus(uint target) => _glCheckFramebufferStatus(target);
    public static void glDeleteBuffers(int n, uint* buffers) => _glDeleteBuffers(n, buffers);
    public static nint glFenceSync(uint condition, uint flags) => _glFenceSync(condition, flags);
    public static uint glClientWaitSync(nint sync, uint flags, ulong timeout) => _glClientWaitSync(sync, flags, timeout);
    public static void glDeleteSync(nint sync) => _glDeleteSync(sync);
    public static void* glMapBufferRange(uint target, nint offset, nint length, uint access) => _glMapBufferRange(target, offset, length, access);
    public static byte glUnmapBuffer(uint target) => _glUnmapBuffer(target);
    public static uint glGetError() => _glGetError();
    public static void glGetProgramBinary(uint program, int size, int* length, uint* format, void* binary) => _glGetProgramBinary(program, size, length, format, binary);
    public static void glProgramBinary(uint program, uint format, void* binary, int length) => _glProgramBinary(program, format, binary, length);
#else
    /// <summary>GL ES 3 / WebGL2: the shaders are GLSL ES 300 as written.</summary>
    public static readonly bool Desktop = false;

#if BROWSER
    const string Lib = "libSkiaSharp";
#else
    const string Lib = "libGLESv2";
#endif

    [DllImport(Lib)] public static extern uint glCreateShader(uint type);
    [DllImport(Lib)] public static extern void glShaderSource(uint shader, int count, byte** strings, int* lengths);
    [DllImport(Lib)] public static extern void glCompileShader(uint shader);
    [DllImport(Lib)] public static extern void glGetShaderiv(uint shader, uint pname, int* value);
    [DllImport(Lib)] public static extern void glGetShaderInfoLog(uint shader, int size, int* length, byte* log);
    [DllImport(Lib)] public static extern uint glCreateProgram();
    [DllImport(Lib)] public static extern void glAttachShader(uint program, uint shader);
    [DllImport(Lib)] public static extern void glLinkProgram(uint program);
    [DllImport(Lib)] public static extern byte* glGetString(uint name);
    [DllImport(Lib)] public static extern byte* glGetStringi(uint name, uint index);
    [DllImport(Lib)] public static extern void glDeleteProgram(uint id);
    [DllImport(Lib)] public static extern void glDeleteShader(uint id);
    [DllImport(Lib)] public static extern void glGetProgramiv(uint program, uint pname, int* value);
    [DllImport(Lib)] public static extern int glGetUniformLocation(uint program, byte* name);
    [DllImport(Lib)] public static extern void glUseProgram(uint program);
    [DllImport(Lib)] public static extern void glGenBuffers(int n, uint* buffers);
    [DllImport(Lib)] public static extern void glBindBuffer(uint target, uint buffer);
    [DllImport(Lib)] public static extern void glBufferData(uint target, nint size, void* data, uint usage);
    [DllImport(Lib)] public static extern void glGenVertexArrays(int n, uint* arrays);
    [DllImport(Lib)] public static extern void glBindVertexArray(uint array);
    [DllImport(Lib)] public static extern void glEnableVertexAttribArray(uint index);
    [DllImport(Lib)] public static extern void glVertexAttribPointer(uint index, int size, uint type, byte normalized, int stride, nint offset);
    [DllImport(Lib)] public static extern void glVertexAttrib4f(uint index, float x, float y, float z, float w);
    [DllImport(Lib)] public static extern void glGenTextures(int n, uint* textures);
    [DllImport(Lib)] public static extern void glDeleteTextures(int n, uint* textures);
    [DllImport(Lib)] public static extern void glBindTexture(uint target, uint texture);
    [DllImport(Lib)] public static extern void glTexImage2D(uint target, int level, int internalformat, int width, int height, int border, uint format, uint type, void* pixels);
    [DllImport(Lib)] public static extern void glTexParameteri(uint target, uint pname, int param);
    [DllImport(Lib)] public static extern void glGenerateMipmap(uint target);
    [DllImport(Lib)] public static extern void glActiveTexture(uint texture);
    [DllImport(Lib)] public static extern void glBindSampler(uint unit, uint sampler);
    [DllImport(Lib)] public static extern void glPixelStorei(uint pname, int param);
    [DllImport(Lib)] public static extern void glGenRenderbuffers(int n, uint* renderbuffers);
    [DllImport(Lib)] public static extern void glDeleteRenderbuffers(int n, uint* renderbuffers);
    [DllImport(Lib)] public static extern void glBindRenderbuffer(uint target, uint renderbuffer);
    [DllImport(Lib)] public static extern void glRenderbufferStorage(uint target, uint internalformat, int width, int height);
    [DllImport(Lib)] public static extern void glRenderbufferStorageMultisample(uint target, int samples, uint internalformat, int width, int height);
    [DllImport(Lib)] public static extern void glVertexAttribDivisor(uint index, uint divisor);
    [DllImport(Lib)] public static extern void glDrawElementsInstanced(uint mode, int count, uint type, nint offset, int instances);
    [DllImport(Lib)] public static extern void glTexSubImage2D(uint target, int level, int x, int y, int width, int height, uint format, uint type, void* pixels);
    [DllImport(Lib)] public static extern void glGetInternalformativ(uint target, uint internalformat, uint pname, int count, int* values);
    [DllImport(Lib)] public static extern void glInvalidateFramebuffer(uint target, int count, uint* attachments);
    [DllImport(Lib)] public static extern void glBlitFramebuffer(int srcX0, int srcY0, int srcX1, int srcY1, int dstX0, int dstY0, int dstX1, int dstY1, uint mask, uint filter);
    [DllImport(Lib)] public static extern void glGetIntegerv(uint pname, int* data);
    [DllImport(Lib)] public static extern void glGenFramebuffers(int n, uint* framebuffers);
    [DllImport(Lib)] public static extern void glDeleteFramebuffers(int n, uint* framebuffers);
    [DllImport(Lib)] public static extern void glBindFramebuffer(uint target, uint framebuffer);
    [DllImport(Lib)] public static extern void glFramebufferTexture2D(uint target, uint attachment, uint textarget, uint texture, int level);
    [DllImport(Lib)] public static extern void glFramebufferRenderbuffer(uint target, uint attachment, uint renderbuffertarget, uint renderbuffer);
    [DllImport(Lib)] public static extern void glViewport(int x, int y, int width, int height);
    [DllImport(Lib)] public static extern void glClearColor(float r, float g, float b, float a);
    [DllImport(Lib)] public static extern void glClearDepthf(float d);
    [DllImport(Lib)] public static extern void glClear(uint mask);
    [DllImport(Lib)] public static extern void glReadPixels(int x, int y, int width, int height, uint format, uint type, void* pixels);
    [DllImport(Lib)] public static extern uint glCheckFramebufferStatus(uint target);
    [DllImport(Lib)] public static extern void glDeleteBuffers(int n, uint* buffers);
    [DllImport(Lib)] public static extern nint glFenceSync(uint condition, uint flags);
    [DllImport(Lib)] public static extern uint glClientWaitSync(nint sync, uint flags, ulong timeout);
    [DllImport(Lib)] public static extern void glDeleteSync(nint sync);
#if BROWSER
    /// <summary>WebGL2's getBufferSubData (WebGL has no mapping).</summary>
    [DllImport(Lib)] public static extern void glGetBufferSubData(uint target, nint offset, nint size, void* data);
#else
    [DllImport(Lib)] public static extern void* glMapBufferRange(uint target, nint offset, nint length, uint access);
    [DllImport(Lib)] public static extern byte glUnmapBuffer(uint target);
#if !BROWSER
    [DllImport(Lib)] public static extern uint glGetError();
    [DllImport(Lib)] public static extern void glGetProgramBinary(uint program, int size, int* length, uint* format, void* binary);
    [DllImport(Lib)] public static extern void glProgramBinary(uint program, uint format, void* binary, int length);
#endif
#endif
    [DllImport(Lib)] public static extern void glEnable(uint cap);
    [DllImport(Lib)] public static extern void glDisable(uint cap);
    [DllImport(Lib)] public static extern void glDepthMask(byte flag);
    [DllImport(Lib)] public static extern void glColorMask(byte r, byte g, byte b, byte a);
    [DllImport(Lib)] public static extern void glDepthFunc(uint func);
    [DllImport(Lib)] public static extern void glCullFace(uint mode);
    [DllImport(Lib)] public static extern void glFrontFace(uint mode);
    [DllImport(Lib)] public static extern void glBlendFunc(uint sfactor, uint dfactor);
    [DllImport(Lib)] public static extern void glUniformMatrix4fv(int location, int count, byte transpose, float* value);
    [DllImport(Lib)] public static extern void glUniform4fv(int location, int count, float* value);
    [DllImport(Lib)] public static extern void glUniform3fv(int location, int count, float* value);
    [DllImport(Lib)] public static extern void glUniform1i(int location, int value);
    [DllImport(Lib)] public static extern void glUniform1f(int location, float value);
    [DllImport(Lib)] public static extern void glUniform2f(int location, float x, float y);
    [DllImport(Lib)] public static extern void glDrawElements(uint mode, int count, uint type, nint offset);
    [DllImport(Lib)] public static extern void glUniform1iv(int location, int count, int* value);
    [DllImport(Lib)] public static extern void glUniform2iv(int location, int count, int* value);
    [DllImport(Lib)] public static extern void glUniform3iv(int location, int count, int* value);
    [DllImport(Lib)] public static extern void glUniform4iv(int location, int count, int* value);
    [DllImport(Lib)] public static extern void glUniform1fv(int location, int count, float* value);
    [DllImport(Lib)] public static extern void glUniform2fv(int location, int count, float* value);
    [DllImport(Lib)] public static extern void glUniformMatrix2fv(int location, int count, byte transpose, float* value);
    [DllImport(Lib)] public static extern void glUniformMatrix3fv(int location, int count, byte transpose, float* value);
    [DllImport(Lib)] public static extern void glPolygonOffset(float factor, float units);
    [DllImport(Lib)] public static extern void glDrawBuffers(int n, uint* bufs);
    [DllImport(Lib)] public static extern void glReadBuffer(uint src);
    [DllImport(Lib)] public static extern void glDrawArrays(uint mode, int first, int count);
    [DllImport(Lib)] public static extern void glGenSamplers(int n, uint* samplers);
    [DllImport(Lib)] public static extern void glSamplerParameteri(uint sampler, uint pname, int param);
    [DllImport(Lib)] public static extern void glDisableVertexAttribArray(uint index);
#endif
}
#endif
